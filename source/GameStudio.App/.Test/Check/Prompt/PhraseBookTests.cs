using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace GameStudio.App
{
    internal static class PhraseBookTests
    {
        public static async Task RunAsync(string root)
        {
            var folder = Path.Combine(root, "phrase-library");
            Directory.CreateDirectory(folder);
            var game = Path.Combine(folder, "game.html");
            var file = Path.Combine(folder, "studio", "prompts.xml");
            File.WriteAllText(game, "untouched game");
            Directory.CreateDirectory(Path.Combine(folder, "studio"));
            File.WriteAllText(file, "<Prompts version='1'><Recent><Prompt>Recent text</Prompt></Recent><Saved><Prompt>Saved text</Prompt></Saved></Prompts>");
            var model = new PromptLibraryModel();
            model.SetGamePath(game);
            await model.LoadAsync();
            Check(model.Phrases.Count == 0, "Legacy prompt libraries need no migration or invented phrases");
            await model.ChangePhraseAsync(new PhraseActionDto(PhraseActionEnum.Save, text: "The theme is Zelda Wind Waker"));
            var first = model.Phrases[0];
            Check(first.CreatedAtUtc.HasValue && first.CreatedAtUtc.Value <= DateTimeOffset.UtcNow, "New phrases record a real UTC creation timestamp");
            await model.ChangePhraseAsync(new PhraseActionDto(PhraseActionEnum.Save, text: "Target 60fps!"));
            var second = model.Phrases[1];
            Check(model.Phrases.Count == 2 && model.Phrases.All(item => item.IsChecked), "New phrases append in order, ticked and ready to use");
            await model.ChangePhraseAsync(new PhraseActionDto(PhraseActionEnum.Check, first.Id, isChecked: false));

            await model.ChangePhraseAsync(new PhraseActionDto(PhraseActionEnum.Save, first.Id, "Use Wind Waker colours"));
            Check(model.Phrases[0].Id == first.Id && model.Phrases[0].IsChecked == false && model.Phrases[1].Id == second.Id,
                "Editing preserves identity, order and individual tick state");
            await model.SaveAsync("Another saved prompt");
            model.Record("Another recent prompt");
            await model.SaveRecentAsync();
            var reopened = new PromptLibraryModel();
            reopened.SetGamePath(game);
            await reopened.LoadAsync();
            Check(reopened.Phrases[0].IsChecked == false && reopened.Phrases[1].IsChecked && reopened.Recent.Contains("Another recent prompt")
                && reopened.IsSaved("Saved text") && reopened.IsSaved("Another saved prompt"), "Phrase text and ticks survive restart alongside Recent and Saved prompts");
            Check(reopened.Phrases[0].CreatedAtUtc == first.CreatedAtUtc && reopened.Phrases[1].CreatedAtUtc == second.CreatedAtUtc,
                "Phrase timestamps survive edits, tick changes, unrelated saves and restart exactly");
            await reopened.ChangePhraseAsync(new PhraseActionDto(PhraseActionEnum.CheckAll, isChecked: true));
            Check(PhraseBookText.Append("Existing request\r\n", reopened.Phrases) == "Existing request\r\n\r\nUse Wind Waker colours.\r\nTarget 60fps!",
                "Add leaves one blank line after existing text and adds selected phrases on new lines with terminal punctuation");
            Check(PhraseBookText.Append("", reopened.Phrases) == "Use Wind Waker colours.\nTarget 60fps!", "An empty prompt gains no leading blank line");
            var once = PhraseBookText.Append("", reopened.Phrases);
            Check(PhraseBookText.Append(once, reopened.Phrases).Split("Use Wind Waker colours.", StringSplitOptions.None).Length == 3,
                "Repeated Add intentionally appends again without duplicate suppression");
            Check(PhraseBookText.Append("Already used.\n\n\n", reopened.Phrases).StartsWith("Already used.\n\nUse", StringComparison.Ordinal), "Existing trailing blank lines normalize to one empty separator line");
            await reopened.ChangePhraseAsync(new PhraseActionDto(PhraseActionEnum.CheckAll, isChecked: false));
            Check(PhraseBookText.Append("unchanged", reopened.Phrases) == "unchanged", "No selected phrases leaves prompt bytes unchanged");
            await reopened.ChangePhraseAsync(new PhraseActionDto(PhraseActionEnum.Delete, first.Id));

            await reopened.ChangePhraseAsync(new PhraseActionDto(PhraseActionEnum.Check, first.Id, isChecked: true));
            Check(reopened.Phrases.Count == 1 && reopened.Phrases[0].Id == second.Id, "Deleting removes the phrase and its tick; stale tick requests silently do nothing");
            var document = XDocument.Load(file);
            document.Root!.Element("PhraseBook")!.Add(new XElement("Phrase", new XAttribute("id", "missing-or-invalid"), "discard"));
            document.Root.Element("PhraseBook")!.Add(new XElement("Phrase", new XAttribute("id", second.Id), "duplicate"));
            document.Root.Element("PhraseBook")!.Elements("Phrase").First().SetAttributeValue("checked", "invalid boolean");
            document.Root.Element("PhraseBook")!.Elements("Phrase").First().SetAttributeValue("createdAtUtc", "invalid timestamp");
            document.Save(file);
            await reopened.LoadAsync();
            Check(reopened.Phrases.Count == 1 && reopened.Phrases[0].IsChecked == false && reopened.Recent.Count != 0 && reopened.Saved.Count != 0,
                "Invalid, duplicate and stale phrase metadata silently falls back without losing valid prompt lists");
            Check(reopened.Phrases[0].CreatedAtUtc == null, "Malformed or missing phrase timestamps remain unknown without inventing dates");
            await reopened.SaveRecentAsync();
            Check(XDocument.Load(file).Root!.Element("PhraseBook")!.Elements("Phrase").Count() == 1, "The next successful save cleans discarded phrase metadata");
            Check(File.ReadAllText(game) == "untouched game", "Phrase persistence never edits the game");
            var otherFolder = Path.Combine(root, "other-phrase-game");
            Directory.CreateDirectory(otherFolder);
            var otherGame = Path.Combine(otherFolder, "game.html");
            File.WriteAllText(otherGame, "other untouched game");
            var other = new PromptLibraryModel();
            other.SetGamePath(otherGame);
            await other.LoadAsync();
            Check(other.Phrases.Count == 0, "Other projects have their own independent phrase book and tick state");
            var punctuation = new[] { "Question?", "Done.", "Wait…", "“Quoted.”", "日本語。" };
            var entries = punctuation.Select(text => new PhraseEntryDto(Guid.NewGuid().ToString("N"), text, true)).ToArray();
            Check(PhraseBookText.Append("", entries) == string.Join("\n", punctuation), "Existing terminal punctuation, including quoted and Unicode endings, stays intact");
            var before = File.ReadAllBytes(file);
            using (var held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                try
                {
                    await reopened.ChangePhraseAsync(new PhraseActionDto(PhraseActionEnum.Delete, second.Id));
                    throw new InvalidOperationException("Locked phrase library unexpectedly changed.");
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    Check(reopened.Phrases.Count == 1 && File.ReadAllBytes(file).SequenceEqual(before), "Failed writes preserve phrase membership and durable prompt bytes");
                }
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
