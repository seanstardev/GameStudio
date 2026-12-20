using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace GameStudio.Engine
{
    /// <summary>Captures project snapshots and manages the lifetime of retained images.</summary>
    public sealed class ProjectSnapshotStore
    {
        public const string DirectoryPath = "studio/snap";
        public const int MaximumArchivedSnapshots = 10;
        private readonly IProjectStorage _storage;

        public ProjectSnapshotStore(IProjectStorage storage)
        {
            _storage = storage
                ?? throw new ArgumentNullException(nameof(storage));
        }

        public Task<GameSnapshotDto> CaptureAsync(byte[] png, bool recordIdentical = true, CancellationToken cancellation = default)
        {
            if (png == null)
                throw new ArgumentNullException(nameof(png));
            if (ProjectPreviewStore.IsPng(png) == false)
                throw new ArgumentException(
                    "A bounded PNG snapshot is required.", nameof(png));
            var owned = png.ToArray();

            return Task.Run(async () =>
            {
                var mutation = await _storage.AcquireMutationAsync(cancellation).ConfigureAwait(false);

                try
                {
                    var previous = await _storage.ReadAsync("snap.png", cancellation).ConfigureAwait(false);
                    var info = await _storage.InspectAsync("snap.png", cancellation).ConfigureAwait(false);

                    var previousHash = previous == null
                        ? null
                        : ContentIdentity.Hash(previous);

                    if (recordIdentical == false && previous != null && previous.SequenceEqual(owned) && info != null)
                        return Describe("snap.png", info);
                    if (previous != null && ProjectPreviewStore.IsPng(previous))
                    {
                        if (info == null)
                            throw new IOException(
                                "The current preview changed before archiving.");

                        await ArchiveAsync(mutation, previous, info.ModifiedAt, cancellation).ConfigureAwait(false);
                    }

                    await mutation.ReplaceAsync("snap.png", owned, previousHash, cancellation).ConfigureAwait(false);

                    var saved = await _storage.InspectAsync("snap.png", cancellation).ConfigureAwait(false)
                        ?? throw new IOException(
                            "The saved preview could not be inspected.");

                    return Describe("snap.png", saved);
                }
                finally
                {
                    mutation.Dispose();

                    await mutation.Completion.ConfigureAwait(false);
                }
            }, cancellation);
        }

        public Task<IReadOnlyList<GameSnapshotDto>> ListAsync(CancellationToken cancellation = default)
            => WithMutationAsync<IReadOnlyList<GameSnapshotDto>>(async mutation =>
            {
                var result = await IndexAsync(mutation, null, null, cancellation).ConfigureAwait(false);
                var latest = await _storage.InspectAsync("snap.png", cancellation).ConfigureAwait(false);
                if (latest != null)
                    result.Add(Describe("snap.png", latest));

                return result.AsReadOnly();
            }, cancellation);

        private async Task<T> WithMutationAsync<T>(Func<IProjectMutation, Task<T>> action, CancellationToken cancellation)
        {
            var mutation = await _storage.AcquireMutationAsync(cancellation).ConfigureAwait(false);

            try
            {
                return await action(mutation).ConfigureAwait(false);
            }
            finally
            {
                mutation.Dispose();
                await mutation.Completion.ConfigureAwait(false);
            }
        }

        public Task<string> RetainAsync(GameSnapshotDto snapshot, CancellationToken cancellation = default)
        {
            if (snapshot == null)
                throw new ArgumentNullException(nameof(snapshot));

            return WithMutationAsync(async mutation =>
            {
                var bytes = await ReadAsync(snapshot, cancellation).ConfigureAwait(false);
                return await EnsureImageAsync(mutation, bytes, cancellation).ConfigureAwait(false);
            }, cancellation);
        }

        public async Task<byte[]?> ReadRetainedAsync(string hash, CancellationToken cancellation = default)
        {
            var bytes = await _storage.ReadAsync(ImagePath(hash), cancellation).ConfigureAwait(false);
            return bytes != null && ProjectPreviewStore.IsPng(bytes) && ContentIdentity.Hash(bytes) == hash
                ? bytes
                : null;
        }

        private static string ImagePath(string hash)
        {
            if (hash == null || hash.Length != 64 || hash.Any(c => "0123456789abcdef".IndexOf(c) < 0))
                throw new InvalidDataException("Invalid snap identity.");

            return DirectoryPath + "/" + hash + ".png";
        }

        private async Task<string> EnsureImageAsync(IProjectMutation mutation, byte[] bytes, CancellationToken cancellation)
        {
            var hash = ContentIdentity.Hash(bytes);
            var path = ImagePath(hash);
            if (await _storage.InspectAsync(path, cancellation).ConfigureAwait(false) == null)
                await mutation.ReplaceAsync(path, bytes, null, cancellation).ConfigureAwait(false);
            if (await ReadRetainedAsync(hash, cancellation).ConfigureAwait(false) == null)
                throw new IOException("Could not verify the archived snap.");

            return hash;
        }

        // The owner serializes retention changes with draft edits and successful prompt library writes.
        public Task CollectAsync(IEnumerable<string> references, CancellationToken cancellation = default)
        {
            if (references == null)
                throw new ArgumentNullException(nameof(references));

            var keep = new HashSet<string>(references.Select(ImagePath), StringComparer.Ordinal);
            return WithMutationAsync(async mutation =>
            {
                var picker = await IndexAsync(mutation, null, null, cancellation).ConfigureAwait(false);
                keep.UnionWith(picker.Select(item => item.Path));
                var names = await _storage.ListAsync(DirectoryPath, cancellation).ConfigureAwait(false);
                foreach (var name in names.Where(IsImageName))
                {
                    var hash = name.Substring(0, 64);
                    var path = ImagePath(hash);
                    if (keep.Contains(path) == false && await ReadRetainedAsync(hash, cancellation).ConfigureAwait(false) != null)
                        await mutation.DeleteAsync(path, hash, cancellation).ConfigureAwait(false);
                }

                return true;
            }, cancellation);
        }

        public async Task<byte[]> ReadAsync(GameSnapshotDto snapshot, CancellationToken cancellation = default)
        {
            if (snapshot == null)
                throw new ArgumentNullException(nameof(snapshot));
            Validate(snapshot.Path);
            var info = await _storage.InspectAsync(snapshot.Path, cancellation).ConfigureAwait(false);
            if (info == null || info.Length != snapshot.Bytes || snapshot.IsLatest && info.ModifiedAt != snapshot.TakenAtUtc)
                throw new IOException(
                    "This snapshot changed or was deleted. Open the Snap list again.");
            var bytes = await _storage.ReadAsync(snapshot.Path, cancellation).ConfigureAwait(false);
            var after = await _storage.InspectAsync(snapshot.Path, cancellation).ConfigureAwait(false);
            if (after == null || after.Length != snapshot.Bytes || after.ModifiedAt != info.ModifiedAt)
                throw new IOException(
                    "The snapshot changed while it was being read.");
            if (bytes == null || ProjectPreviewStore.IsPng(bytes) == false)
                throw new InvalidDataException(
                    "The snapshot is not a supported PNG image.");

            if (snapshot.IsLatest == false && ImagePath(ContentIdentity.Hash(bytes)) != snapshot.Path)
                throw new IOException("The archived snap changed.");

            return bytes;
        }

        public Task DeleteAsync(GameSnapshotDto snapshot, string expectedSha256, CancellationToken cancellation = default)
        {
            if (snapshot == null)
                throw new ArgumentNullException(nameof(snapshot));
            if (expectedSha256 == null)
                throw new ArgumentNullException(nameof(expectedSha256));
            Validate(snapshot.Path);
            if (snapshot.IsLatest)
                throw new InvalidOperationException(
                    "The latest snapshot is used as the game preview and cannot be deleted.");

            return Task.Run(async () =>
            {
                var mutation = await _storage.AcquireMutationAsync(cancellation).ConfigureAwait(false);

                try
                {
                    var bytes = await ReadAsync(snapshot, cancellation).ConfigureAwait(false);
                    if (ContentIdentity.Hash(bytes) != expectedSha256)
                        throw new IOException(
                            "The snapshot changed after it was opened.");

                    await IndexAsync(mutation, null, snapshot, cancellation).ConfigureAwait(false);
                }
                finally
                {
                    mutation.Dispose();
                    await mutation.Completion.ConfigureAwait(false);
                }
            }, cancellation);
        }

        private async Task ArchiveAsync(IProjectMutation mutation, byte[] bytes, DateTimeOffset modifiedAtUtc, CancellationToken cancellation)
        {
            var hash = await EnsureImageAsync(mutation, bytes, cancellation).ConfigureAwait(false);
            var item = new GameSnapshotDto(ImagePath(hash), modifiedAtUtc, bytes.Length);
            await IndexAsync(mutation, item, null, cancellation).ConfigureAwait(false);
        }

        private async Task<List<GameSnapshotDto>> IndexAsync(IProjectMutation mutation, GameSnapshotDto? add,
            GameSnapshotDto? remove, CancellationToken cancellation)
        {
            var metadata = new StudioMetadataStore(_storage);
            var original = await metadata.ReadSnapsAsync(cancellation).ConfigureAwait(false);
            var items = new List<GameSnapshotDto>();
            if (original != null)
            {
                foreach (var node in original.Elements("Snap"))
                {
                    var path = ImagePath((string)node.Attribute("id")!);
                    var taken = (DateTimeOffset)node.Attribute("taken")!;
                    var info = await _storage.InspectAsync(path, cancellation).ConfigureAwait(false);
                    if (info != null)
                        items.Add(new GameSnapshotDto(path, taken, info.Length));
                }
            }

            // Numeric files are retired only after the index and their replacements have been verified.
            var names = await _storage.ListAsync(DirectoryPath, cancellation).ConfigureAwait(false);
            var legacy = new Dictionary<string, string>();
            foreach (var name in names.Where(name => Number(name) > 0).OrderBy(Number))
            {
                var path = DirectoryPath + "/" + name;
                var info = await _storage.InspectAsync(path, cancellation).ConfigureAwait(false);
                var bytes = await _storage.ReadAsync(path, cancellation).ConfigureAwait(false);
                if (info == null || bytes == null || ProjectPreviewStore.IsPng(bytes) == false)
                    continue;

                var hash = await EnsureImageAsync(mutation, bytes, cancellation).ConfigureAwait(false);
                legacy.Add(path, hash);
                if (items.All(item => item.Path != ImagePath(hash) || item.TakenAtUtc != info.ModifiedAt))
                    items.Add(new GameSnapshotDto(ImagePath(hash), info.ModifiedAt, bytes.Length));
            }

            if (remove != null && items.RemoveAll(item => item.Path == remove.Path && item.TakenAtUtc == remove.TakenAtUtc) == 0)
                throw new IOException("This snap is no longer in the picker.");
            if (add != null)
                items.Add(add);

            items = items.OrderBy(item => item.TakenAtUtc).ToList();
            items = items.Skip(Math.Max(0, items.Count - MaximumArchivedSnapshots)).ToList();

            var next = new XElement("Snaps", items.Select(item => new XElement("Snap",
                new XAttribute("id", System.IO.Path.GetFileNameWithoutExtension(item.Path)),
                new XAttribute("taken", item.TakenAtUtc))));

            if ((original != null || items.Count > 0) && XNode.DeepEquals(original, next) == false)
                await metadata.WriteSnapsAsync(mutation, next, cancellation).ConfigureAwait(false);
            foreach (var pair in legacy)
                await mutation.DeleteAsync(pair.Key, pair.Value, cancellation).ConfigureAwait(false);

            return items;
        }

        private static bool IsImageName(string name)
            => name.Length == 68 && name.EndsWith(".png", StringComparison.Ordinal)
                && name.Take(64).All(c => "0123456789abcdef".IndexOf(c) >= 0);

        private static GameSnapshotDto Describe(string path, ProjectResourceInfoDto info)
            => new GameSnapshotDto(path, info.ModifiedAt, info.Length);

        private static int Number(string name)
            => name.EndsWith(".png", StringComparison.Ordinal) && int.TryParse(name.Substring(0, name.Length - 4), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                && number > 0 && number.ToString(CultureInfo.InvariantCulture) + ".png" == name
                ? number
                : 0;

        private static void Validate(string path)
        {
            if (path != "snap.png" && (path.StartsWith(DirectoryPath + "/", StringComparison.Ordinal) == false
                || IsImageName(path.Substring(DirectoryPath.Length + 1)) == false))
                throw new UnauthorizedAccessException(
                    "Choose a PNG from this game's snapshot list.");
            ProjectResourcePolicy.ValidateFile(path);
        }
    }
}
