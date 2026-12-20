using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace GameStudio.App
{
    internal static class ProjectStudioStateTests
    {
        public static async Task RunAsync(string root)
        {
            var folder = NativeProjectFixture.Create(root, "state-persistence");
            var path = Path.Combine(folder, "studio", "studio-state.xml");
            var uid = Guid.NewGuid().ToString("N");
            var hash = new string('a', 64);
            var original = "<Listeners extra='keep'><Agent id='meta-ai' uid='" + uid + "'/><Applied sha256='" + hash + "'/><Future value='keep'/></Listeners>";
            var current = "<StudioState version='1'><Preferences/>" + original + "</StudioState>";
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, current);
            using var files = new ProjectFilesProxy(folder);
            NativeProjectFixture.Connect(files);

            Check(files.LoadLastAgent() == null, "A game without an agent preference starts with no selection");
            Check(files.LoadIncludeScreenshot(), "An existing game without a camera preference defaults to on");
            Check(files.ListenerId("meta-ai") == "diff-" + uid && files.WasPatchApplied(hash), "Studio reads the stored listener ID and applied-patch receipt");

            await Task.WhenAll(Enumerable.Range(0, 24).Select(async index =>
            {
                await files.Engine!.Metadata.SaveLastAgentAsync(index % 2 == 0
                    ? "meta-ai"
                    : "claude");

                await files.Engine.Metadata.RecordAppliedAsync(index.ToString("x64"));

                await files.Engine.Metadata.GetBindingAsync("agent-" + index);

                await files.Engine.Metadata.SaveIncludeScreenshotAsync(index % 2 == 0);
            }));

            files.SaveLastAgent("claude");
            files.SaveIncludeScreenshot(false);
            using (var reopened = new ProjectFilesProxy(folder))
            {
                Check(reopened.LoadLastAgent() == "claude", "Per-game selection survives reopening");
                Check(reopened.LoadIncludeScreenshot() == false, "The camera-off preference survives reopening through the XML reader");
                Check((await files.Engine!.Metadata.ReadAsync()).IncludeScreenshot == false,
                    "Native metadata reads the same saved camera-off preference");
                Check(Enumerable.Range(0, 24).All(index => reopened.WasPatchApplied(index.ToString("x64"))), "Concurrent preference, receipt and binding writes lose no metadata");
                Check(reopened.ListenerId("meta-ai") == "diff-" + uid, "Preference writes never regenerate listener identity");
            }

            Check(XNode.DeepEquals(XElement.Parse(original).Element("Future"), XDocument.Load(path).Root!.Element("Listeners")!.Element("Future")),
                "Preference and receipt writes retain unknown listener elements");
            Check(files.CaptureSource().CopyHtml().AsSpan().SequenceEqual(File.ReadAllBytes(files.ActiveGamePath)),
                "Game source handoff excludes separate native metadata");

            Check(File.Exists(path) && File.Exists(Path.Combine(folder, "studio-state.xml")) == false,
                "Native metadata writes only studio/studio-state.xml");
            var good = File.ReadAllBytes(path);
            File.WriteAllText(path, "<StudioState version='2'><Listeners/></StudioState>");
            Rejects<InvalidDataException>(() => files.LoadLastAgent());
            Check(File.ReadAllText(path).Contains("version='2'", StringComparison.Ordinal), "Unsupported state is preserved");
            File.WriteAllText(path, "<!DOCTYPE x [<!ENTITY e SYSTEM 'file:///unread'>]><StudioState version='1'><Listeners>&e;</Listeners></StudioState>");
            Rejects<XmlException>(() => files.LoadLastAgent());
            File.WriteAllBytes(path, good);
            Rejects<ArgumentException>(() => files.SaveLastAgent("../invalid"));
            Rejects<ArgumentException>(() => files.RecordAppliedPatch("invalid"));

            var fresh = Path.Combine(root, "fresh-state");
            Directory.CreateDirectory(fresh);
            File.WriteAllText(Path.Combine(fresh, "game.html"), "fresh private game");
            using (var other = new ProjectFilesProxy(fresh))
            {
                Check(other.LoadLastAgent() == null, "A new game creates valid empty state");
                Check(other.LoadIncludeScreenshot(), "Another game's camera starts on independently");
                other.SaveIncludeScreenshot(true);
                Check(files.LoadIncludeScreenshot() == false, "Another game's camera save cannot overwrite this game's preference");
                Check(other.ListenerId("meta-ai") != "diff-" + uid, "Different games receive different pair identities");
                other.SaveLastAgent("gemini");
                Check(files.LoadLastAgent() == "claude", "Other game's agent choice remains independent");
            }

            var partial = Path.Combine(root, "interrupted-state");
            var metadata = Directory.CreateDirectory(Path.Combine(partial, "studio"));
            var published = Path.Combine(metadata.FullName, "studio-state.xml");
            var malformed = "<StudioState version='1'><Listeners><Agent id='meta-ai' uid='bad'/></Listeners></StudioState>";
            File.WriteAllText(published, malformed);
            Rejects<InvalidDataException>(() => ProjectStudioState.LastAgent(published));
            Check(File.ReadAllText(published) == malformed, "An invalid binding cannot trigger a silent state reset");

            File.WriteAllText(published, current);
            File.WriteAllText(published + "." + Guid.NewGuid().ToString("N") + ".tmp", "incomplete");
            Check(ProjectStudioState.PairId(published, "meta-ai") == "diff-" + uid,
                "An unpublished temporary file cannot replace a saved binding");
            var moved = Path.Combine(root, "renamed-state");
            Directory.Move(partial, moved);
            Check(ProjectStudioState.PairId(Path.Combine(moved, "studio", "studio-state.xml"), "meta-ai") == "diff-" + uid
                && ProjectStudioState.Contains(Path.Combine(moved, "studio", "studio-state.xml"), hash), "Whole-game folder rename preserves listener identity and replay receipts");

            var model = new ProjectSelectionModel();
            var first = model.Request();
            await model.EnterAsync();
            var idle = model.WhenIdle;
            var second = model.Request();
            var waiting = model.EnterAsync();
            Check(model.IsSwitching && idle.IsCompleted == false && waiting.IsCompleted == false && model.IsCurrent(first) == false,
                "Queued switching invalidates older requests while keeping admission closed");
            model.Complete();
            await waiting;
            Check(model.IsSwitching && model.IsCurrent(second) && idle.IsCompleted == false, "Admission stays closed until the final switch completes");
            model.Complete();
            await idle;
            Check(model.IsSwitching == false, "Shutdown can await every queued switch");
            files.Dispose();

            await files.EngineCompletion;
            Check(files.EngineCompletion.IsCompletedSuccessfully, "The fixture drains its engine lifetime before deleting project lock files");
        }

        private static void Rejects<T>(Action action) where T : Exception
        {
            try
            {
                action();
            }
            catch (T)
            {
                Console.WriteLine("PASS Rejected " + typeof(T).Name);

                return;
            }

            throw new InvalidOperationException("Expected " + typeof(T).Name);
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
