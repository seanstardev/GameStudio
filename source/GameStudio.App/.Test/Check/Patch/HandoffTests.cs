using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace GameStudio.App
{
    internal static class HandoffTests
    {
        public static async Task RunAsync(string root, string project)
        {
            var origin = new StudioContent(project).IndexUri;
            Assert(BrowserSourcePolicy.IsStudioSource(origin, origin.AbsoluteUri), "Studio bridge accepts its own page");

            foreach (var host in new[]
            {
                "chatgpt.com",
                "gemini.google.com",
                "claude.ai",
                "aistudio.google.com",
                "arena.ai",
                "chat.qwen.ai",
                "qwen.ai",
                "grok.com",
                "copilot.microsoft.com",
                "copilot.com",
                "m365.cloud.microsoft",
                "chat.deepseek.com",
                "kimi.ai",
                "www.kimi.ai",
                "kimi.com",
                "www.kimi.com",
                "agent.minimax.io",
                "meta.ai",
                "www.meta.ai",
                "chat.z.ai"
            })
            {
                var address = "https://" + host + "/chat";
                Assert(BrowserSourcePolicy.IsAiSource(address), "Known AI origin accepts generic handoff: " + host);
                Assert(BrowserSourcePolicy.IsStudioSource(origin, address) == false, "AI origin never receives the studio bridge: " + host);
            }

            foreach (var address in new[]
            {
                "http://grok.com/",
                "https://chat.z.ai.evil.example/",
                "https://chat.z.ai@evil.example/",
                "http://chat.z.ai/",
                "https://grok.com.evil.example/",
                "https://www.kimi.ai.evil.example/",
                "https://agent.minimax.io.evil.example/",
                "https://www.meta.ai@evil.example/",
                "http://agent.minimax.io/",
                "https://copilot.com@evil.example/",
                "https://user@chat.deepseek.com/",
                "https://example.com/copilot.com",
                "file:///chat.deepseek.com",
                "https://lumo.proton.me/",
                "https://aistudio.google.com.evil.example/",
                "https://arena.ai.evil.example/",
                "https://arena.ai@evil.example/",
                "https://user@aistudio.google.com/",
                "http://arena.ai/",
                "https://chat.qwen.ai.evil.example/",
                "https://qwen.ai@evil.example/"
            })
            {
                Assert(BrowserSourcePolicy.IsAiSource(address) == false, "Unknown or misleading AI origin rejected");
            }

            foreach (var address in new[]
            {
                "https://chatgpt.com/",
                "http://127.0.0.1:18422/index.html",
                "http://127.0.0.1:18421/other.html",
                "http://user@127.0.0.1:18421/index.html",
                "file:///index.html",
                origin.GetLeftPart(UriPartial.Authority) + "/settings.xml",
                origin.GetLeftPart(UriPartial.Authority) + "/games/Fixture/game.html",
                origin.AbsoluteUri.Replace("https:", "http:"),
                origin.AbsoluteUri.Replace(".invalid/", ".invalid:444/"),
                origin.AbsoluteUri.Replace("studio-", "other-")
            })
            {
                Assert(BrowserSourcePolicy.IsStudioSource(origin, address) == false, "Untrusted bridge source rejected");
            }

            var folder = NativeProjectFixture.Create(root, "handoff-native");
            using var files = new ProjectFilesProxy(folder);
            NativeProjectFixture.Connect(files);
            var engine = files.Engine!;
            var before = files.CaptureSource().CopyHtml();
            var first = "*** Begin Patch\n*** Add File: agents_docs/atomic-a.md\n+A\n*** End Patch";
            var second = "*** Begin Patch\n*** Add File: agents_docs/atomic-b.md\n+B\n*** End Patch";

            await Task.WhenAll(
                engine.Session.ApplyAsync("diff-handoff-a", first),
                engine.Session.ApplyAsync("diff-handoff-b", second));

            var captured = files.CaptureSource().CopyHtml();
            var container = GameStudio.Engine.ContainerCodec.Read(System.Text.Encoding.UTF8.GetString(captured));

            Assert(container.Resources.Any(item => item.Path == "agents_docs/atomic-a.md")
                && container.Resources.Any(item => item.Path == "agents_docs/atomic-b.md"),
                "Concurrent native changes commit complete snapshots without losing either edit");
            Assert((await engine.Session.ReadHistoryAsync()).Count == 2, "Each serialized native change has its own history entry");
            Assert(captured.AsSpan().SequenceEqual(before) == false, "Native source capture observes both committed edits");
            Assert(Directory.GetFiles(folder, ".gamestudio-*.tmp").Length == 0, "Atomic native writes leave no temporary output");

            var outside = Path.Combine(root, "protected-handoff.txt");
            File.WriteAllText(outside, "protected");
            var link = Path.Combine(folder, "user", "linked.json");
            Directory.CreateDirectory(Path.GetDirectoryName(link)!);

            try
            {
                File.CreateSymbolicLink(link, outside);
                NativeProjectFixture.Rejects<UnauthorizedAccessException>(
                    () => engine.PrivateRecords.WriteAsync("user", "linked", "{}", null).GetAwaiter().GetResult(),
                    "Native private-record writes reject symbolic-link escape");
                Assert(File.ReadAllText(outside) == "protected", "Symlink target remains unchanged");
            }
            catch (UnauthorizedAccessException)
            {
                Console.WriteLine("SKIP symlink creation is not permitted by this Windows account");
            }
        }

        private static void Assert(bool condition, string name)
        {
            if (condition == false)
                throw new InvalidOperationException(name);

            Console.WriteLine("PASS " + name);
        }
    }
}
