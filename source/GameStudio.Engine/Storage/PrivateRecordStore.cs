using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    /// <summary>Coordinates revision checks and storage operations for game records.</summary>
    public sealed class PrivateRecordStore
    {
        public IUserSavePlanner? UserPlanner { get; set; }

        private readonly IProjectStorage _storage;
        private readonly IEngineClock _clock;
        private readonly IEngineIdentitySource _identities;

        // Access only under the project mutation lease. File timestamps cannot prove identity.
        private string? _authoredImageHash;
        private long _authoredBytes;

        public PrivateRecordStore(IProjectStorage storage)
            : this(storage, new EngineClock(), new EngineIdentitySource())
        {
        }

        public PrivateRecordStore(IProjectStorage storage, IEngineClock clock, IEngineIdentitySource identities)
        {
            _storage = storage
                ?? throw new ArgumentNullException(nameof(storage));

            _clock = clock
                ?? throw new ArgumentNullException(nameof(clock));

            _identities = identities
                ?? throw new ArgumentNullException(nameof(identities));
        }

        public Task<GameRecordDto?> ReadAsync(string kind, string key, CancellationToken cancellation = default)
        {
            PrivatePath(kind, key);

            return Task.Run(() => ReadCoreAsync(kind, key, cancellation), cancellation);
        }

        public Task<StorageInitialDto> ReadInitialAsync(string userKey = "slot-1", CancellationToken cancellation = default)
        {
            PrivatePath("user", userKey);

            return Task.Run(() => InitialCoreAsync(userKey, cancellation), cancellation);
        }

        public Task<IReadOnlyList<GameRecordDto>> ListAsync(string kind, CancellationToken cancellation = default)
        {
            PrivatePath(kind, "record");

            return Task.Run(() => ListCoreAsync(kind, cancellation), cancellation);
        }

        public Task<RecordWriteResultDto> WriteAsync(
            string kind, string key, string? payloadJson, string? expectedRevision,
            bool delete = false, CancellationToken cancellation = default)
        {
            PrivatePath(kind, key);
            RecordValidation.Revision(expectedRevision);

            if (delete == false && payloadJson == null)
                throw new ArgumentNullException(nameof(payloadJson));

            return Task.Run(() => WriteCoreAsync(kind, key, payloadJson, expectedRevision, delete, cancellation), cancellation);
        }

        public Task ResetUserSavesAsync(IReadOnlyList<GameRecordDto> reviewed)
        {
            if (reviewed == null)
                throw new ArgumentNullException(nameof(reviewed));

            var expected = reviewed.ToDictionary(item => PrivatePath("user", item.Key), item => item.SourceHash!, StringComparer.Ordinal);

            return Task.Run(() => ResetUserSavesCoreAsync(expected));
        }

        private async Task ResetUserSavesCoreAsync(Dictionary<string, string> expected)
        {
            var mutation = await _storage.AcquireMutationAsync().ConfigureAwait(false);

            try
            {
                var originals = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                var names = await _storage.ListAsync("user").ConfigureAwait(false);

                foreach (var name in names)
                {
                    var backup = name.EndsWith(".json.bak", StringComparison.Ordinal);
                    if (backup == false && name.EndsWith(".json", StringComparison.Ordinal) == false)
                        continue;

                    var key = name.Substring(0, name.Length - (backup
                        ? 9
                        : 5));

                    var path = PrivatePath("user", key) + (backup
                        ? ".bak"
                        : "");

                    var bytes = await _storage.ReadAsync(path).ConfigureAwait(false)
                        ?? throw new IOException("Saves changed. Review them again.");

                    if (backup == false)
                    {
                        if (expected.TryGetValue(path, out var hash) == false || ContentIdentity.Hash(bytes) != hash)
                            throw new IOException("Saves changed. Review them again.");

                        expected.Remove(path);
                    }
                    originals.Add(path, bytes);
                }
                if (expected.Count != 0)
                    throw new IOException("Saves changed. Review them again.");

                var attempted = new Stack<string>();

                try
                {
                    foreach (var pair in originals)
                    {
                        attempted.Push(pair.Key);
                        await mutation.DeleteAsync(pair.Key, ContentIdentity.Hash(pair.Value)).ConfigureAwait(false);
                    }
                }
                catch (Exception failure)
                {
                    var errors = new List<Exception> { failure };
                    foreach (var path in attempted)
                    {
                        try
                        {
                            if (await _storage.ReadAsync(path).ConfigureAwait(false) == null)
                                await mutation.ReplaceAsync(path, originals[path], null).ConfigureAwait(false);
                        }
                        catch (Exception error) { errors.Add(error); }
                    }
                    if (errors.Count > 1)
                        throw new AggregateException("Reset failed and some saves could not be restored.", errors);
                    throw;
                }
            }
            finally
            {
                mutation.Dispose();
                await mutation.Completion.ConfigureAwait(false);
            }
        }

        private async Task<GameRecordDto?> ReadCoreAsync(string kind, string key, CancellationToken cancellation)
        {
            var path = PrivatePath(kind, key);
            var bytes = await _storage.ReadAsync(path, cancellation).ConfigureAwait(false);

            return bytes == null
                ? null
                : Parse(kind, key, bytes);
        }

        private async Task<IReadOnlyList<GameRecordDto>> ListCoreAsync(string kind, CancellationToken cancellation)
        {
            var names = await _storage.ListAsync(kind, cancellation).ConfigureAwait(false);

            var keys = names.Where(name => name.EndsWith(".json", StringComparison.Ordinal))
                .Select(name => name.Substring(0, name.Length - 5)).OrderBy(key => key, StringComparer.Ordinal).ToArray();

            if (keys.Length > 256)
                throw new InvalidDataException(
                    "Too many records in this namespace.");

            var entries = new List<(string Key, string? Uid, string Text)>();
            long total = 0;

            foreach (var key in keys)
            {
                var bytes = await _storage.ReadAsync(PrivatePath(kind, key), cancellation).ConfigureAwait(false)
                    ?? throw new IOException(
                        "Storage changed while listing records.");

                total += bytes.Length;
                if (total > ContainerCodec.MaximumBytes)
                    throw new InvalidDataException(
                        "Namespace storage exceeds the project limit.");

                entries.Add((key, null, Decode(bytes)));
            }

            var records = RecordReader.ReadMany(kind, entries, cancellation);
            if (records.Sum(record => (long)record.StorageBytes) > ContainerCodec.MaximumBytes)
                throw new InvalidDataException(
                    "Namespace storage exceeds the project limit.");

            return records;
        }

        private async Task<StorageInitialDto> InitialCoreAsync(string userKey, CancellationToken cancellation)
        {
            var mutation = await _storage.AcquireMutationAsync(cancellation).ConfigureAwait(false);

            try
            {
                var html = await _storage.ReadAsync("game.html", cancellation).ConfigureAwait(false)
                    ?? throw new FileNotFoundException(
                        "The standalone game.html is missing.");

                var source = new UTF8Encoding(false, true).GetString(html);
                var container = ContainerCodec.Read(source);
                var data = AuthoredDocumentStore.List(container);

                RememberAuthoredBytes(ContentIdentity.Hash(html), data);

                var user = await ReadCoreAsync("user", userKey, cancellation).ConfigureAwait(false);

                var selected = user == null
                    ? data
                    : data.Concat(new[] { user });

                var records = new List<GameRecordDto>();
                var deferred = new List<RecordReferenceDto>();
                var size = 0;

                foreach (var record in selected)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var bytes = Encoding.UTF8.GetByteCount(record.EnvelopeJson);

                    if (size + bytes > 8 * 1024 * 1024)
                    {
                        deferred.Add(new RecordReferenceDto(record.Kind, record.Key));
                    }
                    else
                    {
                        records.Add(record);
                        size += bytes;
                    }
                }

                return new StorageInitialDto(records, deferred);
            }
            finally
            {
                mutation.Dispose();

                await mutation.Completion.ConfigureAwait(false);
            }
        }

        private async Task<RecordWriteResultDto> WriteCoreAsync(
            string kind, string key, string? payloadJson, string? expectedRevision, bool delete, CancellationToken cancellation)
        {
            var path = PrivatePath(kind, key);

            if (payloadJson != null && !delete && Encoding.UTF8.GetByteCount(payloadJson) > RecordValidation.MaximumRecordBytes)
                throw new InvalidDataException(
                    "User save input exceeds 2 MiB.");

            var mutation = await _storage.AcquireMutationAsync(cancellation).ConfigureAwait(false);
            var admitted = false;
            var verified = false;
            Exception? operationError = null;

            try
            {
                cancellation.ThrowIfCancellationRequested();
                var original = await _storage.ReadAsync(path, cancellation).ConfigureAwait(false);

                var before = original == null
                    ? null
                    : Parse(kind, key, original);

                var planner = UserPlanner
                    ?? throw new IOException(
                        "User saving is unavailable. Progress was not changed.");

                var quota = delete || before?.Revision != expectedRevision
                    ? (Count: 0, OtherBytes: 0L)
                    : await QuotaInputsAsync(kind, key, cancellation).ConfigureAwait(false);

                var input = delete
                    ? null
                    : payloadJson;

                var id = delete
                    ? null
                    : _identities.NewId();

                var request = new UserSaveRequestDto(key, expectedRevision, before?.EnvelopeJson,
                    input, id, _clock.UtcNow, quota.Count, quota.OtherBytes);

                var response = await planner.PlanUserAsync(request, cancellation).ConfigureAwait(false);
                cancellation.ThrowIfCancellationRequested();

                var (record, content) = UserSavePlan.Verify(request, response, path, before?.Revision);
                if (delete && original == null)
                    return new RecordWriteResultDto(null, true);

                // Cancellation is honoured before admission; a backup and its write then drain as one operation.
                cancellation.ThrowIfCancellationRequested();

                if (original != null)
                {
                    var backup = await _storage.ReadAsync(path + ".bak", CancellationToken.None).ConfigureAwait(false);

                    var expectedBackup = backup == null
                        ? null
                        : ContentIdentity.Hash(backup);

                    await mutation.ReplaceAsync(path + ".bak", original, expectedBackup).ConfigureAwait(false);

                    await PruneBackupsAsync(mutation, kind).ConfigureAwait(false);
                }

                var expected = original == null
                    ? null
                    : ContentIdentity.Hash(original);

                admitted = true;

                if (delete)
                {
                    await mutation.DeleteAsync(path, expected!).ConfigureAwait(false);
                }
                else
                {
                    await mutation.ReplaceAsync(path, content!, expected).ConfigureAwait(false);
                }

                var written = await _storage.ReadAsync(path).ConfigureAwait(false);

                if ((delete && written != null) || (delete == false && (written == null || written.SequenceEqual(content!) == false)))
                    throw new IOException(
                        "Private record commit could not be verified. Read the record before retrying.");

                verified = true;

                return new RecordWriteResultDto(record, delete);
            }
            catch (Exception error)
            {
                operationError = error;

                if (admitted)
                    throw new RecordMutationException(MutationOutcomeEnum.RecoveryRequired, kind, key, error);

                throw;
            }
            finally
            {
                try
                {
                    mutation.Dispose();

                    await mutation.Completion.ConfigureAwait(false);
                }
                catch (Exception releaseError)
                {
                    var outcome = verified
                        ? MutationOutcomeEnum.CommittedWithWarning
                        : admitted
                            ? MutationOutcomeEnum.RecoveryRequired
                            : MutationOutcomeEnum.NotApplied;

                    Exception failure = operationError == null
                        ? releaseError
                        : new AggregateException(operationError, releaseError);

                    throw new RecordMutationException(outcome, kind, key, failure);
                }
            }
        }

        private async Task<(int Count, long OtherBytes)> QuotaInputsAsync(string kind, string key, CancellationToken cancellation)
        {
            var records = await ListCoreAsync(kind, cancellation).ConfigureAwait(false);
            var other = records.Where(item => item.Key != key).Sum(item => (long)item.StorageBytes);

            return (records.Count, other + await AuthoredBytesAsync(cancellation).ConfigureAwait(false));
        }

        private async Task<long> AuthoredBytesAsync(CancellationToken cancellation)
        {
            if (_authoredImageHash != null && _storage is IProjectStreamStorage streaming)
            {
                using var stream = await streaming.OpenReadAsync("game.html", cancellation).ConfigureAwait(false)
                    ?? throw new FileNotFoundException(
                        "The standalone game.html is missing.");

                if (AtomicFileIO.Hash(stream, ContainerCodec.MaximumBytes, cancellation) == _authoredImageHash)
                    return _authoredBytes;
            }

            var game = await _storage.ReadAsync("game.html", cancellation).ConfigureAwait(false)
                ?? throw new FileNotFoundException(
                    "The standalone game.html is missing.");

            // Bind a refreshed total to the exact bytes parsed, even if the file changed again.
            var hash = ContentIdentity.Hash(game);

            if (hash != _authoredImageHash)
            {
                var container = ContainerCodec.Read(new UTF8Encoding(false, true).GetString(game));

                RememberAuthoredBytes(hash, AuthoredDocumentStore.List(container));
            }

            return _authoredBytes;
        }

        private void RememberAuthoredBytes(string hash, IReadOnlyList<GameRecordDto> records)
        {
            _authoredBytes = records.Sum(record => (long)record.StorageBytes);
            _authoredImageHash = hash;
        }

        private async Task PruneBackupsAsync(IProjectMutation mutation, string kind)
        {
            var directory = kind;
            var names = await _storage.ListAsync(directory).ConfigureAwait(false);
            var backups = new List<BackupDto>();

            foreach (var name in names.Where(name => name.EndsWith(".json.bak", StringComparison.Ordinal)))
            {
                var path = directory + "/" + name;
                var info = await _storage.InspectAsync(path).ConfigureAwait(false);

                if (info != null)
                    backups.Add(new BackupDto(path, info));
            }

            var count = 0;
            long total = 0;

            foreach (var backup in backups.OrderByDescending(item => item.Info.ModifiedAt).ThenBy(item => item.Path, StringComparer.Ordinal))
            {
                count++;
                total += backup.Info.Length;

                if (count <= 16 && total <= 8 * 1024 * 1024)
                    continue;

                var bytes = await _storage.ReadAsync(backup.Path).ConfigureAwait(false);

                if (bytes != null)
                    await mutation.DeleteAsync(backup.Path, ContentIdentity.Hash(bytes)).ConfigureAwait(false);
            }
        }

        private static string PrivatePath(string kind, string key)
        {
            var path = RecordValidation.Path(kind, key);

            if (kind == "data")
                throw new ArgumentException(
                    "Authored documents use the project session's journalled authoring operation.", nameof(kind));

            return path;
        }

        internal static GameRecordDto Parse(string kind, string key, byte[] bytes, string? submitted = null)
            => RecordReader.Read(kind, key, null, Decode(bytes), submitted);

        private static string Decode(byte[] bytes)
        {
            if (bytes.Length > RecordValidation.MaximumRecordBytes)
                throw new InvalidDataException(
                    "Stored record exceeds the size limit.");

            try
            {
                return new UTF8Encoding(false, true).GetString(bytes);
            }
            catch (DecoderFallbackException error)
            {
                throw new InvalidDataException(
                    "Stored record is not UTF-8.", error);
            }
        }

        private sealed class BackupDto
        {
            internal string Path { get; }
            internal ProjectResourceInfoDto Info { get; }

            internal BackupDto(string path, ProjectResourceInfoDto info)
            {
                Path = path
                    ?? throw new ArgumentNullException(nameof(path));

                Info = info
                    ?? throw new ArgumentNullException(nameof(info));
            }
        }
    }
}
