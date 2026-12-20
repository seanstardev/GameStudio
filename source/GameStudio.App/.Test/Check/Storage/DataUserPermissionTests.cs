using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.App
{
    internal static class DataUserPermissionTests
    {
        internal static async Task RunAsync(string root)
        {
            var folder = NativeProjectFixture.Create(root, "data-user-permissions");
            var contentRoot = Directory.GetParent(folder)!.Parent!.Parent!.FullName;
            using var engine = await NativeProjectEngine.OpenAsync(contentRoot, "Game");
            var before = File.ReadAllBytes(Path.Combine(folder, "game.html"));

            foreach (var editor in new[] { false, true })
            {
                foreach (var kind in new[] { "data", "user" })
                {
                    foreach (var action in new[] { "save", "delete" })
                    {
                        var request = Request(kind, action);

                        try
                        {
                            await NativeEngineWire.StorageAsync(engine, request, false, false, editor);
                            throw new InvalidDataException(
                                "A forbidden native write was admitted.");
                        }
                        catch (InvalidOperationException error) when (error.Message.Contains("no new save", StringComparison.Ordinal))
                        {
                            Check(true, "Native refusal is independent of the wrapper: " + kind + " " + action);
                        }
                    }
                }
            }

            Check(File.ReadAllBytes(Path.Combine(folder, "game.html")).SequenceEqual(before)
                && (await engine.Session.ReadHistoryAsync()).Count == 0,
                "Refused native mutations leave game and history unchanged");

            try
            {
                await NativeEngineWire.StorageAsync(engine, Request("data", "save"), true, false, false);
                throw new InvalidDataException(
                    "Published mode admitted an authored write.");
            }
            catch (UnauthorizedAccessException)
            {
                Check(true, "Native Data writes require confirmed Editor mode");
            }

            await NativeEngineWire.StorageAsync(engine, Request("user", "save"), true, false, false);
            Check((await engine.PrivateRecords.ReadAsync("user", "permission-probe")) != null,
                "Published mode permits durable User progress");

            await NativeEngineWire.StorageAsync(engine, Request("data", "save"), true, false, true);
            var history = await engine.Session.ReadHistoryAsync();
            Check(history.Count == 1 && history[0].Kind == "data",
                "Editor Data saves create one Data update; User saves create none");

            await engine.Session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { history[0].Name });
            Check(File.ReadAllBytes(Path.Combine(folder, "game.html")).SequenceEqual(before)
                && (await engine.PrivateRecords.ReadAsync("user", "permission-probe")) != null,
                "Undo restores exact authored bytes without changing User progress");

            await engine.CloseAsync();
        }

        private static StorageRequestDto Request(string kind, string action)
        {
            var json = JsonSerializer.SerializeToNode(new
            {
                channel = StorageRequestPolicy.Channel, sessionId = "permissions", requestId = kind + action,
                action, kind, key = "permission-probe", payload = new { value = 42 }, expectedRevision = (string?)null
            });

            if (action == "delete")
                json!.AsObject().Remove("payload");

            return StorageRequestPolicy.Parse(json!.ToJsonString(), "permissions")!;
        }

        private static void Check(bool value, string message)
        {
            if (value == false)
                throw new InvalidDataException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
