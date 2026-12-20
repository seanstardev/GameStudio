using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.App.NativeUiTests;

internal static class Benchmark
{
    internal static async Task RunAsync(EngineBridge bridge)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        var replies = await Task.WhenAll(Enumerable.Range(0, 32).Select(i => bridge.RequestAsync("echo", i)));
        Check(replies.Select((item, i) => item.Value.GetInt32() == i).All(ok => ok));

        using var stop = new CancellationTokenSource(10);

        try
        {
            await bridge.RequestAsync("delay", "late", stop.Token);
            throw new InvalidDataException("Cancellation did not fire.");
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            await Task.Delay(200);
            Check((await bridge.RequestAsync("echo", 42)).Value.GetInt32() == 42);
        }

        await RejectAsync(bridge, "inspect", "broken");
        Console.WriteLine("PASS concurrency, cancelled caller and malformed input");
        Memory("warm");
        await Samples(bridge, "echo", 100, _ => 1);

        await Records(bridge, "user", 512, 120);

        await Records(bridge, "user", 65536, 30);

        await Records(bridge, "data", 16384, 30);

        await Records(bridge, "data", 131072, 20);
        Memory("plans");

        var change = (await bridge.RequestAsync("plan", new
        {
            kind = "data", key = "bridge-probe", operation = "put", payload = "{\"score\":19}",
            expectedRevision = (string?)null, current = (string?)null, id = "probe", count = 0
        })).Value;

        Directory.CreateDirectory("rebuilt");
        foreach (var path in Directory.GetFiles("copies", "*.html").Order())
        {
            var name = Path.GetFileName(path);
            var html = File.ReadAllText(path);
            var report = (await bridge.RequestAsync("inspect", html)).Value;
            var gameUid = report.GetProperty("gameUid").GetString();
            var hash = report.GetProperty("hash").GetString();
            Check(hash == Digest(html));

            var input = new { html, data = new { gameUid, hash, changes = new[] { change } } };
            var result = await Samples(bridge, name, 5, _ => input, "publish");
            var output = result.GetProperty("html").GetString()!;
            Check(result.GetProperty("gameUid").GetString() == gameUid);
            Check(result.GetProperty("hash").GetString() == Digest(output));
            Check(result.GetProperty("data").EnumerateArray().Any(item => item.GetProperty("key").GetString() == "bridge-probe"));
            File.WriteAllText(Path.Combine("rebuilt", name), output);
            Console.WriteLine($"Verified {name} {Encoding.UTF8.GetByteCount(html)} => {Encoding.UTF8.GetByteCount(output)} bytes");
        }

        Memory("published");
        await Task.Delay(TimeSpan.FromSeconds(15));
        Memory("idle");
        var started = Stopwatch.GetTimestamp();
        Check((await bridge.RequestAsync("echo", 19)).Value.GetInt32() == 19);
        Console.WriteLine($"First reply after idle {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F2} ms");
        var obsolete = bridge.RequestAsync("delay", "obsolete");
        await bridge.StartAsync();

        try
        {
            await obsolete;
            throw new InvalidDataException("Old generation survived.");
        }
        catch (OperationCanceledException)
        {
            await Records(bridge, "user", 512, 60);
            Console.WriteLine("PASS fresh generation");
        }
    }

    private static async Task Records(EngineBridge bridge, string kind, int size, int count)
    {
        var pad = new string('x', size);
        string? revision = null;
        object? current = null;

        object Input(int i)
            => new
                {
                    kind, key = "probe", operation = "put", current, expectedRevision = revision,
                    id = "change" + i, otherBytes = 100000,
                    count = Convert.ToInt32(current != null),
                    updatedAt = "2026-12-16T10:00:00.000Z", payload = JsonSerializer.Serialize(new { i, pad })
                };

        await Samples(bridge, kind + size, count, Input, "plan", (value, i) =>
        {
            Check(value.GetProperty("action").GetString() == "put");
            Check(value.GetProperty("baseRevision").GetString() == revision);
            revision = value.GetProperty("revision").GetString();
            var text = value.GetProperty("text").GetString();
            current = new { text, uid = "uid_authored_change0" };
            using var result = JsonDocument.Parse(text!);

            var payload = kind == "user"
                ? result.RootElement.GetProperty("payload")
                : result.RootElement;

            Check(payload.GetProperty("i").GetInt32() == i);
        });

        revision = "stale";
        await RejectAsync(bridge, "plan", Input(count + 10), "conflict");
    }

    private static async Task<JsonElement> Samples(EngineBridge bridge, string label, int count, Func<int, object> input,
        string method = "echo", Action<JsonElement, int>? verify = null)
    {
        var totals = new List<double>();
        var js = new List<double>();
        JsonElement last = default;

        var warmups = method == "publish"
            ? 1
            : 5;

        for (var i = 0; i < count + warmups; i++)
        {
            var request = input(i);
            var then = Stopwatch.GetTimestamp();
            var result = await bridge.RequestAsync(method, request);
            var ms = Stopwatch.GetElapsedTime(then).TotalMilliseconds;
            last = result.Value;
            verify?.Invoke(last, i);
            if (i >= warmups)
            {
                totals.Add(ms);
                js.Add(result.JsMs);
            }
        }

        static double Median(List<double> sorted)
            => (sorted[(sorted.Count - 1) / 2] + sorted[sorted.Count / 2]) / 2;

        totals.Sort();
        js.Sort();
        Console.WriteLine($"{label} n={count} median={Median(totals):F2} p95={totals[(int)Math.Ceiling(.95*count)-1]:F2} max={totals[^1]:F2} js={Median(js):F2} ms");
        return last;
    }

    private static async Task RejectAsync(EngineBridge bridge, string method, object input, string? reason = null)
    {
        try
        {
            await bridge.RequestAsync(method, input);
        }
        catch (InvalidDataException error) when (reason == null || error.Message == reason)
        {
            return;
        }

        throw new InvalidDataException("Invalid input was accepted.");
    }

    private static string Digest(string value)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static void Check(bool ok)
    {
        if (!ok)
            throw new InvalidDataException("Unexpected result.");
    }

    internal static void Memory(string phase)
    {
        using var host = Process.GetCurrentProcess();
        long sum = 0;
        foreach (var child in Process.GetProcessesByName("msedgewebview2"))
        {
            using (child)
            {
                try
                {
                    if (FixtureProcessJob.Contains(child.Id))
                        sum += child.PrivateMemorySize64;
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or ArgumentException or InvalidOperationException)
                {
                    // Processes can disappear between enumeration and sampling.
                }
            }
        }

        Console.WriteLine($"Private MiB {phase} host={host.PrivateMemorySize64 / 1048576} web={sum / 1048576}");
    }
}
