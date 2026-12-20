using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Core.Response;

namespace GameStudio.Engine
{
    /// <summary>Stages and publishes resource captures in the selected library.</summary>
    public sealed class ResourceLibraryStore
    {
        public const long MaximumFileBytes = 128L * 1024 * 1024;
        public const long MaximumBundleBytes = 256L * 1024 * 1024;
        private const string MetadataName = ".resource.json";
        private readonly string _root;
        private readonly string _staging;
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private readonly HashSet<string> _ownedStages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public ResourceLibraryStore(string studioRoot)
        {
            if (string.IsNullOrWhiteSpace(studioRoot))
                throw new ArgumentException(
                    "The Studio root is required.", nameof(studioRoot));
            _root = System.IO.Path.GetFullPath(studioRoot);
            _staging = System.IO.Path.Combine(_root, "temp", "resource-staging");
            Guard(_root);
        }

        public async Task<string> CreateStagingAsync(string id, CancellationToken cancellation)
        {
            if (id == null || System.Text.RegularExpressions.Regex.IsMatch(id, @"\Aresource-[a-f0-9]{32}\z") == false)
                throw new ArgumentException(
                    "A complete resource ID is required.", nameof(id));

            await _gate.WaitAsync(cancellation).ConfigureAwait(false);

            try
            {
                return await Task.Run(() =>
                {
                    cancellation.ThrowIfCancellationRequested();
                    Guard(_staging);
                    System.IO.Directory.CreateDirectory(_staging);
                    var pending = System.IO.Directory.EnumerateDirectories(_staging).Take(1024).ToArray();
                    foreach (var old in pending)
                    {
                        var name = System.IO.Path.GetFileName(old);
                        if (_ownedStages.Contains(name) || System.Text.RegularExpressions.Regex.IsMatch(name, @"\Aresource-[a-f0-9]{32}\z") == false)
                            continue;

                        try
                        {
                            if (System.IO.Directory.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-1))
                                DeleteOwned(old);
                        }
                        catch (IOException) { /* A locked orphan can be retried on the next collection. */ }
                    }
                    pending = System.IO.Directory.EnumerateDirectories(_staging).Take(5).ToArray();
                    if (pending.Length >= 4)
                        throw new IOException(
                            "There are too many unsaved resource requests. Save or discard some resources first.");
                    var directory = System.IO.Path.Combine(_staging, id);
                    Guard(directory);
                    if (System.IO.Directory.Exists(directory))
                        throw new IOException(
                            "This resource staging area already exists.");
                    System.IO.Directory.CreateDirectory(directory);
                    _ownedStages.Add(id);

                    return directory;
                }, cancellation).ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }
        }

        public Task<ResourceBundleDto> CompleteAsync(string id, ResourceReplyDto reply, string agent, CancellationToken cancellation)
        {
            if (reply == null)
                throw new ArgumentNullException(nameof(reply));
            if (agent == null)
                throw new ArgumentNullException(nameof(agent));

            return Task.Run(() =>
            {
                cancellation.ThrowIfCancellationRequested();
                var directory = Staged(id);
                var files = reply.Files.Select(file => FileEntry(directory, file.Filename)).ToArray();
                if (files.Sum(file => file.Bytes) > MaximumBundleBytes)
                    throw new IOException(
                        "The resource bundle exceeds 256 MiB.");

                var bundle = new ResourceBundleDto(id, SuggestName(reply.Name), reply.Description, agent,
                    DateTimeOffset.UtcNow, directory, "Unsaved", files);

                WriteMetadata(bundle);

                return bundle;
            }, cancellation);
        }

        public Task<ResourceBundleDto> CompleteCaptureAsync(string id, string name, string agent, string filename, CancellationToken cancellation)
        {
            if (name == null)
                throw new ArgumentNullException(nameof(name));
            if (agent == null)
                throw new ArgumentNullException(nameof(agent));
            ResourceResponse.ValidateFilename(filename);

            return Task.Run(() =>
            {
                cancellation.ThrowIfCancellationRequested();
                var directory = Staged(id);
                var entry = FileEntry(directory, filename);
                if (entry.Bytes > MaximumFileBytes)
                    throw new IOException(
                        "The resource exceeds 128 MiB.");

                var bundle = new ResourceBundleDto(id, SuggestName(name), "", agent,
                    DateTimeOffset.UtcNow, directory, "Unsaved", new[] { entry });

                WriteMetadata(bundle);

                return bundle;
            }, cancellation);
        }

