using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace GameStudio.App
{
    /// <summary>Produces file and line details for the patch review display.</summary>
    internal static class PatchPreviewReader
    {
        public static Task<PatchFileDto[]> ReadAsync(AppLog? log, DiffActivityDto activity, ActivityFailureDto? failure)
        {
            ArgumentNullException.ThrowIfNull(activity);

            var selected = failure == null
                ? activity.Failures.OrderByDescending(item => item.Number).FirstOrDefault()
                : failure;

            return Task.Run(() =>
            {
                if (log == null || selected?.LogPath == null)
                    return Array.Empty<PatchFileDto>();

                try
                {
                    var path = log.ResolveLogPath(selected.LogPath);
                    using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                    if (stream.Length > AppLog.RejectionReportMaximumBytes)
                        return Array.Empty<PatchFileDto>();
                    using var document = JsonDocument.Parse(stream);
                    var record = document.RootElement;
                    if (record.GetProperty("format").GetString() != "scg.rejected-patch.v1"
                        || record.GetProperty("provider").GetString() != activity.Provider
                        || record.GetProperty("project").GetString() != activity.ProjectName)
                        return Array.Empty<PatchFileDto>();

                    var identity = record.TryGetProperty("activityId", out var id) && id.ValueKind == JsonValueKind.String
                        ? id.GetString()
                        : record.GetProperty("diffId").GetString();

                    if (identity != activity.DiffId)
                        return Array.Empty<PatchFileDto>();
                    var files = new List<PatchFileDto>();
                    foreach (var patch in record.GetProperty("patches").EnumerateArray())
                    {
                        if (patch.GetProperty("storage").GetString() != "saved")
                            continue;

                        var field = patch.GetProperty("validatedTextIsReceived").GetBoolean()
                            ? "receivedText"
                            : "validatedText";

                        if (patch.GetProperty(field).GetString() is { } text)
                            files.AddRange(Parse(text));
                    }

                    return files.ToArray();
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException
                    or KeyNotFoundException or InvalidOperationException)
                {
                    return Array.Empty<PatchFileDto>();
                }
            });
        }

        // Presentation only: no repairing, validation or source matching occurs here.
        public static PatchFileDto[] Parse(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            var files = new Dictionary<string, List<PatchLineDto>>(StringComparer.Ordinal);
            var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            List<PatchLineDto>? current = null;
            var aider = false;
            var instruction = "context";

            for (var index = 0; index < lines.Length; index++)
            {
                var line = lines[index];
                if (aider && current != null && instruction is "remove" or "add")
                {
                    var sectionKind = line is "=======" or ">>>>>>> REPLACE"
                        ? "header"
                        : instruction;

                    current.Add(new PatchLineDto(line, sectionKind));
                    if (line == "=======")
                        instruction = "add";
                    if (line == ">>>>>>> REPLACE")
                        current = null;
                    continue;
                }

                var header = new[] { "*** Update File: ", "*** Add File: ", "*** Delete File: " }
                    .FirstOrDefault(prefix => line.StartsWith(prefix, StringComparison.Ordinal));

                if (header != null)
                    aider = false;

                string? path = header == null
                    ? null
                    : line[header.Length..];

                if (path == null && index + 1 < lines.Length && lines[index + 1] == "<<<<<<< SEARCH")
                {
                    path = line;
                    aider = true;
                    instruction = "header";
                }
                if (path != null)
                {
                    if (files.TryGetValue(path, out current) == false)
                    {
                        current = new List<PatchLineDto>();
                        files.Add(path, current);
                    }
                }
                if (line == "*** End Patch" || line.StartsWith("GAMESTUDIO_DIFF_", StringComparison.Ordinal))
                    current = null;
                if (line == "*** Begin Patch")
                    continue;

                var kind = aider
                    ? instruction
                    : line.StartsWith('+')
                        ? "add"
                        : line.StartsWith('-')
                            ? "remove"
                            : "context";

                if (header != null || path != null || line.StartsWith("***", StringComparison.Ordinal)
                    || line.StartsWith("@@", StringComparison.Ordinal)
                    || line is "<<<<<<< SEARCH" or "=======" or ">>>>>>> REPLACE")
                    kind = "header";
                current?.Add(new PatchLineDto(line, kind));
                if (aider && line == "<<<<<<< SEARCH")
                    instruction = "remove";
                if (aider && line == "=======")
                    instruction = "add";
                if (aider && line == ">>>>>>> REPLACE")
                    current = null;
            }

            if (files.Count == 0 && string.IsNullOrWhiteSpace(text) == false)
            {
                var raw = lines.Where(line => line is not ("*** Begin Patch" or "*** End Patch")
                    && line.StartsWith("GAMESTUDIO_DIFF_", StringComparison.Ordinal) == false);

                return new[] { new PatchFileDto("Captured change", raw.Select(line => new PatchLineDto(line, "context"))) };
            }

            return files.Select(item => new PatchFileDto(item.Key, item.Value)).ToArray();
        }
    }
}
