using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml;

namespace GameStudio.App
{
    internal static class PromptLibraryTests
    {
        private static async Task AttachmentsAsync(string root)
        {
            var game = Path.Combine(root, "attachment-test", "game.html");
            Directory.CreateDirectory(Path.GetDirectoryName(game)!);
            File.WriteAllText(game, "unchanged");
            var library = new PromptLibraryModel();
            library.SetGamePath(game);
            await library.LoadAsync();
            var snap = new PromptAttachmentDto("Snap", new string('a', 64), "Original");
            var resource = new PromptAttachmentDto("Resource", "abc", "Story", "Game");
            var items = new[] { PromptAttachmentDto.Game, snap, resource };
            var plain = new PromptEntryDto(" Same ", null, PromptRequestModeEnum.PromptOnly, items);
            var change = new PromptEntryDto("Same", null, PromptRequestModeEnum.Project, items);
            library.RecordEntry(plain);
            library.RecordEntry(new PromptEntryDto("Same", null, PromptRequestModeEnum.PromptOnly, items.Reverse()));
            library.RecordEntry(change);
            library.RecordEntry(new PromptEntryDto("", null, PromptRequestModeEnum.PromptOnly, new[] { snap }));
            await library.SaveFromRecentAsync(plain);

            await library.SaveFromRecentAsync(change);

            await library.LoadAsync();
            Check(library.Recent.Count == 3 && library.RecentEntries[0].Attachments.SequenceEqual(items.Reverse()),
                "Attachment order survives recall and is ignored for duplicate detection");
            Check(library.RecentEntries[^1].Text.Length == 0 && library.RecentEntries[^1].Attachments.Single() == snap,
                "Files-only prompts round trip");
            Check(library.SavedEntries[1].DraftItems.SequenceEqual(new[] { PromptAttachmentDto.Change, snap, resource }),
                "Change requests regenerate the project once");
            await library.SaveFromRecentAsync(change, true);

            await library.DeleteRecentAsync(plain.Text, plain);

            await library.LoadAsync();
            Check(library.SavedEntries.Single().Matches(plain) && library.RecentEntries.First().Matches(change),
                "Removing one entry keeps same-text variants independent");
        }