        public async Task<ResourceBundleDto> UpdateCaptureTextAsync(ResourceBundleDto bundle, string text, CancellationToken cancellation)
        {
            if (bundle == null)
                throw new ArgumentNullException(nameof(bundle));
            if (text == null)
                throw new ArgumentNullException(nameof(text));
            if (bundle.Files.Count != 1 || bundle.Files[0].MediaType is not ("text/plain" or "text/markdown"))
                throw new InvalidOperationException(
                    "Only a single plain-text capture can be edited.");
            if (Encoding.UTF8.GetByteCount(text) > 1024 * 1024)
                throw new IOException(
                    "Editable resource text exceeds 1 MiB.");

            await Task.Run(() =>
            {
                cancellation.ThrowIfCancellationRequested();
                var directory = Staged(bundle.Id);
                if (directory != bundle.Directory)
                    throw new InvalidOperationException(
                        "The resource staging identity changed.");
                var path = System.IO.Path.Combine(directory, bundle.Files[0].Name);
                Guard(path);
                System.IO.File.WriteAllText(path, text, new UTF8Encoding(false));
            }, cancellation).ConfigureAwait(false);

            return await CompleteCaptureAsync(bundle.Id, bundle.Name, bundle.Agent, bundle.Files[0].Name, cancellation).ConfigureAwait(false);
        }

        public async Task<ResourceBundleDto> SaveAsync(ResourceBundleDto staged, string name, string? projectName, CancellationToken cancellation)
        {
            if (staged == null)
                throw new ArgumentNullException(nameof(staged));
            ValidateName(name);
            await _gate.WaitAsync(cancellation).ConfigureAwait(false);

            try
            {
                return await Task.Run(() =>
                {
                    var source = Staged(staged.Id);
                    if (source != staged.Directory)
                        throw new InvalidOperationException(
                            "The resource staging identity changed.");
                    var library = Library(projectName);
                    System.IO.Directory.CreateDirectory(library);
                    var destination = System.IO.Path.Combine(library, name);
                    Guard(destination);
                    if (System.IO.Directory.Exists(destination) || System.IO.File.Exists(destination))
                        throw new IOException(
                            "A resource with that name already exists. Choose another name.");

                    var temporary = System.IO.Path.Combine(library, ".resource-" + Guid.NewGuid().ToString("N"));
                    Guard(temporary);
                    System.IO.Directory.CreateDirectory(temporary);

                    try
                    {
                        long bytes = 0;
                        foreach (var file in staged.Files)
                        {
                            cancellation.ThrowIfCancellationRequested();
                            ResourceResponse.ValidateFilename(file.Name);
                            var inputPath = System.IO.Path.Combine(source, file.Name);
                            Guard(inputPath);
                            using var input = new FileStream(inputPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                            using var output = new FileStream(System.IO.Path.Combine(temporary, file.Name), FileMode.CreateNew, FileAccess.Write, FileShare.None);
                            var buffer = new byte[65536];
                            int count;
                            while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                cancellation.ThrowIfCancellationRequested();
                                bytes += count;
                                if (input.Position > MaximumFileBytes || bytes > MaximumBundleBytes)
                                    throw new IOException(
                                        "The resource exceeds its file or bundle size limit.");
                                output.Write(buffer, 0, count);
                            }
                        }

                        var saved = new ResourceBundleDto(staged.Id, name, staged.Description, staged.Agent,
                            staged.CreatedAt, temporary, projectName
                                ?? "Global", staged.Files.Select(file => FileEntry(temporary, file.Name)));

                        new ResourcePreviewStore(staged).CopyTo(temporary);
                        WriteMetadata(saved);
                        cancellation.ThrowIfCancellationRequested();
                        Guard(destination);
                        System.IO.Directory.Move(temporary, destination);

                        return new ResourceBundleDto(saved.Id, saved.Name, saved.Description, saved.Agent,
                            saved.CreatedAt, destination, saved.Scope, saved.Files.Select(file => new ResourceFileDto(
                                file.Name, System.IO.Path.Combine(destination, file.Name), file.Bytes, file.MediaType)));
                    }
                    finally
                    {
                        if (System.IO.Directory.Exists(temporary))
                            DeleteOwned(temporary);
                    }
                }, cancellation).ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }
        }

