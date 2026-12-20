using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace GameStudio.Engine
{
    /// <summary>Persists Studio-owned project metadata and agent bindings independently of game source.</summary>
    public sealed class StudioMetadataStore
    {
        private readonly IProjectStorage _storage;
        private readonly IEngineIdentitySource _identities;

        public StudioMetadataStore(IProjectStorage storage)
            : this(storage, new EngineIdentitySource())
        {
        }

        public StudioMetadataStore(IProjectStorage storage, IEngineIdentitySource identities)
        {
            _storage = storage
                ?? throw new ArgumentNullException(nameof(storage));

            _identities = identities
                ?? throw new ArgumentNullException(nameof(identities));
        }

        public Task<StudioMetadataDto> ReadAsync(CancellationToken cancellation = default)
            => Task.Run(() => InspectCoreAsync(cancellation), cancellation);

        // Read-only snapshot for callers already holding the project mutation lease.
        internal async Task<StudioMetadataDto> ReadSnapshotAsync(CancellationToken cancellation = default)
        {
            var loaded = await LoadAsync(cancellation).ConfigureAwait(false);
            return Snapshot(loaded.Document);
        }

        public Task<string> GetBindingAsync(string agentId, CancellationToken cancellation = default)
        {
            Agent(agentId);

            return Task.Run(() => BindingCoreAsync(agentId, cancellation), cancellation);
        }

        public Task SaveLastAgentAsync(string agentId, CancellationToken cancellation = default)
        {
            Agent(agentId);

            return Task.Run(() => PreferenceCoreAsync("lastAgent", agentId, cancellation), cancellation);
        }

        public Task SaveIncludeScreenshotAsync(bool includeScreenshot, CancellationToken cancellation = default)
            => Task.Run(() => PreferenceCoreAsync("includeScreenshot", includeScreenshot
                ? "true"
                : "false", cancellation), cancellation);

        public Task SaveResourceModeAsync(bool enabled, CancellationToken cancellation = default)
            => Task.Run(() => PreferenceCoreAsync("resourceMode", enabled
                ? "true"
                : "false", cancellation), cancellation);

        public Task RecordAppliedAsync(string hash, CancellationToken cancellation = default)
        {
            Hash(hash);

            return Task.Run(() => RecordCoreAsync(hash, cancellation), cancellation);
        }

        public Task SaveAgentPageAsync(AgentPageDto page, CancellationToken cancellation = default)
        {
            if (page == null)
                throw new ArgumentNullException(nameof(page));

            return Task.Run(() => AgentPageCoreAsync(page, cancellation), cancellation);
        }

        private async Task AgentPageCoreAsync(AgentPageDto page, CancellationToken cancellation)
        {
            var mutation = await _storage.AcquireMutationAsync(cancellation).ConfigureAwait(false);

            try
            {
                var loaded = await LoadAsync(cancellation).ConfigureAwait(false);
                var preferences = loaded.Document.Root!.Element("Preferences");

                if (preferences == null)
                {
                    preferences = new XElement("Preferences");
                    loaded.Document.Root.AddFirst(preferences);
                }

                var existing = preferences.Elements("AgentPage").Where(item => (string?)item.Attribute("id") == page.AgentId).ToArray();
                if (existing.Length == 1 && (string?)existing[0].Attribute("websiteUrl") == page.WebsiteUrl
                    && (string?)existing[0].Attribute("url") == page.PageUrl)
                    return;

                foreach (var item in existing)
                    item.Remove();

                preferences.Add(new XElement("AgentPage", new XAttribute("id", page.AgentId),
                    new XAttribute("websiteUrl", page.WebsiteUrl), new XAttribute("url", page.PageUrl)));

                await StoreAsync(mutation, loaded, cancellation).ConfigureAwait(false);
            }
            finally
            {
                mutation.Dispose();

                await mutation.Completion.ConfigureAwait(false);
            }
        }

        internal async Task<bool> ContainsAsync(string hash, CancellationToken cancellation)
        {
            Hash(hash);
            var loaded = await LoadAsync(cancellation).ConfigureAwait(false);

            return loaded.Document.Root!.Element("Listeners")!.Elements("Applied").Any(item => (string?)item.Attribute("sha256") == hash);
        }

        internal async Task RecordAsync(IProjectMutation mutation, string hash, CancellationToken cancellation)
        {
            Hash(hash);

            await RecordManyAsync(mutation, new[] { hash }, cancellation).ConfigureAwait(false);
        }

        internal async Task RecordManyAsync(IProjectMutation mutation, IEnumerable<string> hashes, CancellationToken cancellation)
        {
            var additions = hashes.ToArray();

            foreach (var hash in additions)
                Hash(hash);

            var loaded = await LoadAsync(cancellation).ConfigureAwait(false);
            var listeners = loaded.Document.Root!.Element("Listeners")!;
            var existing = new HashSet<string>(listeners.Elements("Applied").Select(item => (string)item.Attribute("sha256")!), StringComparer.Ordinal);
            var changed = false;

            foreach (var hash in additions)
            {
                if (existing.Add(hash))
                {
                    listeners.Add(new XElement("Applied", new XAttribute("sha256", hash)));
                    changed = true;
                }
            }

            if (changed || loaded.Original == null)
                await StoreAsync(mutation, loaded, cancellation).ConfigureAwait(false);
        }

        private async Task<StudioMetadataDto> InspectCoreAsync(CancellationToken cancellation)
        {
            var mutation = await _storage.AcquireMutationAsync(cancellation).ConfigureAwait(false);

            try
            {
                var loaded = await LoadAsync(cancellation).ConfigureAwait(false);

                if (loaded.Original == null)
                    await StoreAsync(mutation, loaded, cancellation).ConfigureAwait(false);

                return Snapshot(loaded.Document);
            }
            finally
            {
                mutation.Dispose();

                await mutation.Completion.ConfigureAwait(false);
            }
        }

        private async Task<string> BindingCoreAsync(string agentId, CancellationToken cancellation)
        {
            var mutation = await _storage.AcquireMutationAsync(cancellation).ConfigureAwait(false);

            try
            {
                var loaded = await LoadAsync(cancellation).ConfigureAwait(false);
                var listeners = loaded.Document.Root!.Element("Listeners")!;
                var pair = listeners.Elements("Agent").SingleOrDefault(item => (string?)item.Attribute("id") == agentId);

                if (pair != null)
                    return "diff-" + (string)pair.Attribute("uid")!;

                var uid = _identities.NewId();

                if (Guid.TryParseExact(uid, "N", out _) == false)
                    throw new InvalidOperationException(
                        "The identity source must return a compact GUID for an agent binding.");

                listeners.Add(new XElement("Agent", new XAttribute("id", agentId), new XAttribute("uid", uid)));

                await StoreAsync(mutation, loaded, cancellation).ConfigureAwait(false);

                return "diff-" + uid;
            }
            finally
            {
                mutation.Dispose();

                await mutation.Completion.ConfigureAwait(false);
            }
        }

        private async Task PreferenceCoreAsync(string name, string value, CancellationToken cancellation)
        {
            var mutation = await _storage.AcquireMutationAsync(cancellation).ConfigureAwait(false);

            try
            {
                var loaded = await LoadAsync(cancellation).ConfigureAwait(false);
                var preferences = loaded.Document.Root!.Element("Preferences");

                if (preferences == null)
                {
                    preferences = new XElement("Preferences");
                    loaded.Document.Root.AddFirst(preferences);
                }

                if ((string?)preferences.Attribute(name) == value)
                    return;

                preferences.SetAttributeValue(name, value);

                await StoreAsync(mutation, loaded, cancellation).ConfigureAwait(false);
            }
            finally
            {
                mutation.Dispose();

                await mutation.Completion.ConfigureAwait(false);
            }
        }

        private async Task RecordCoreAsync(string hash, CancellationToken cancellation)
        {
            var mutation = await _storage.AcquireMutationAsync(cancellation).ConfigureAwait(false);

            try
            {
                await RecordAsync(mutation, hash, cancellation).ConfigureAwait(false);
            }
            finally
            {
                mutation.Dispose();

                await mutation.Completion.ConfigureAwait(false);
            }
        }

        internal async Task<XElement?> ReadSnapsAsync(CancellationToken cancellation)
        {
            var loaded = await LoadAsync(cancellation).ConfigureAwait(false);
            return loaded.Document.Root!.Elements("Snaps").SingleOrDefault();
        }

        internal async Task WriteSnapsAsync(IProjectMutation mutation, XElement snaps, CancellationToken cancellation)
        {
            var loaded = await LoadAsync(cancellation).ConfigureAwait(false);
            var root = loaded.Document.Root!;
            root.Element("Snaps")?.Remove();
            root.Add(snaps);
            await StoreAsync(mutation, loaded, cancellation).ConfigureAwait(false);
        }

        private async Task<LoadedStateDto> LoadAsync(CancellationToken cancellation)
        {
            var current = await _storage.ReadAsync("studio/studio-state.xml", cancellation).ConfigureAwait(false);

            if (current != null)
            {
                var document = ReadXml(current);
                Validate(document);

                return new LoadedStateDto(document, current);
            }

            // A new game has no bindings or receipts until Studio creates its own state.
            var empty = new XDocument(new XElement("StudioState", new XAttribute("version", "1"),
                new XElement("Preferences"), new XElement("Listeners")));

            return new LoadedStateDto(empty, null);
        }

        private async Task StoreAsync(IProjectMutation mutation, LoadedStateDto loaded, CancellationToken cancellation)
        {
            Validate(loaded.Document);
            var text = loaded.Document.ToString();

            if (text.Length > 16777216)
                throw new InvalidDataException(
                    "Studio state exceeds its 16 MiB character limit.");

            var bytes = new UTF8Encoding(false, true).GetBytes(text);

            var expected = loaded.Original == null
                ? null
                : ContentIdentity.Hash(loaded.Original);

            await mutation.ReplaceAsync("studio/studio-state.xml", bytes, expected, cancellation).ConfigureAwait(false);

            var written = await _storage.ReadAsync("studio/studio-state.xml", cancellation).ConfigureAwait(false);

            if (written == null || written.SequenceEqual(bytes) == false || XNode.DeepEquals(ReadXml(written).Root, loaded.Document.Root) == false)
                throw new IOException(
                    "Studio state verification failed.");
        }

        private static XDocument ReadXml(byte[] bytes)
        {
            using var stream = new MemoryStream(bytes, false);

            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreWhitespace = true,
                MaxCharactersInDocument = 16777216
            });

            return XDocument.Load(reader);
        }

        private static void Validate(XDocument document)
        {
            var root = document.Root;

            if (root?.Name != "StudioState" || (string?)root.Attribute("version") != "1"
                || root.Elements("Listeners").Count() != 1 || root.Elements("Preferences").Count() > 1 || root.Elements("Creation").Count() > 1)
                throw new InvalidDataException(
                    "Invalid Studio state; the existing file has been preserved.");

            ValidateListeners(root.Element("Listeners"));
            ProjectCreationDto.Read(root.Element("Creation"));
        }

        private static void ValidateListeners(XElement? root)
        {
            if (root?.Name != "Listeners"
                || root.Elements("Agent").Any(item => ValidAgent((string?)item.Attribute("id")) == false
                    || Guid.TryParseExact((string?)item.Attribute("uid"), "N", out _) == false)
                || root.Elements("Agent").GroupBy(item => (string?)item.Attribute("id")).Any(group => group.Count() != 1)
                || root.Elements("Agent").GroupBy(item => (string?)item.Attribute("uid")).Any(group => group.Count() != 1)
                || root.Elements("Applied").Any(item => ValidHash((string?)item.Attribute("sha256")) == false))
                throw new InvalidDataException(
                    "Invalid listener metadata; the existing file has been preserved.");
        }

        private static StudioMetadataDto Snapshot(XDocument document)
        {
            var listeners = document.Root!.Element("Listeners")!;
            var last = (string?)document.Root.Element("Preferences")?.Attribute("lastAgent");

            return new StudioMetadataDto(ValidAgent(last)
                    ? last
                    : null,
                listeners.Elements("Agent").ToDictionary(item => (string)item.Attribute("id")!, item => "diff-" + (string)item.Attribute("uid")!, StringComparer.Ordinal),
                listeners.Elements("Applied").Select(item => (string)item.Attribute("sha256")!),
                bool.TryParse((string?)document.Root.Element("Preferences")?.Attribute("includeScreenshot"), out var includeScreenshot) == false || includeScreenshot,
                ReadAgentPages(document.Root.Element("Preferences")), ProjectCreationDto.Read(document.Root.Element("Creation")),
                bool.TryParse((string?)document.Root.Element("Preferences")?.Attribute("resourceMode"), out var resourceMode) == false || resourceMode);
        }

        private static IEnumerable<AgentPageDto> ReadAgentPages(XElement? preferences)
        {
            if (preferences == null)
                yield break;

            foreach (var group in preferences.Elements("AgentPage").GroupBy(item => (string?)item.Attribute("id")))
            {
                if (group.Count() != 1)
                    continue;

                var item = group.Single();
                var id = (string?)item.Attribute("id");
                var website = (string?)item.Attribute("websiteUrl");
                var url = (string?)item.Attribute("url");
                if (id == null || website == null || url == null)
                    continue;

                AgentPageDto page;

                try
                {
                    page = new AgentPageDto(id, website, url);
                }
                catch (ArgumentException)
                {
                    // A damaged optional bookmark must not prevent opening the game or its listener metadata.
                    continue;
                }

                yield return page;
            }
        }

        private static bool ValidAgent(string? id)
            => id != null && Regex.IsMatch(id, "\\A[A-Za-z0-9_-]{1,64}\\z", RegexOptions.CultureInvariant);

        private static bool ValidHash(string? hash)
            => hash != null && Regex.IsMatch(hash, "\\A[a-f0-9]{64}\\z", RegexOptions.CultureInvariant);

        private static void Agent(string id)
        {
            if (id == null)
                throw new ArgumentNullException(nameof(id));
            if (ValidAgent(id) == false)
                throw new ArgumentException(
                    "A stable catalog agent ID is required.", nameof(id));
        }

        private static void Hash(string hash)
        {
            if (hash == null)
                throw new ArgumentNullException(nameof(hash));
            if (ValidHash(hash) == false)
                throw new ArgumentException(
                    "A SHA-256 patch fingerprint is required.", nameof(hash));
        }

        private sealed class LoadedStateDto
        {
            internal XDocument Document { get; }
            internal byte[]? Original { get; }

            internal LoadedStateDto(XDocument document, byte[]? original)
            {
                Document = document
                    ?? throw new ArgumentNullException(nameof(document));

                Original = original;
            }
        }
    }
}