        public static async Task RunAsync(string root)
        {
            await PromptTimestampTests.RunAsync(root);

            await AttachmentsAsync(root);

            await CheckLinkedStudioAsync(root);

            var folder = Path.Combine(root, "prompt-library");
            Directory.CreateDirectory(folder);
            var game = Path.Combine(folder, "game.html");
            File.WriteAllText(game, "unchanged game bytes");
            var model = new PromptLibraryModel();
            model.SetGamePath(game);
            await model.LoadAsync();
            model.Record(" First ");
            model.Record("Second");
            model.Record("First");
            Check(model.Recent.SequenceEqual(new[] { "Second", "First" }), "Recent prompts deduplicate and place newest at the bottom");
            Check(model.Saved.Count == 0, "Posting does not silently save prompts");
            await model.SaveAsync(" First ");

            await model.SaveAsync("Second");

            await model.SaveAsync("First");
            Check(model.Saved.SequenceEqual(new[] { "Second", "First" }), "Saved prompts are trimmed, unique and ordered independently");
            await model.SaveRecentAsync();
            var restarted = new PromptLibraryModel();
            restarted.SetGamePath(game);
            await restarted.LoadAsync();
            Check(restarted.Recent.SequenceEqual(new[] { "Second", "First" }) && restarted.IsSaved("First"), "Recent and saved prompts independently survive an app restart");
            await restarted.SaveAsync("First", true);
            Check(restarted.IsSaved("First") == false && restarted.Recent.Contains("First"), "Deleting a saved prompt does not delete recent history");
            await restarted.DeleteRecentAsync(" Second ");
            Check(restarted.Recent.Contains("Second") == false && restarted.IsSaved("Second"), "Deleting a recent prompt preserves its separately saved copy");
            var afterDelete = new PromptLibraryModel();
            afterDelete.SetGamePath(game);
            await afterDelete.LoadAsync();
            Check(afterDelete.Recent.SequenceEqual(new[] { "First" }) && afterDelete.IsSaved("Second"), "Recent deletion persists across restart without pruning saved prompts");
            var libraryPath = Path.Combine(folder, "studio", "prompts.xml");
            Check(File.Exists(libraryPath) && File.Exists(Path.Combine(folder, "prompts.xml")) == false,
                "First prompt save creates studio/prompts.xml without a root copy");
            var beforeFailure = File.ReadAllBytes(libraryPath);

            using (var held = new FileStream(libraryPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                try
                {
                    await restarted.DeleteRecentAsync("First");
                    throw new InvalidOperationException(
                        "A locked prompt library was unexpectedly replaced.");
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    Check(restarted.Recent.Contains("First") && restarted.IsSaved("Second"), "Failed recent deletion preserves in-memory prompt membership");
                }
            }

            Check(File.ReadAllBytes(libraryPath).SequenceEqual(beforeFailure), "Failed recent deletion preserves prompt file bytes");
            Check(File.ReadAllText(game) == "unchanged game bytes", "Prompt persistence leaves game bytes untouched");
            for (var index = 0; index < 25; index++)
                restarted.Record("Prompt " + index);
            Check(restarted.Recent.Count == 20 && restarted.Recent[0] == "Prompt 5" && restarted.Recent[^1] == "Prompt 24", "Recent prompts retain only the newest 20");
            restarted.Record(" Prompt 5 ");
            await restarted.SaveRecentAsync();
            var bounded = new PromptLibraryModel();
            bounded.SetGamePath(game);
            await bounded.LoadAsync();
            Check(bounded.Recent.Count == 20 && bounded.Recent[^1] == "Prompt 5" && bounded.Recent.Distinct().Count() == 20, "Bounded history restores order and moves duplicates to the bottom");
            Check(bounded.Saved.SequenceEqual(new[] { "Second" }), "Recent retention does not prune explicitly saved prompts");
            var other = Path.Combine(root, "other-prompts");
            Directory.CreateDirectory(other);
            File.WriteAllText(Path.Combine(other, "game.html"), "other game");
            var isolated = new PromptLibraryModel();
            isolated.SetGamePath(Path.Combine(other, "game.html"));
            await isolated.LoadAsync();
            Check(isolated.Saved.Count == 0 && isolated.Recent.Count == 0, "Projects have isolated recent and saved prompts");

            var unified = System.Xml.Linq.XDocument.Load(Path.Combine(folder, "studio", "prompts.xml"));
            Check(unified.Root?.Name == "Prompts" && unified.Root.Element("Recent")?.Elements("Prompt").Count() == 20
                && unified.Root.Element("Saved")?.Elements("Prompt").Count() == 1,
                "A single prompts.xml stores both recent and saved sections");

            var renamed = folder + "-renamed";
            Directory.Move(folder, renamed);
            restarted.SetGamePath(Path.Combine(renamed, "game.html"));
            await restarted.SaveAsync("Saved after rename");
            Check(File.Exists(Path.Combine(renamed, "studio", "prompts.xml")), "Saved library moves with a project rename and remains writable");
            Directory.Move(renamed, folder);
            restarted.SetGamePath(game);
            File.WriteAllText(Path.Combine(folder, "studio", "prompts.xml"), "<!DOCTYPE x [<!ENTITY e SYSTEM 'file:///x'>]><Prompts version='1'><Recent/><Saved><Prompt>&e;</Prompt></Saved></Prompts>");

            try
            {
                await restarted.LoadAsync();
                throw new InvalidOperationException("Unsafe saved prompts were accepted.");
            }
            catch (XmlException)
            {
                Console.WriteLine("PASS Prompt XML rejects external entities");
            }

            try
            {
                await restarted.SaveAsync("Do not overwrite corrupt data");
                throw new InvalidOperationException("Corrupt library was overwritten.");
            }
            catch (InvalidOperationException error) when (error.Message.StartsWith("Prompts did not load", StringComparison.Ordinal))
            {
                Console.WriteLine("PASS Failed library load prevents destructive overwrite");
            }
        }

        public static async Task CheckLinkedStudioAsync(string root)
        {
            var folder = Path.Combine(root, "linked-prompt-project");
            var outside = Path.Combine(root, "outside-prompt-project");
            Directory.CreateDirectory(folder);
            Directory.CreateDirectory(outside);
            var game = Path.Combine(folder, "game.html");
            File.WriteAllText(game, "unchanged");
            var link = Path.Combine(folder, "studio");
            Directory.CreateSymbolicLink(link, outside);

            try
            {
                var model = new PromptLibraryModel();
                model.SetGamePath(game);

                try
                {
                    await model.LoadAsync();
                    throw new InvalidOperationException(
                        "A linked studio directory was accepted.");
                }
                catch (IOException)
                {
                    Check(Directory.GetFiles(outside).Length == 0,
                        "Prompt load rejects a linked studio ancestor without touching its target");
                }
            }
            finally
            {
                Directory.Delete(link);
            }
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }
    }
}