        public bool IsGlobal(ResourceBundleDto bundle)
        {
            if (bundle == null)
                throw new ArgumentNullException(nameof(bundle));

            return string.Equals(System.IO.Path.GetDirectoryName(bundle.Directory), Library(null), StringComparison.OrdinalIgnoreCase);
        }

        public async Task<string?> ReadSavedTextAsync(ResourceBundleDto bundle, CancellationToken cancellation)
        {
            if (!Editable(bundle))
                return null;

            await _gate.WaitAsync(cancellation).ConfigureAwait(false);

            try
            {
                return await Task.Run(() =>
                {
                    var current = SavedBundle(bundle);
                    if (!Editable(current))
                        return null;

                    try
                    {
                        var bytes = File.ReadAllBytes(current.Files[0].Path);

                        var offset = bytes.Take(3).SequenceEqual(Encoding.UTF8.GetPreamble())
                            ? 3
                            : 0;

                        return new UTF8Encoding(false, true).GetString(bytes, offset, bytes.Length - offset);
                    }
                    catch (DecoderFallbackException)
                    {
                        return null;
                    }
                }, cancellation).ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }
        }

        private static bool Editable(ResourceBundleDto bundle)
            => !bundle.IsStartingPoint && bundle.Files.Count == 1 && bundle.Files[0].Bytes <= 1024 * 1024
                && bundle.Files[0].MediaType is "text/plain" or "text/markdown";

