using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace GameStudio.App
{
    // Owned by the app session, independent of the lifetime of a project's view.
    /// <summary>Manages saved prompts and recent entries for the selected game.</summary>
    internal sealed class PromptLibraryModel
    {
        private readonly List<PromptEntryDto> _recent = new();
        private PromptEntryDto[] _saved = Array.Empty<PromptEntryDto>();
        private PhraseEntryDto[] _phrases = Array.Empty<PhraseEntryDto>();
        private string? _gamePath;
        private bool _loadFailed;
        public IReadOnlyList<string> Recent
            => Array.AsReadOnly(_recent.Select(item => item.Text).ToArray());
        public IReadOnlyList<string> Saved
            => Array.AsReadOnly(_saved.Select(item => item.Text).ToArray());
        public IReadOnlyList<PromptEntryDto> RecentEntries
            => Array.AsReadOnly(_recent.ToArray());
        public IReadOnlyList<PromptEntryDto> SavedEntries
            => Array.AsReadOnly(_saved);

        public IReadOnlyList<PhraseEntryDto> Phrases
            => Array.AsReadOnly(_phrases);

        public UnfinishedPromptDto? Unfinished { get; private set; }
        public bool IsBusy { get; private set; }

        public void SetGamePath(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            _gamePath = Path.GetFullPath(path);
        }

        public void Record(string text)
            => RecordAt(text, DateTimeOffset.UtcNow);

        public void RecordAt(string text, DateTimeOffset? sentAtUtc)
            => RecordTypedAt(text, sentAtUtc, PromptRequestModeEnum.PromptOnly);

        public void RecordTypedAt(string text, DateTimeOffset? sentAtUtc, PromptRequestModeEnum requestType)
            => RecordEntry(new PromptEntryDto(text, sentAtUtc, requestType));

        public void RecordEntry(PromptEntryDto entry)
        {
            ArgumentNullException.ThrowIfNull(entry);
            _recent.RemoveAll(item => item.Matches(entry));
            _recent.Add(entry);
            if (_recent.Count > 20)
                _recent.RemoveRange(0, _recent.Count - 20);
        }

        public bool IsSaved(string text)
            => _saved.Any(item => item.Text == text.Trim());

        public bool IsSaved(PromptEntryDto entry)
            => _saved.Any(item => item.Matches(entry));

        public string[] StoredSnapIds()
        {
            if (_loadFailed || _gamePath == null)
                throw new InvalidOperationException("Prompt library unavailable.");

            var data = ReadLibrary(LibraryPath());
            return data.Saved.Concat(data.Recent).SelectMany(entry => entry.Attachments)
                .Concat(data.Unfinished?.Attachments
                    ?? Array.Empty<PromptAttachmentDto>())
                .Where(item => item.Kind == "Snap").Select(item => item.Id).ToArray();
        }

        public async Task LoadAsync()
        {
            if (IsBusy)
                throw new InvalidOperationException("The prompt library is busy.");
            if (_gamePath == null)
                return;
            var file = LibraryPath();
            IsBusy = true;
            _loadFailed = true;

            try
            {
                var snapshot = await Task.Run(() => ReadLibrary(file));
                Unfinished = snapshot.Unfinished;
                _saved = snapshot.Saved;
                _phrases = snapshot.Phrases;
                _recent.Clear();
                _recent.AddRange(snapshot.Recent.TakeLast(20));
                _loadFailed = false;
            }
            finally
            {
                IsBusy = false;
            }
        }

        public Task SaveAsync(string text, bool remove = false)
            => SaveCoreAsync(text, remove, null, null);

        public Task SaveTypedAsync(string text, PromptRequestModeEnum requestType, bool remove)
            => SaveCoreAsync(text, remove, null, requestType);

        public Task SaveFromRecentAsync(PromptEntryDto entry, bool remove = false)
        {
            ArgumentNullException.ThrowIfNull(entry);

            return SaveCoreAsync(entry.Text, remove, entry, null);
        }

        private async Task SaveCoreAsync(string text, bool remove, PromptEntryDto? source, PromptRequestModeEnum? requestType)
        {
            if (source == null)
                ArgumentException.ThrowIfNullOrWhiteSpace(text);
            if (IsBusy)
                throw new InvalidOperationException("The prompt library is busy. Try again shortly.");
            if (_loadFailed)
                throw new InvalidOperationException("Prompts did not load. Fix prompts.xml and reopen the project before saving.");
            var file = LibraryPath();
            var trimmed = text.Trim();
            bool Match(PromptEntryDto item)
                => source != null
                ? item.Matches(source)
                : item.Text == trimmed && item.Attachments.Count == 0 && (requestType == null || requestType == item.RequestType);
            var previous = _saved.FirstOrDefault(Match);
            var recentEntry = _recent.LastOrDefault(Match);

            var sentAt = source?.SentAtUtc
                ?? previous?.SentAtUtc
                ?? recentEntry?.SentAtUtc;

            var type = requestType
                ?? source?.RequestType
                ?? previous?.RequestType
                ?? recentEntry?.RequestType
                ?? PromptRequestModeEnum.PromptOnly;

            var next = _saved.Where(item => Match(item) == false).ToList();
            if (remove == false)
                next.Add(new PromptEntryDto(trimmed, sentAt, type, source?.Attachments) { SavedAtUtc = DateTimeOffset.UtcNow });
            var recent = _recent.ToArray();
            IsBusy = true;

            try
            {
                await Task.Run(() => WriteLibrary(file, recent, next, _phrases));
                _saved = next.ToArray();
            }
            finally
            {
                IsBusy = false;
            }
        }

        public async Task DeleteRecentAsync(string text, PromptEntryDto? entry = null)
        {
            if (entry == null)
                ArgumentException.ThrowIfNullOrWhiteSpace(text);
            if (IsBusy || _loadFailed)
                throw new InvalidOperationException(
                    "The prompt library is busy or did not load. The recent prompt was not removed.");

            var file = LibraryPath();
            var trimmed = text.Trim();
            bool Match(PromptEntryDto item)
                => entry == null
                ? item.Text == trimmed && item.Attachments.Count == 0
                : item.Matches(entry);
            var removed = _recent.Where(Match).ToArray();
            var next = _recent.Where(item => Match(item) == false).ToArray();
            var saved = _saved.ToArray();
            IsBusy = true;

            try
            {
                await Task.Run(() => WriteLibrary(file, next, saved, _phrases));
                _recent.RemoveAll(item => removed.Any(old => ReferenceEquals(old, item)));
            }
            finally
            {
                IsBusy = false;
            }
        }

        public async Task ClearRecentAsync()
        {
            if (IsBusy || _loadFailed)
                throw new InvalidOperationException(
                    "The prompt library is busy or did not load. Recent prompts were not cleared.");

            var file = LibraryPath();
            var removed = _recent.ToArray();
            var saved = _saved.ToArray();
            IsBusy = true;

            try
            {
                await Task.Run(() => WriteLibrary(file, Array.Empty<PromptEntryDto>(), saved, _phrases));
                _recent.RemoveAll(item => removed.Any(old => ReferenceEquals(old, item)));
            }
            finally
            {
                IsBusy = false;
            }
        }

        public async Task SaveDraftAsync(string text, IReadOnlyList<PromptAttachmentDto> attachments)
        {
            ArgumentNullException.ThrowIfNull(text);
            ArgumentNullException.ThrowIfNull(attachments);

            var previous = Unfinished;
            var empty = string.IsNullOrWhiteSpace(text) && attachments.Count == 0;
            if (empty && previous == null || previous != null && previous.Text == text && previous.Attachments.SequenceEqual(attachments))
                return;
            if (_loadFailed || IsBusy)
                throw new InvalidOperationException("The prompt library is busy or unavailable.");

            await PersistAsync(empty
                ? null
                : new UnfinishedPromptDto(text, attachments));
        }

        public Task SaveRecentAsync()
            => PersistAsync(null);

        private async Task PersistAsync(UnfinishedPromptDto? draft)
        {
            if (IsBusy || _loadFailed)
                throw new InvalidOperationException("The prompt library is busy or did not load; recent prompts were kept in memory.");
            var file = LibraryPath();
            var snapshot = _recent.ToArray();
            var saved = _saved.ToArray();
            IsBusy = true;

            try
            {
                await Task.Run(() => WriteLibrary(file, snapshot, saved, _phrases, draft));
                Unfinished = draft;
            }
            finally
            {
                IsBusy = false;
            }
        }

        public async Task ChangePhraseAsync(PhraseActionDto command)
        {
            ArgumentNullException.ThrowIfNull(command);
            if (IsBusy || _loadFailed)
                throw new InvalidOperationException("The prompt library is busy or did not load.");

            var next = _phrases.ToList();
            var index = next.FindIndex(item => item.Id == command.Id);
            switch (command.Action)
            {
                case PhraseActionEnum.Save:
                    ArgumentException.ThrowIfNullOrWhiteSpace(command.Text);
                    if (command.Id.Length == 0)
                        next.Add(new PhraseEntryDto(Guid.NewGuid().ToString("N"), command.Text.Trim(), true, DateTimeOffset.UtcNow));
                    else if (index >= 0)
                        next[index] = new PhraseEntryDto(command.Id, command.Text.Trim(), next[index].IsChecked, next[index].CreatedAtUtc);
                    else
                        return;
                    break;
                case PhraseActionEnum.Delete:
                    if (index < 0)
                        return;
                    next.RemoveAt(index);
                    break;
                case PhraseActionEnum.Check:
                    if (index < 0)
                        return;
                    next[index] = new PhraseEntryDto(command.Id, next[index].Text, command.IsChecked, next[index].CreatedAtUtc);
                    break;
                case PhraseActionEnum.CheckAll:
                    next = next.Select(item => new PhraseEntryDto(item.Id, item.Text, command.IsChecked, item.CreatedAtUtc)).ToList();
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(command));
            }

            var file = LibraryPath();
            var recent = _recent.ToArray();
            var saved = _saved.ToArray();
            var phrases = next.ToArray();
            IsBusy = true;

            try
            {
                await Task.Run(() => WriteLibrary(file, recent, saved, phrases));
                _phrases = phrases;
            }
            finally
            {
                IsBusy = false;
            }
        }

        private sealed record PromptSnapshotDto(PromptEntryDto[] Recent, PromptEntryDto[] Saved, PhraseEntryDto[] Phrases, UnfinishedPromptDto? Unfinished = null);

        private static PromptSnapshotDto ReadLibrary(string file)
        {
            RejectLink(file);
            if (File.Exists(file) == false)
                return new PromptSnapshotDto(Array.Empty<PromptEntryDto>(), Array.Empty<PromptEntryDto>(), Array.Empty<PhraseEntryDto>());

            // Snap retention may read the previous version while an atomic save replaces it.
            using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreWhitespace = true, MaxCharactersInDocument = 4 * 1024 * 1024 });
            var document = XDocument.Load(reader);
            var root = document.Root;
            var recent = root?.Element("Recent");
            var saved = root?.Element("Saved");
            if (root == null || root.Name != "Prompts" || recent == null || saved == null || (string?)root.Attribute("version") != "1"
                || root.Elements().Any(item => item.Name != "Recent" && item.Name != "Saved" && item.Name != "PhraseBook" && item.Name != "Draft")
                || root.Elements("Draft").Count() > 1
                || root.Elements("Recent").Count() != 1 || root.Elements("Saved").Count() != 1 || root.Elements("PhraseBook").Count() > 1)
                throw new InvalidDataException("Unsupported prompt library format: prompts.xml");

            static PromptEntryDto[] ReadSection(XElement section)
            {
                if (section.Elements().Any(item => item.Name != "Prompt"))
                    throw new InvalidDataException("Unsupported prompt entry in prompts.xml.");

                var entries = new List<PromptEntryDto>();
                foreach (var item in section.Elements("Prompt"))
                {
                    var attachments = item.Elements("Attachment").Select(PromptAttachmentDto.Read).ToArray();
                    if (string.IsNullOrWhiteSpace(item.Value) && attachments.Length == 0)
                        continue;

                    var entry = new PromptEntryDto(item.Value, ReadDate(item), ReadType(item), attachments)
                    {
                        SavedAtUtc = ReadDate(item, "savedAtUtc")
                    };

                    if (entries.Any(existing => existing.Matches(entry)) == false)
                        entries.Add(entry);
                }

                return entries.ToArray();
            }

            static PromptRequestModeEnum ReadType(XElement item)
                => (string?)item.Attribute("type") switch
                {
                    "Project" => PromptRequestModeEnum.Project,
                    "Resource" => PromptRequestModeEnum.Resource,
                    "Plan" => PromptRequestModeEnum.Plan,
                    _ => PromptRequestModeEnum.PromptOnly
                };

            static DateTimeOffset? ReadDate(XElement item, string attribute = "sentAtUtc")
            {
                return DateTimeOffset.TryParseExact((string?)item.Attribute(attribute), "O", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var value)
                    ? value.ToUniversalTime()
                    : null;
            }

            var phrases = root.Element("PhraseBook")?.Elements("Phrase")
                .Where(item => Guid.TryParseExact((string?)item.Attribute("id"), "N", out _) && string.IsNullOrWhiteSpace(item.Value) == false)
                .Select(item => new PhraseEntryDto((string)item.Attribute("id")!, item.Value.Trim(),
                    bool.TryParse((string?)item.Attribute("checked"), out var value) && value, ReadDate(item, "createdAtUtc")))
                .DistinctBy(item => item.Id, StringComparer.Ordinal).ToArray()
                ?? Array.Empty<PhraseEntryDto>();

            var unfinished = root.Element("Draft");

            return new PromptSnapshotDto(ReadSection(recent), ReadSection(saved), phrases, unfinished == null
                ? null
                : UnfinishedPromptDto.Read(unfinished));
        }

        private void WriteLibrary(string file, IEnumerable<PromptEntryDto> recent, IEnumerable<PromptEntryDto> saved, IEnumerable<PhraseEntryDto> phrases)
            => WriteLibrary(file, recent, saved, phrases, Unfinished);

        private static void WriteLibrary(string file, IEnumerable<PromptEntryDto> recent, IEnumerable<PromptEntryDto> saved,
            IEnumerable<PhraseEntryDto> phrases, UnfinishedPromptDto? draft)
        {
            RejectLink(file);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";

            try
            {
                var document = new XDocument(new XElement("Prompts", new XAttribute("version", "1"),
                    new XElement("Recent", recent.Select(WriteEntry)),
                    new XElement("Saved", saved.Select(WriteEntry)),
                    new XElement("PhraseBook", phrases.Select(WritePhrase)), draft?.Write()));

                if (document.ToString().Length > 4 * 1024 * 1024 - 1024)
                    throw new IOException("Prompt library exceeds its 4 MiB limit.");
                document.Save(temp);
                File.Move(temp, file, true);
            }
            finally
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
        }

        private static XElement WritePhrase(PhraseEntryDto item)
        {
            var element = new XElement("Phrase", new XAttribute("id", item.Id), new XAttribute("checked", item.IsChecked), item.Text);
            if (item.CreatedAtUtc is { } date)
                element.SetAttributeValue("createdAtUtc", date.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));

            return element;
        }

        private static XElement WriteEntry(PromptEntryDto item)
        {
            var element = new XElement("Prompt", new XAttribute("type", item.RequestType.ToString()), item.Text, item.Attachments.Select(a => a.Write()));
            if (item.SavedAtUtc is { } saved)
                element.SetAttributeValue("savedAtUtc", saved.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            if (item.SentAtUtc is { } date)
                element.SetAttributeValue("sentAtUtc", date.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));

            return element;
        }

        private string LibraryPath()
        {
            var game = _gamePath
                ?? throw new InvalidOperationException("Load a project before saving prompts.");

            var folder = Path.GetDirectoryName(game)
                ?? throw new InvalidOperationException("Project directory missing.");

            if (File.Exists(game) == false || (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("The project is unavailable or is a linked directory.");
            return Path.Combine(folder, "studio", "prompts.xml");
        }

        private static void RejectLink(string file)
        {
            for (var current = Path.GetFullPath(file); current != null; current = Path.GetDirectoryName(current))
            {
                try
                {
                    if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException(
                            "Prompts cannot use a linked file or directory.");
                }
                catch (FileNotFoundException)
                {
                    // A missing library or parent is created only on a write.
                }
                catch (DirectoryNotFoundException)
                {
                    // Continue checking existing ancestors before creating the studio folder.
                }
            }
        }
    }
}
