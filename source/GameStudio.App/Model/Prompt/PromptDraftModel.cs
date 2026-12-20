using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Tracks draft attachments and retains their resources while the prompt is being edited.</summary>
    internal sealed class PromptDraftModel
    {
        private readonly Dictionary<(string Scope, string Id), ResourceBundleDto> _resources = new();
        private readonly SemaphoreSlim _retention = new(1);
        private readonly PromptLibraryModel _library;
        private int _generation;
        private PromptAttachmentDto[] _items = Array.Empty<PromptAttachmentDto>();
        private PromptAttachmentDto[] _cleared = Array.Empty<PromptAttachmentDto>();
        public Func<ProjectSnapshotStore?>? Snapshots { get; set; }
        public Func<Task<ResourceLibraryListingDto>>? Listing { get; set; }
        public IReadOnlyList<PromptAttachmentDto> Items
            => _items;
        public bool Change
            => _items.Contains(PromptAttachmentDto.Change);
        public event Action? ChangedEvt;
        public event Action? ArtworkChangedEvt;
        public event Action<PromptAttachmentDto[], bool>? AttentionEvt;
        public event Action<Exception>? ErrorEvt;
        public Task Cleanup { get; private set; } = Task.CompletedTask;

        public PromptDraftModel(PromptLibraryModel library)
        {
            _library = library
                ?? throw new ArgumentNullException(nameof(library));
        }

        public ResourceBundleDto? Find(PromptAttachmentDto item)
            => _resources.GetValueOrDefault((item.Scope, item.Id));

        public async Task RefreshAsync()
        {
            if (Listing == null)
                return;

            var generation = ++_generation;
            var listing = await Listing();
            if (generation != _generation)
                return;

            _resources.Clear();
            foreach (var bundle in listing.GameBundles)
                _resources[("Game", bundle.Id)] = bundle;
            foreach (var bundle in listing.GlobalBundles)
                _resources[("Global", bundle.Id)] = bundle;

            ArtworkChangedEvt?.Invoke();
        }

        public void AddResource(ResourceBundleDto bundle, bool global)
        {
            ArgumentNullException.ThrowIfNull(bundle);

            var scope = global
                ? "Global"
                : "Game";

            _resources[(scope, bundle.Id)] = bundle;
            Add(new PromptAttachmentDto("Resource", bundle.Id, bundle.Name, scope));
        }

        public async Task AddSnapAsync(GameSnapshotDto snapshot)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            await _retention.WaitAsync();

            try
            {
                var store = Snapshots?.Invoke()
                    ?? throw new InvalidOperationException("Open a game first.");

                var hash = await Task.Run(() => store.RetainAsync(snapshot));
                Add(new PromptAttachmentDto("Snap", hash, snapshot.TakenAtUtc.ToLocalTime().ToString("g")));
            }
            finally
            {
                _retention.Release();
            }
        }

        public void Add(PromptAttachmentDto item)
        {
            ArgumentNullException.ThrowIfNull(item);

            var existing = _items.FirstOrDefault(other => (other.Kind, other.Scope, other.Id) == (item.Kind, item.Scope, item.Id)
                || item.Kind == "Game" && other.Kind == "Change");

            if (existing != null)
                AttentionEvt?.Invoke(new[] { existing }, false);
            else
                Replace(_items.Append(item));
        }

        public void Clear()
        {
            _cleared = _items;
            _items = Array.Empty<PromptAttachmentDto>();
            ChangedEvt?.Invoke();
        }

        public void UndoClear()
        {
            var restored = _cleared;
            _cleared = Array.Empty<PromptAttachmentDto>();
            Replace(restored);
        }

        public void ForgetClear()
        {
            var collect = _cleared.Any(item => item.Kind == "Snap");
            _cleared = Array.Empty<PromptAttachmentDto>();
            if (collect)
                Collect();
        }

        public void Replace(IEnumerable<PromptAttachmentDto> items)
        {
            ArgumentNullException.ThrowIfNull(items);
            var old = _items;
            _items = items.ToArray();
            ChangedEvt?.Invoke();
            if (old.Except(_items).Any(item => item.Kind == "Snap"))
                Collect();
        }

        // Closing can run during visual detachment. Release pins without rebuilding the strip.
        public void Release()
        {
            _generation++;
            var retained = _items.Concat(_cleared).Any(item => item.Kind == "Snap");
            _items = Array.Empty<PromptAttachmentDto>();
            _cleared = Array.Empty<PromptAttachmentDto>();
            if (retained)
                Collect();
        }

        public void Collect()
            => Cleanup = CollectAsync();

        private async Task CollectAsync()
        {
            await _retention.WaitAsync();

            try
            {
                var store = Snapshots?.Invoke();
                if (store == null)
                    return;

                var live = _items.Concat(_cleared).Concat(_library.RecentEntries.Concat(_library.SavedEntries).SelectMany(entry => entry.Attachments))
                    .Where(item => item.Kind == "Snap").Select(item => item.Id).ToArray();

                await Task.Run(() => store.CollectAsync(live.Concat(_library.StoredSnapIds())));
            }
            catch (Exception error)
            {
                ErrorEvt?.Invoke(error);
            }
            finally
            {
                _retention.Release();
            }
        }

        public async Task<string[]?> PrepareAsync(IReadOnlyList<PromptAttachmentDto> draft, ProjectTransfer transfer,
            Func<IReadOnlyList<string>>? export, string? startingPointId = null)
        {
            ArgumentNullException.ThrowIfNull(draft);
            ArgumentNullException.ThrowIfNull(transfer);
            if (draft.Any(item => item.Kind == "Resource"))
                await RefreshAsync();

            var files = new List<string>();
            var missing = new List<PromptAttachmentDto>();
            foreach (var item in draft)
            {
                if (item.Kind == "Game" && export != null)
                    files.AddRange(await Task.Run(export));
                if (item.Kind == "Resource")
                {
                    var bundle = Find(item);
                    if (bundle == null || bundle.Files.Count == 0)
                        missing.Add(item);
                    // Recalled drafts may already contain the resource packaged by Create game.
                    else if (item.Scope != "Game" || item.Id != startingPointId)
                        files.AddRange(bundle.Files.Select(file => file.Path));
                }
                if (item.Kind == "Snap")
                {
                    var store = Snapshots?.Invoke()
                        ?? throw new InvalidOperationException("Open a game first.");

                    var bytes = await Task.Run(() => store.ReadRetainedAsync(item.Id));
                    if (bytes == null)
                        missing.Add(item);
                    else
                        files.Add(await Task.Run(() => transfer.PrepareAttachment("screenshot.png", bytes)));
                }
            }

            if (ReferenceEquals(draft, _items) == false)
                return null;
            if (missing.Count > 0)
            {
                AttentionEvt?.Invoke(missing.ToArray(), true);
                return null;
            }

            return files.ToArray();
        }

        public static void ValidateFiles(IReadOnlyList<string> files)
        {
            ArgumentNullException.ThrowIfNull(files);
            if (files.Count > ProjectTransfer.MaximumRequestFiles)
                throw new InvalidOperationException("Too many attachments. Remove some files and try again.");
            if (files.Select(Path.GetFileName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != files.Count)
                throw new InvalidOperationException("Two attachments have the same filename. Remove one before posting.");

            long total = 0;
            foreach (var file in files)
            {
                var info = new FileInfo(file);
                if (info.Exists == false || (info.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("An attachment is unavailable.");
                total += info.Length;
                if (info.Length > ResourceLibraryStore.MaximumFileBytes || total > ResourceLibraryStore.MaximumBundleBytes)
                    throw new IOException("The attachments exceed Studio's upload size limit.");
            }
        }
    }
}