        public async Task SaveTextAsync(ResourceBundleDto bundle, string original, string text, CancellationToken cancellation)
        {
            if (original == null || text == null)
                throw new ArgumentNullException(original == null
                    ? nameof(original)
                    : nameof(text));

            await _gate.WaitAsync(cancellation).ConfigureAwait(false);

            try
            {
                await Task.Run(() =>
                {
                    var current = SavedBundle(bundle);
                    if (!Editable(current) || current.Files[0].Name != bundle.Files.Single().Name)
                        throw new IOException("The resource is no longer editable.");

                    var path = current.Files[0].Path;
                    var bytes = File.ReadAllBytes(path);
                    var bom = bytes.Take(3).SequenceEqual(Encoding.UTF8.GetPreamble());
                    var encoding = new UTF8Encoding(bom, true);

                    var offset = bom
                        ? 3
                        : 0;

                    if (encoding.GetString(bytes, offset, bytes.Length - offset) != original)
                        throw new IOException("The resource changed on disk. Copy your edits before reopening it.");
                    if (encoding.GetByteCount(text) + offset > 1024 * 1024)
                        throw new IOException("Editable resource text exceeds 1 MiB.");

                    var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";

                    try
                    {
                        File.WriteAllText(temp, text, encoding);
                        cancellation.ThrowIfCancellationRequested();
                        File.Replace(temp, path, null);
                    }
                    finally
                    {
                        if (File.Exists(temp))
                            File.Delete(temp);
                    }
                }, cancellation).ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<ResourceBundleDto> RenameAsync(ResourceBundleDto bundle, string name, CancellationToken cancellation = default)
        {
            if (bundle == null)
                throw new ArgumentNullException(nameof(bundle));
            ValidateName(name);
            await _gate.WaitAsync(cancellation).ConfigureAwait(false);

            try
            {
                return await Task.Run(() =>
                {
                    var current = SavedBundle(bundle);
                    if (current.Name == name)
                        return current;

                    var destination = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(current.Directory)!, name);
                    Guard(destination);
                    if (System.IO.File.Exists(destination) || System.IO.Directory.Exists(destination))
                        throw new IOException(
                            "A resource with that name already exists. Choose another name.");

                    cancellation.ThrowIfCancellationRequested();
                    // The directory is the canonical bundle name; payload/metadata bytes remain intact.
                    System.IO.Directory.Move(current.Directory, destination);

                    return new ResourceBundleDto(current.Id, name, current.Description, current.Agent,
                        current.CreatedAt, destination, current.Scope, current.Files.Select(file => new ResourceFileDto(
                            file.Name, System.IO.Path.Combine(destination, file.Name), file.Bytes, file.MediaType)), current.IsStartingPoint);
                }, cancellation).ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task DeleteAsync(ResourceBundleDto bundle, CancellationToken cancellation = default)
        {
            if (bundle == null)
                throw new ArgumentNullException(nameof(bundle));

            await _gate.WaitAsync(cancellation).ConfigureAwait(false);

            try
            {
                await Task.Run(() =>
                {
                    var current = SavedBundle(bundle);
                    if (current.IsStartingPoint)
                        throw new InvalidOperationException(
                            "This resource is the game's starting point and cannot be deleted.");
                    var paths = System.IO.Directory.EnumerateFileSystemEntries(current.Directory).Take(20).ToArray();
                    if (paths.Length > 19)
                        throw new IOException(
                            "The resource directory contains unexpected extra files.");

                    var handles = new List<FileStream>();

                    try
                    {
                        foreach (var path in paths)
                        {
                            Guard(path);
                            if (System.IO.Directory.Exists(path))
                                throw new IOException(
                                    "Unexpected directory inside the resource.");
                            // Refuse an in-use file before deleting any contents. Owned handles permit deletion.
                            handles.Add(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Delete));
                        }

                        cancellation.ThrowIfCancellationRequested();
                        DeleteOwned(current.Directory);
                    }
                    finally
                    {
                        foreach (var handle in handles)
                            handle.Dispose();
                    }
                }, cancellation).ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }
        }

        private ResourceBundleDto SavedBundle(ResourceBundleDto bundle)
        {
            ValidateName(bundle.Name);
            var source = System.IO.Path.GetFullPath(bundle.Directory);
            var global = System.IO.Path.Combine(Library(null), bundle.Name);
            if (string.Equals(source, global, StringComparison.OrdinalIgnoreCase) == false)
            {
                var local = System.IO.Path.Combine(Library(bundle.Scope), bundle.Name);
                if (string.Equals(source, local, StringComparison.OrdinalIgnoreCase) == false)
                    throw new IOException(
                        "The resource is outside its saved library.");
            }

            Guard(source);
            var current = Read(source, bundle.Scope);
            if (current.Id != bundle.Id)
                throw new IOException(
                    "The resource changed since it was opened. Reopen it before trying again.");

            return current;
        }

        public async Task<IReadOnlyList<ResourceBundleDto>> ListAsync(string projectName, CancellationToken cancellation)
        {
            var listing = await ListWithStatusAsync(projectName, cancellation).ConfigureAwait(false);

            return listing.Bundles;
        }

        public Task<ResourceLibraryListingDto> ListWithStatusAsync(string projectName, CancellationToken cancellation)
        {
            if (projectName == null)
                throw new ArgumentNullException(nameof(projectName));

            return Task.Run<ResourceLibraryListingDto>(() =>
            {
                var gameEntries = new List<ResourceBundleDto>();
                var globalEntries = new List<ResourceBundleDto>();
                var gameLimited = false;
                var globalLimited = false;
                foreach (var scope in (projectName.Length == 0
                    ? new[] { "" }
                    : new[] { projectName, "" }))
                {
                    var library = Library(scope.Length == 0
                        ? null
                        : scope);

                    if (System.IO.Directory.Exists(library) == false)
                        continue;
                    var directories = System.IO.Directory.EnumerateDirectories(library).Take(1025).ToArray();
                    if (scope.Length == 0)
                        globalLimited = directories.Length > 1024;
                    else
                        gameLimited = directories.Length > 1024;

                    foreach (var directory in directories.Take(1024))
                    {
                        cancellation.ThrowIfCancellationRequested();
                        if (System.IO.Path.GetFileName(directory).StartsWith(".", StringComparison.Ordinal))
                            continue;

                        try
                        {
                            var target = scope.Length == 0
                                ? globalEntries
                                : gameEntries;

                            target.Add(Read(directory, scope.Length == 0
                                ? "Global"
                                : scope));
                        }
                        catch (Exception error) when (error is IOException || error is InvalidDataException || error is ArgumentException || error is System.Text.Json.JsonException || error is InvalidOperationException || error is FormatException)
                        {
                            // An incomplete or foreign directory is not a library entry.
                        }
                    }
                }

                return new ResourceLibraryListingDto(gameEntries, globalEntries, gameLimited, globalLimited);
            }, cancellation);
        }

        public string StagedFile(string id, string filename)
        {
            ResourceResponse.ValidateFilename(filename);
            var result = System.IO.Path.Combine(Staged(id), filename);
            Guard(result);

            return result;
        }

        public async Task<ResourceBundleDto> ImportHtmlAsync(string filename, byte[] bytes, CancellationToken cancellation = default)
        {
            ResourceResponse.ValidateFilename(filename);
            if (bytes == null)
                throw new ArgumentNullException(nameof(bytes));
            if (System.IO.Path.GetExtension(filename).ToLowerInvariant() is not (".html" or ".htm") || bytes.Length == 0 || bytes.LongLength > MaximumFileBytes)
                throw new InvalidDataException(
                    "Choose a non-empty self-contained HTML file within the resource size limit.");
            new UTF8Encoding(false, true).GetCharCount(bytes);
            var owned = bytes.ToArray();
            var id = "resource-" + Guid.NewGuid().ToString("N");
            var directory = await CreateStagingAsync(id, cancellation).ConfigureAwait(false);

            try
            {
                return await Task.Run(() =>
                {
                    cancellation.ThrowIfCancellationRequested();
                    var path = StagedFile(id, filename);
                    System.IO.File.WriteAllBytes(path, owned);

                    var bundle = new ResourceBundleDto(id, SuggestName(System.IO.Path.GetFileNameWithoutExtension(filename)),
                        "Imported HTML prototype. Only this file is included; its assets must be embedded.", "Imported file", DateTimeOffset.UtcNow,
                        directory, "Unsaved", new[] { FileEntry(directory, filename) });

                    WriteMetadata(bundle);

                    return bundle;
                }, cancellation).ConfigureAwait(false);
            }
            catch
            {
                await DiscardAsync(id).ConfigureAwait(false);
                throw;
            }
        }

        public async Task DiscardAsync(string id)
        {
            await _gate.WaitAsync().ConfigureAwait(false);

            try
            {
                await Task.Run(() => DeleteOwned(Staged(id))).ConfigureAwait(false);
                _ownedStages.Remove(id);
            }
            finally
            {
                _gate.Release();
            }
        }

        public static string SuggestName(string value)
        {
            var clean = System.Text.RegularExpressions.Regex.Replace(value
                ?? "", "[<>:\"/\\\\|?*\\x00-\\x1f\\x7f]", "-").Trim().Trim('.');

            if (clean.Length > 80)
                clean = clean.Substring(0, 80).Trim().Trim('.');

            try
            {
                ValidateName(clean);

                return clean;
            }
            catch (ArgumentException)
            {
                return "Resource";
            }
        }

        public static string MediaType(string filename)
        {
            switch (System.IO.Path.GetExtension(filename).ToLowerInvariant())
            {
                case ".html": case ".htm": return "text/html";
                case ".png": return "image/png";
                case ".jpg": case ".jpeg": return "image/jpeg";
                case ".webp": return "image/webp";
                case ".gif": return "image/gif";
                case ".svg": return "image/svg+xml";
                case ".mp3": return "audio/mpeg";
                case ".wav": return "audio/wav";
                case ".ogg": case ".oga": return "audio/ogg";
                case ".m4a": return "audio/mp4";
                case ".mp4": return "video/mp4";
                case ".webm": return "video/webm";
                case ".ogv": return "video/ogg";
                case ".js": return "application/javascript";
                case ".json": return "application/json";
                case ".css": return "text/css";
                case ".txt": case ".md": case ".markdown": case ".patch": case ".diff": return "text/plain";
                default: return "application/octet-stream";
            }
        }

        public static void ValidateName(string name)
        {
            ProjectNamePolicy.Validate(name);
            if (name.StartsWith(".", StringComparison.Ordinal))
                throw new ArgumentException(
                    "A resource name cannot start with a dot.", nameof(name));
        }

        private string Library(string? project)
        {
            if (project == null)
            {
                var global = System.IO.Path.Combine(_root, "resource");
                Guard(global);

                return global;
            }
            ProjectNamePolicy.Validate(project);
            var directory = System.IO.Path.Combine(_root, "games", project);
            Guard(directory);
            if (System.IO.File.Exists(System.IO.Path.Combine(directory, "game.html")) == false)
                throw new IOException(
                    "The resource's game is no longer available.");
            var result = System.IO.Path.Combine(directory, "resource");
            Guard(result);

            return result;
        }

        private string Staged(string id)
        {
            if (id == null || System.Text.RegularExpressions.Regex.IsMatch(id, @"\Aresource-[a-f0-9]{32}\z") == false)
                throw new ArgumentException(
                    "The resource staging ID is invalid.", nameof(id));
            var result = System.IO.Path.Combine(_staging, id);
            Guard(result);

            return result;
        }

        private ResourceFileDto FileEntry(string directory, string name)
        {
            ResourceResponse.ValidateFilename(name);
            var path = System.IO.Path.Combine(directory, name);
            Guard(path);
            var info = new FileInfo(path);
            if (info.Exists == false || info.Length > MaximumFileBytes)
                throw new IOException(
                    "A resource file is missing or larger than 128 MiB.");

            return new ResourceFileDto(name, path, info.Length, MediaType(name));
        }

        private ResourceBundleDto Read(string directory, string scope)
        {
            Guard(directory);
            var metadata = System.IO.Path.Combine(directory, MetadataName);
            Guard(metadata);
            if (new FileInfo(metadata).Length > 65536)
                throw new IOException(
                    "Resource metadata is too large.");

            var value = JsonNode.Parse(System.IO.File.ReadAllText(metadata)) as JsonObject
                ?? throw new InvalidDataException(
                    "Resource metadata must be an object.");

            var list = value["files"] as JsonArray
                ?? throw new InvalidDataException(
                    "Resource metadata must list its files.");

            var names = list.Select(item => item?.GetValue<string>()
                ?? throw new InvalidDataException(
                    "Resource metadata contains an empty filename.")).ToArray();

            if (names.Length == 0 || names.Length > 16 || names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Length)
                throw new IOException(
                    "Resource metadata has an invalid file list.");
            var files = names.Select(name => FileEntry(directory, name)).ToArray();
            if (files.Sum(file => file.Bytes) > MaximumBundleBytes)
                throw new IOException(
                    "Resource bundle exceeds 256 MiB.");

            string Text(string key)
                => value[key]?.GetValue<string>()
                    ?? throw new InvalidDataException(
                        "Resource metadata is missing " + key + ".");

            var startingPoint = scope == "Global" || scope == "Unsaved"
                ? null
                : new StudioMetadataStore(new FileProjectStorage(System.IO.Path.Combine(_root, "games", scope)))
                    .ReadSnapshotAsync().GetAwaiter().GetResult().Creation?.StartingPointResourceId;

            return new ResourceBundleDto(Text("id"), System.IO.Path.GetFileName(directory), Text("description"), Text("agent"),
                DateTimeOffset.Parse(Text("createdAt"), System.Globalization.CultureInfo.InvariantCulture), directory, scope, files, Text("id") == startingPoint);
        }

        private void WriteMetadata(ResourceBundleDto bundle)
        {
            var files = new JsonArray();
            foreach (var file in bundle.Files)
                files.Add(file.Name);

            var metadata = new JsonObject
            {
                ["id"] = bundle.Id, ["name"] = bundle.Name, ["description"] = bundle.Description,
                ["agent"] = bundle.Agent, ["createdAt"] = bundle.CreatedAt.ToString("O"), ["files"] = files
            };

            var path = System.IO.Path.Combine(bundle.Directory, MetadataName);
            Guard(path);
            System.IO.File.WriteAllText(path, metadata.ToJsonString(), new UTF8Encoding(false));
        }

        private void DeleteOwned(string directory)
        {
            Guard(directory);
            if (System.IO.Directory.Exists(directory) == false)
                return;
            foreach (var item in System.IO.Directory.GetFileSystemEntries(directory))
            {
                Guard(item);
                if (System.IO.Directory.Exists(item))
                    throw new IOException(
                        "Unexpected directory inside a resource staging area.");
            }
            System.IO.Directory.Delete(directory, true);
        }

        private void Guard(string path)
        {
            var full = System.IO.Path.GetFullPath(path);
            if (full != _root && full.StartsWith(_root.TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) == false)
                throw new IOException(
                    "The resource path leaves its Studio root.");
            var cursor = full;
            while (cursor.Length > 0)
            {
                if ((System.IO.File.Exists(cursor) || System.IO.Directory.Exists(cursor)) && (System.IO.File.GetAttributes(cursor) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException(
                        "Resource paths cannot pass through links or reparse points.");

                cursor = System.IO.Path.GetDirectoryName(cursor)
                    ?? "";
            }
        }
    }
}
