using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace GameStudio.App
{
    internal static class PromptTimestampTests
    {
        public static async Task RunAsync(string root)
        {
            var folder = Path.Combine(root, "prompt-timestamps");
            Directory.CreateDirectory(folder);
            var game = Path.Combine(folder, "game.html");
            var file = Path.Combine(folder, "studio", "prompts.xml");
            File.WriteAllText(game, "untouched game");
            Directory.CreateDirectory(Path.Combine(folder, "studio"));
            File.WriteAllText(file, "<Prompts version='1'><Recent><Prompt>Old recent</Prompt></Recent><Saved><Prompt>Old saved</Prompt></Saved></Prompts>");
            var model = new PromptLibraryModel();
            model.SetGamePath(game);
            await model.LoadAsync();
            Check(model.RecentEntries[0].SentAtUtc == null && model.SavedEntries[0].SentAtUtc == null,
                "Legacy recent/saved entries load without invented dates");

            var posted = new DateTimeOffset(2026, 11, 15, 10, 30, 0, TimeSpan.Zero);
            var later = posted.AddDays(10);
            model.RecordAt(" Original\nlines ", posted);
            await model.SaveRecentAsync();

            var source = model.RecentEntries[^1];
            await model.SaveFromRecentAsync(source);

            model.RecordAt(source.Text, later);
            await model.SaveRecentAsync();

            var beforeSave = DateTimeOffset.UtcNow;
            await model.SaveAsync("Never posted draft");
            var restarted = new PromptLibraryModel();
            restarted.SetGamePath(game);
            await restarted.LoadAsync();
            Check(restarted.RecentEntries[^1].SentAtUtc == later && restarted.SavedEntries.Single(item => item.Text == source.Text).SentAtUtc == posted,
                "Reposting moves the Recent date while Saved keeps its original source date across restart");
            Check(restarted.SavedEntries.Single(item => item.Text == "Never posted draft").SentAtUtc == null,
                "Saving an unsent draft does not invent a sent time");
            Check(restarted.SavedEntries.Single(item => item.Text == "Never posted draft").SavedAtUtc >= beforeSave
                && restarted.SavedEntries.Single(item => item.Text == source.Text).SavedAtUtc > posted,
                "Saved drafts and saved recent prompts retain their own save dates across restart");
            Check(source.SentAtUtc == posted && source.Text == "Original\nlines", "Captured prompt metadata is immutable and preserves literal text");
            var xml = XDocument.Load(file);
            Check((string?)xml.Root?.Attribute("version") == "1" && xml.Descendants("Prompt").Any(item => item.Attribute("sentAtUtc") != null),
                "Dates are optional attributes in the existing version-one XML format");
            Check(xml.Root!.Element("Saved")!.Elements("Prompt").Select(item => item.Value.Trim()).Contains(source.Text),
                "The former text-only XML reader still reads timestamped entries");
            var saved = restarted.SavedEntries.ToArray();
            await restarted.ClearRecentAsync();
            Check(restarted.Recent.Count == 0 && restarted.SavedEntries.SequenceEqual(saved), "Clear prompts removes only Recent and preserves Saved text and dates");

            await restarted.LoadAsync();
            Check(restarted.Recent.Count == 0 && restarted.SavedEntries.SequenceEqual(saved), "Cleared Recent remains empty after restart");
            restarted.RecordAt("Keep after failed clear", later);
            await restarted.SaveRecentAsync();
            var previousBytes = File.ReadAllBytes(file);

            using (var held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                try
                {
                    await restarted.ClearRecentAsync();
                    throw new InvalidOperationException(
                        "A locked library was unexpectedly cleared.");
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    Check(restarted.Recent.Single() == "Keep after failed clear", "Failed clear preserves in-memory Recent");
                }
            }

            Check(File.ReadAllBytes(file).SequenceEqual(previousBytes), "Failed clear preserves all XML bytes");
            var clearing = restarted.ClearRecentAsync();
            restarted.RecordAt("Posted after clear began", later.AddHours(1));
            await clearing;

            await restarted.SaveRecentAsync();
            Check(restarted.Recent.SequenceEqual(new[] { "Posted after clear began" }), "A prompt posted after clearing starts is retained");
            File.WriteAllText(file, "<Prompts version='1'><Recent/><Saved><Prompt sentAtUtc='not-a-date'>Kept text</Prompt></Saved></Prompts>");
            await restarted.LoadAsync();
            Check(restarted.Saved.Single() == "Kept text" && restarted.SavedEntries.Single().SentAtUtc == null,
                "Unrecognised optional timestamp metadata shows Unknown without losing the prompt");
            Check(PromptTimestampFormatter.Format(null, posted) == "Date unknown", "Unknown timestamps have an explicit presentation");
            Check(PromptTimestampFormatter.Relative(posted, posted.AddHours(1)) == "1 hour ago"
                && PromptTimestampFormatter.Relative(posted, posted.AddDays(14)) == "2 weeks ago"
                && PromptTimestampFormatter.Relative(posted, posted.AddSeconds(20)) == "just now"
                && PromptTimestampFormatter.Relative(posted.AddHours(1), posted) == "in 1 hour",
                "Relative date hints handle singular, plural, recent and future timestamps");
            Check(File.ReadAllText(game) == "untouched game", "Prompt timestamp/clear operations never change game bytes");
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
