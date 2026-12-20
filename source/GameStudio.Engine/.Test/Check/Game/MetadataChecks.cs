using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class MetadataChecks
    {
        internal static async Task RunAsync()
        {
            await AgentPageChecks.RunAsync();

            await ProjectPreviewChecks.RunAsync();

            var storage = new MemoryProjectStorage();
            var store = new StudioMetadataStore(storage);
            Program.Check((await store.ReadAsync()).ResourceMode, "Missing Resource mode preference defaults on");
            await store.SaveResourceModeAsync(false);
            var reopened = new StudioMetadataStore(storage);

            Program.Check((await reopened.ReadAsync()).ResourceMode == false, "Resource mode off survives reopening metadata");
            await store.SaveResourceModeAsync(true);

            Program.Check((await reopened.ReadAsync()).ResourceMode, "Resource mode can be restored on");
            storage = new MemoryProjectStorage();
            store = new StudioMetadataStore(storage);
            var uid = "0123456789abcdef0123456789abcdef";
            var hash = new string('a', 64);
            var listeners = "<Listeners custom=\"preserve\"><Agent id=\"meta\" uid=\"" + uid + "\"/><Applied sha256=\"" + hash + "\"/><Unknown/></Listeners>";

            storage.Seed("studio/studio-state.xml", "<StudioState version='1'>" + listeners + "</StudioState>");
            var saved = await store.ReadAsync();

            Program.Check(saved.Bindings["meta"] == "diff-" + uid && saved.AppliedHashes.Single() == hash, "Existing bindings and receipts load unchanged");
            Program.Expect<UnauthorizedAccessException>(() => ProjectResourcePolicy.ValidateFile("listeners.xml"));
            Program.Expect<UnauthorizedAccessException>(() => ProjectResourcePolicy.ValidateFile("listeners.xml.bak"));
            await Task.WhenAll(store.SaveLastAgentAsync("qwen"), store.RecordAppliedAsync(new string('b', 64)));
            var state = await store.ReadAsync();

            Program.Check(state.LastAgent == "qwen" && state.AppliedHashes.Count == 2, "One project writer prevents preference updates erasing receipts");
            var first = await store.GetBindingAsync("arena");
            var second = await new StudioMetadataStore(storage).GetBindingAsync("arena");

            Program.Check(first == second && first.StartsWith("diff-", StringComparison.Ordinal), "Bindings persist across service instances");
            var updated = storage.Text("studio/studio-state.xml")!;

            Program.Check(updated.Contains("Unknown") && updated.Contains("preserve"), "Unknown listener elements and attributes survive metadata writes");
            var writes = storage.Writes.Count;

            await store.RecordAppliedAsync(hash);

            Program.Check(storage.Writes.Count == writes, "Duplicate receipt is an idempotent no-op");
            Program.Expect<ArgumentException>(() => store.GetBindingAsync("../bad"));
            Program.Expect<ArgumentException>(() => store.RecordAppliedAsync("wrong"));
            await CorruptAsync("<StudioState version=\"1\"><Listeners><Agent id=\"x\" uid=\"wrong\"/></Listeners></StudioState>", false);

            await CorruptAsync("<!DOCTYPE x [<!ENTITY test SYSTEM 'file:///not-read'>]><StudioState version=\"1\"><Listeners>&test;</Listeners></StudioState>", true);

            await ReceiptFailureAsync();
        }

        private static async Task CorruptAsync(string xml, bool dtd)
        {
            var storage = new MemoryProjectStorage();

            storage.Seed("studio/studio-state.xml", xml);
            var store = new StudioMetadataStore(storage);

            try
            {
                await store.SaveLastAgentAsync("meta");
                throw new InvalidOperationException(
                    "Expected corrupt metadata rejection.");
            }
            catch (Exception error) when ((dtd && error is XmlException) || (dtd == false && error is InvalidDataException))
            {
                Program.Check(storage.Text("studio/studio-state.xml") == xml && storage.Writes.Count == 0, "Invalid metadata is preserved without hidden reset");
            }
        }

        private static async Task ReceiptFailureAsync()
        {
            var storage = new MemoryProjectStorage();
            var original = ContainerCodec.Write(ContainerChecks.Fixture());
            var patch = "*** Begin Patch\n*** Update File: x.js\n@@\n-b\n+B\n*** End Patch\n";

            storage.Seed("game.html", original);

            storage.BeforeWrite = path =>
            {
                if (path == "studio/studio-state.xml")
                    throw new IOException(
                        "Injected receipt failure.");
            };

            using var session = await ProjectSession.OpenAsync(storage);

            try
            {
                await session.ApplyAsync("diff-receipt", patch);
                throw new InvalidOperationException(
                    "Expected receipt warning.");
            }
            catch (ProjectMutationException error)
            {
                Program.Check(error.Result.Outcome == MutationOutcomeEnum.CommittedWithWarning && error.Result.Completed == 1, "Receipt failure reports verified commit with warning");
            }

            Program.Check(storage.Text("game.html") != original && (await session.ReadHistoryAsync()).Single().State == HistoryStateEnum.Applied, "Receipt failure never pretends to roll back committed source");
            storage.BeforeWrite = null;
            await session.ChangeHistoryAsync(HistoryDirectionEnum.Undo, new[] { "diff-receipt.xml" });
            var repeat = await session.ApplyAsync("diff-different-name", patch);

            Program.Check(repeat.Outcome == MutationOutcomeEnum.AlreadyReceived && repeat.HistoryName == "diff-receipt.xml", "History fallback prevents replay under a different ID after failed receipt and Undo");
            Program.Check(storage.Text("game.html") == original, "Fallback replay protection leaves undone game unchanged");

            storage.BeforeWrite = path =>
            {
                if (path == "studio/studio-state.xml")
                    throw new IOException("Injected receipt failure before abandoned Redo deletion.");
            };

            var nextPatch = "*** Begin Patch\n*** Update File: x.js\n@@\n-a\n+A\n*** End Patch\n";

            try
            {
                await session.ApplyAsync("diff-next", nextPatch);
                throw new InvalidOperationException("Expected receipt preservation failure.");
            }
            catch (ProjectMutationException error)
            {
                Program.Check(error.Result.Outcome == MutationOutcomeEnum.NotApplied,
                    "Receipt preservation failure is reported before branch admission");
            }

            Program.Check((await session.ReadHistoryAsync()).Count == 1, "Failed replay-receipt preservation keeps Redo intact");
            storage.BeforeWrite = null;
            await session.ApplyAsync("diff-next", nextPatch);
            Program.Check(await session.ReadHistoryDetailAsync("diff-receipt.xml") == null, "New commit deletes the abandoned record");
            var receipt = await session.ApplyAsync("diff-after-delete", patch);
            Program.Check(receipt.Outcome == MutationOutcomeEnum.AlreadyReceived, "Promoted receipt prevents replay after abandoned Redo deletion");
        }
    }
}
