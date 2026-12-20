using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using GameStudio.Core.Response;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Prepares the current request's message and attachment files and owns the staging folder until release.</summary>
    internal sealed class ProjectTransfer : IDisposable
    {
        // A full request can also carry instructions, one prototype and one screenshot.
        public const int MaximumRequestFiles = SourceUploadSize.MaximumParts + 3;

        private readonly string _parent;
        private readonly GameStudio.Content.ContentStore _content;
        private readonly object _gate = new();
        private string? _runFolder;
        private bool _disposed;

        public ProjectTransfer(string exportParent, string projectFolder)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(exportParent);
            ArgumentException.ThrowIfNullOrWhiteSpace(projectFolder);
            _parent = Path.GetFullPath(exportParent);
            _content = StudioRuntime.Create(projectFolder);
        }

        public ProjectPacketDto Prepare(byte[] corpus, byte[]? png, string instruction, string projectName, string listenerId)
            => PrepareForFormat(corpus, png, instruction, projectName, listenerId, AgentDiffFormats.DefaultFormat);

        public ProjectPacketDto PrepareForFormat(byte[] corpus, byte[]? png, string instruction, string projectName, string listenerId, string format,
            ProjectCreationDto? creation = null, IReadOnlyList<SourceAttachmentDto>? projectAttachments = null, int? maxProjectPartBytes = null, IReadOnlyList<string>? extras = null, string? inventory = null)
        {
            ArgumentNullException.ThrowIfNull(corpus);
            if (creation?.StartingPointResourceId == null)
                ArgumentException.ThrowIfNullOrWhiteSpace(instruction);
            PatchFormat.Name(format);
            SourceUploadSize.Validate(maxProjectPartBytes);
            if (projectAttachments != null)
                ValidateProjectAttachments(projectAttachments, true);
            if (maxProjectPartBytes.HasValue && projectAttachments == null)
                throw new ArgumentException("Multipart preparation requires its complete attachment set.", nameof(projectAttachments));

            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (png != null && (png.Length < 8 || Convert.ToHexString(png.AsSpan(0, 8)) != "89504E470D0A1A0A"))
                    throw new ArgumentException(
                        "The project snap is unavailable.");

                _runFolder ??= Path.Combine(_parent, "run-" + Guid.NewGuid());
                var directory = Path.Combine(_runFolder, "packet-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(directory);

                try
                {
                    var files = new List<string>();

                    var requestId = projectAttachments?[0].UploadSet
                        ?? Guid.NewGuid();

                    var upload = new ProjectUpload(requestId, png != null);
                    string? fragment = null;
                    object? prototype = null;
                    if (creation != null)
                    {
                        if (creation.StartingPointResourceId != null)
                        {
                            var resource = new ResourceLibraryStore(_content.Folders.Workspace).ListAsync(projectName, default).GetAwaiter().GetResult()
                                .SingleOrDefault(bundle => bundle.Scope == projectName && bundle.Id == creation.StartingPointResourceId)
                                ?? throw new FileNotFoundException("This game's starting-point resource is missing. Restore it before posting Create game.");

                            upload = new ProjectUpload(requestId, png != null, PrototypeAttachment.Extension(resource));
                            var material = PrototypeAttachment.Write(resource, directory, upload);
                            files.Add(Path.Combine(directory, material));
                            prototype = new { name = material, entries = resource.Files.Select(file => file.Name).ToArray() };
                        }

                        fragment = _content.ReadText("Agent/Prompt/" + (creation.StartingPointResourceId == null
                            ? "create-game-prompt.txt"
                            : "port-game-prompt.txt"));
                    }

                    if (projectAttachments == null)
                        corpus = upload.IdentifyProject(corpus);

                    var contract = ComposeInstructions(corpus, instruction, _content.ReadText("Agent/Prompt/project-prompt.txt"),
                        upload, listenerId, format, null, projectAttachments, _content.ReadText, fragment, prototype, extras, inventory);

                    var instructionPath = Path.Combine(directory, upload.InstructionName);
                    File.WriteAllText(instructionPath, contract.Instructions, new UTF8Encoding(false));
                    files.Insert(0, instructionPath);
                    if (projectAttachments == null)
                    {
                        var sourcePath = Path.Combine(directory, upload.ProjectName);
                        File.WriteAllBytes(sourcePath, corpus);
                        files.Insert(1, sourcePath);
                    }
                    else
                    {
                        var position = 1;
                        foreach (var attachment in projectAttachments)
                        {
                            var path = Path.Combine(directory, attachment.Filename);
                            File.WriteAllBytes(path, attachment.CopyBytes());
                            files.Insert(position++, path);
                        }
                    }

                    if (png != null)
                    {
                        var screenshot = Path.Combine(directory, upload.ScreenshotName);
                        File.WriteAllBytes(screenshot, png);
                        files.Add(screenshot);
                    }

                    if (extras != null)
                        files.AddRange(extras);
                    if (!files.Select(Path.GetFileName).SequenceEqual(contract.Files))
                        throw new InvalidDataException(
                            "The prepared files do not match the request manifest.");

                    return new ProjectPacketDto(files.AsReadOnly(), contract.LaunchMessage, instructionPath, contract.DiffId, projectName)
                    {
                        Upload = upload,
                        ActivityId = "task-" + contract.RequestId, OutgoingFormat = format, MaxProjectPartBytes = maxProjectPartBytes, ProjectPartCount = projectAttachments?.Count
                            ?? 1,
                        ScreenshotFile = png == null
                            ? null
                            : Path.Combine(directory, upload.ScreenshotName)
                    };
                }
                catch
                {
                    Directory.Delete(directory, true);

                    throw;
                }
            }
        }

        public string PrepareAttachment(string name, byte[] content)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            ArgumentNullException.ThrowIfNull(content);
            if (name is not ("instruction.txt" or "project.txt" or "source.txt" or "screenshot.png"))
                throw new ArgumentException(
                    "Unsupported project attachment name.", nameof(name));

            if (name == "screenshot.png")
                name = new ProjectUpload(Guid.NewGuid(), true).ScreenshotName;
            if (name == "project.txt")
            {
                var upload = new ProjectUpload(Guid.NewGuid());
                name = upload.ProjectName;
                content = upload.IdentifyProject(content);
            }

            return WriteAttachment(name, content);
        }

        public IReadOnlyList<string> PrepareProjectAttachments(IReadOnlyList<SourceAttachmentDto> attachments)
        {
            ArgumentNullException.ThrowIfNull(attachments);
            ValidateProjectAttachments(attachments, false);
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _runFolder ??= Path.Combine(_parent, "run-" + Guid.NewGuid());
                var directory = Path.Combine(_runFolder, "packet-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(directory);

                try
                {
                    var files = new List<string>();
                    foreach (var attachment in attachments)
                    {
                        var path = Path.Combine(directory, attachment.Filename);
                        File.WriteAllBytes(path, attachment.CopyBytes());
                        files.Add(path);
                    }

                    return files.AsReadOnly();
                }
                catch
                {
                    Directory.Delete(directory, true);

                    throw;
                }
            }
        }

        private static void ValidateProjectAttachments(IReadOnlyList<SourceAttachmentDto> attachments, bool requireNumbered)
        {
            if (attachments.Count == 0 || attachments.Count > SourceUploadSize.MaximumParts || attachments[0]?.UploadSet is not Guid requestId)
                throw new ArgumentException("A complete project attachment set is required.", nameof(attachments));

            var upload = new ProjectUpload(requestId);
            if (requireNumbered == false && attachments.Count == 1 && attachments[0].Filename == upload.ProjectName)
                return;

            for (var i = 0; i < attachments.Count; i++)
            {
                if (attachments[i]?.UploadSet != requestId || attachments[i].Filename != upload.PartName(i + 1, attachments.Count))
                    throw new ArgumentException("Mixed, incomplete or unordered project attachments.", nameof(attachments));
            }
        }

        public string PrepareSourceAttachment(byte[] content)
        {
            ArgumentNullException.ThrowIfNull(content);
            var header = Encoding.UTF8.GetString(content, 0, Math.Min(content.Length, 4096));
            var match = Regex.Match(header, @"\A(?:# (?:Game Studio|SCG) reference[^\r\n]*\r?\n\r?\n)?## File: ([^\r\n]+)\r?\n");
            if (match.Success == false)
                throw new InvalidDataException(
                    "The prepared source document has no file heading.");

            var path = match.Groups[1].Value;
            if (path.Contains('\\') || path.Contains(':') || path.Split('/').Any(part => string.IsNullOrWhiteSpace(part) || part is "." or ".."))
                throw new InvalidDataException(
                    "The prepared source document path is invalid.");

            var name = path == "agent-reference.txt" && (match.Value.StartsWith("# Game Studio reference", StringComparison.Ordinal) || match.Value.StartsWith("# SCG reference", StringComparison.Ordinal))
                ? "Game-Studio-reference.txt"
                : Regex.Replace(path.Replace("/", "__"), @"[^\p{L}\p{N}._-]", "_");

            if (name.StartsWith('.') || Regex.IsMatch(name, @"\A(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|\z)", RegexOptions.IgnoreCase))
                name = "source-" + name;
            if (name.Length > 140)
                name = name[..110] + "-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)))[..12];
            if (name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) == false)
                name += ".txt";

            if (name == "screenshot.png")
                name = new ProjectUpload(Guid.NewGuid(), true).ScreenshotName;
            if (name == "project.txt")
                name = new ProjectUpload(Guid.NewGuid()).ProjectName;

            return WriteAttachment(name, content);
        }

        private string WriteAttachment(string name, byte[] content)
        {
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || Path.GetFileName(name) != name)
                throw new InvalidDataException(
                    "Invalid attachment filename.");

            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _runFolder ??= Path.Combine(_parent, "run-" + Guid.NewGuid());
                var directory = Path.Combine(_runFolder, "attachment-" + Guid.NewGuid());
                Directory.CreateDirectory(directory);
                var target = Path.Combine(directory, name);
                File.WriteAllBytes(target, content);

                return target;
            }
        }

        public static PacketTextDto CreateInstructions(byte[] corpus, string instruction, string template, bool includeScreenshot, string listenerId)
            => CreateInstructionsForFormat(corpus, instruction, template, includeScreenshot, listenerId, AgentDiffFormats.DefaultFormat);

        public static PacketTextDto CreateInstructionsForFormat(byte[] corpus, string instruction, string template, bool includeScreenshot, string listenerId, string format, string? syntax = null)
        {
            var upload = new ProjectUpload(Guid.NewGuid(), includeScreenshot);

            return ComposeInstructions(upload.IdentifyProject(corpus), instruction, template, upload, listenerId, format, syntax, null);
        }

        private static PacketTextDto ComposeInstructions(byte[] corpus, string instruction, string template, ProjectUpload upload,
            string listenerId, string format, string? syntax, IReadOnlyList<SourceAttachmentDto>? sourceFiles,
            Func<string, string>? read = null, string? creation = null, object? prototype = null,
            IReadOnlyList<string>? extras = null, string? inventory = null)
        {
            ArgumentNullException.ThrowIfNull(corpus);
            ArgumentNullException.ThrowIfNull(instruction);
            ArgumentNullException.ThrowIfNull(upload);
            ArgumentException.ThrowIfNullOrWhiteSpace(template);
            ArgumentException.ThrowIfNullOrWhiteSpace(listenerId);
            PatchFormat.Name(format);
            if (!Regex.IsMatch(listenerId, @"\A[a-zA-Z0-9_-]{1,96}\z"))
                throw new ArgumentException(
                    "Invalid game–agent routing UID.", nameof(listenerId));

            read ??= PatchFormat.ReadEmbedded;

            var common = syntax == null && format != "v4a"
                ? read("Agent/Patch/aider-common.txt")
                : null;

            var sources = sourceFiles == null
                ? new[] { new { name = upload.ProjectName, bytes = corpus.Length } }
                : sourceFiles.Select(part => new { name = part.Filename, bytes = Encoding.UTF8.GetByteCount(part.Text) }).ToArray();

            var result = SourceExport.ComposeRequest(new
            {
                mode = "project", task = instruction, template, id = listenerId, format, uploadId = upload.Id,
                screenshot = upload.HasScreenshot, creation, prototype, common, sources, multipart = sourceFiles != null,
                syntax = syntax
                    ?? read("Agent/Patch/" + format + ".txt"),
                extras = extras?.Select(Path.GetFileName).ToArray()
                    ?? Array.Empty<string>(),
                inventory,
                corpus = inventory == null
                    ? new UTF8Encoding(false, true).GetString(corpus)
                    : null
            });

            return Packet(result, upload.RequestId.ToString("N"), listenerId);
        }

        public static PacketTextDto CreateResourceInstructions(string template, string task, string id, bool includeScreenshot)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(template);
            ArgumentNullException.ThrowIfNull(task);
            ArgumentException.ThrowIfNullOrWhiteSpace(id);

            var result = SourceExport.ComposeRequest(new
            {
                mode = "resource", template, task, id, screenshot = includeScreenshot, uploadId = Guid.NewGuid().ToString("N")[..12]
            });

            return Packet(result, id, id);
        }

        private static PacketTextDto Packet(JsonElement result, string requestId, string id)
            => new PacketTextDto(requestId, result.GetProperty("launch").GetString()!, result.GetProperty("instructions").GetString()!, id)
            {
                Files = result.GetProperty("files").EnumerateArray().Select(file => file.GetString()!).ToArray()
            };

        public void Dispose()
        {
            lock (_gate)
            {
                _disposed = true;
                if (_runFolder != null && Directory.Exists(_runFolder))
                    Directory.Delete(_runFolder, true);
            }
        }
    }
}
