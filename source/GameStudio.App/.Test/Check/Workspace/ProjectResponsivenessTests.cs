using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.App
{
    internal static class ProjectResponsivenessTests
    {
        public static async Task RunAsync(string root)
        {
            var folder = NativeProjectFixture.Create(root, "responsive-files");
            using var files = new ProjectFilesProxy(folder);
            var initial = files.State;
            NativeProjectFixture.Connect(files);
            var connected = files.State;

            if (initial.CanExport || connected.CanExport == false || ReferenceEquals(initial, connected))
                throw new InvalidOperationException(
                    "Display state was not published as a new immutable connection snapshot.");

            var gate = typeof(ProjectFilesProxy).GetField("_gate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(files)!;
            using var acquired = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();

            var worker = Task.Run(() =>
            {
                lock (gate)
                {
                    acquired.Set();
                    release.Wait(TimeSpan.FromSeconds(3));
                }
            });

            var held = await Task.Run(() => acquired.Wait(TimeSpan.FromSeconds(3)));
            if (held == false)
            {
                release.Set();
                await worker;

                throw new TimeoutException(
                    "The blocked IO fixture did not acquire its gate.");
            }

            var clock = Stopwatch.StartNew();

            try
            {
                for (var index = 0; index < 100; index++)
                {
                    var state = files.State;
                    files.SetBusy(index % 2 == 0);
                    if (state.CanExport == false || state.GamePath != Path.Combine(folder, "game.html"))
                        throw new InvalidOperationException(
                            "Background IO changed display identity.");
                }

                if (clock.ElapsedMilliseconds > 200 || worker.IsCompleted)
                    throw new InvalidOperationException(
                        "Display reads or busy admission waited for the file-operation gate.");
            }
            finally
            {
                release.Set();
                await worker;
            }

            File.Delete(Path.Combine(folder, "game.html"));
            NativeProjectFixture.Rejects<FileNotFoundException>(
                () => files.CaptureSource(), "Published display hints never authorize a missing game read");

            files.Dispose();
            if (files.State.CanExport || connected.CanExport == false)
                throw new InvalidOperationException(
                    "Disposal mutated a retained snapshot or left export enabled.");

            Console.WriteLine("PASS Display status and busy admission stay responsive during blocked IO; immutable snapshots never authorize stale file reads.");
        }
    }
}
