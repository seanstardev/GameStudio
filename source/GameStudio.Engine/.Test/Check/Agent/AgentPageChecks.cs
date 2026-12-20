using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class AgentPageChecks
    {
        internal static async Task RunAsync()
        {
            var first = new MemoryProjectStorage();
            var second = new MemoryProjectStorage();
            var store = new StudioMetadataStore(first);
            var other = new StudioMetadataStore(second);
            var page = new AgentPageDto("custom-agent", "https://example.invalid/", "https://chat.example.invalid/thread/42?a=1&b=2#latest");

            await Task.WhenAll(store.SaveAgentPageAsync(page), store.SaveLastAgentAsync("custom-agent"),
                store.SaveIncludeScreenshotAsync(false), store.RecordAppliedAsync(new string('a', 64)), store.GetBindingAsync("custom-agent"),
                store.SaveAgentPageAsync(new AgentPageDto("another", "https://other.invalid/", "https://other.invalid/thread/1")));

            await other.SaveAgentPageAsync(new AgentPageDto("custom-agent", page.WebsiteUrl, "https://example.invalid/different-game"));

            var restored = await new StudioMetadataStore(first).ReadAsync();
            var restoredOther = await new StudioMetadataStore(second).ReadAsync();

            Program.Check(restored.AgentPages.Count == 2 && restored.AgentPages[page.AgentId].PageUrl == page.PageUrl,
                "Agent URLs, redirects, query strings and fragments survive metadata reload with separate agent entries");
            Program.Check(restoredOther.AgentPages[page.AgentId].PageUrl != page.PageUrl, "Games keep independent agent pages");
            Program.Check(restored.LastAgent == page.AgentId && restored.IncludeScreenshot == false
                && restored.AppliedHashes.Count == 1 && restored.Bindings.Count == 1,
                "Concurrent page saves preserve preferences, routing bindings and replay receipts");
            Program.Expect<NotSupportedException>(() => ((IDictionary<string, AgentPageDto>)restored.AgentPages).Clear());
            var writes = first.Writes.Count;

            await store.SaveAgentPageAsync(page);

            Program.Check(first.Writes.Count == writes, "Unchanged remembered page is not rewritten");
            Program.Expect<ArgumentNullException>(() => store.SaveAgentPageAsync(null!));
            Program.Expect<ArgumentException>(() => new AgentPageDto("../bad", page.WebsiteUrl, page.PageUrl));
            foreach (var invalid in new[] { "file:///private", "javascript:alert(1)", "http://example.invalid/", "https://user:password@example.invalid/", "relative", "https://example.invalid/" + new string('x', 8192) })
                Program.Expect<ArgumentException>(() => new AgentPageDto("custom", page.WebsiteUrl, invalid));

            var original = first.Text("studio/studio-state.xml")!;
            first.BeforeWrite = _ => throw new IOException("Injected bookmark write failure.");

            try
            {
                await store.SaveAgentPageAsync(new AgentPageDto(page.AgentId, page.WebsiteUrl, "https://example.invalid/new"));
                throw new InvalidOperationException(
                    "Expected page save failure.");
            }
            catch (IOException)
            {
                // Expected fault injection; verify preservation below.
            }

            Program.Check(first.Text("studio/studio-state.xml") == original, "Failed page save preserves all existing metadata");
            var malformed = new MemoryProjectStorage();
            malformed.Seed("studio/studio-state.xml", "<StudioState version='1'><Preferences><AgentPage id='bad' websiteUrl='https://example.invalid/' url='file:///secret'/>"
                + "<AgentPage id='duplicate' websiteUrl='https://example.invalid/' url='https://example.invalid/one'/>"
                + "<AgentPage id='duplicate' websiteUrl='https://example.invalid/' url='https://example.invalid/two'/>"
                + "<AgentPage id='missing'/></Preferences><Listeners/></StudioState>");

            Program.Check((await new StudioMetadataStore(malformed).ReadAsync()).AgentPages.Count == 0,
                "Malformed or ambiguous optional bookmarks do not block game opening");
            Program.Check((await new StudioMetadataStore(new MemoryProjectStorage()).ReadAsync()).AgentPages.Count == 0,
                "Existing metadata without page bookmarks remains compatible");
        }
    }
}
