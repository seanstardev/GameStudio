using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace GameStudio.App
{
    /// <summary>Writes workspace diagnostics and exposes completion of outstanding error reports during shutdown.</summary>
    internal sealed class AppLog
    {
        public const int RejectedTextMaximumBytes = 4 * 1024 * 1024;
        public const int RejectionReportMaximumBytes = 8 * 1024 * 1024;

        private readonly string _root;
        private readonly object _errorGate = new();
        private Task _errors = Task.CompletedTask;

        public Task ErrorCompletion
        {
            get { lock (_errorGate) return _errors; }
        }

        public AppLog(string projectFolder)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(projectFolder);
            _root = Path.GetFullPath(projectFolder);
        }

        public string ResolveLogPath(string relative)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(relative);
            if (Regex.IsMatch(relative, @"\Alogs/log-[A-Za-z0-9-]+\.txt\z", RegexOptions.CultureInvariant) == false)
                throw new UnauthorizedAccessException(
                    "Only an activity's diagnostic text log can be opened.");

            var directory = Path.Combine(_root, "logs");
            var target = Path.Combine(directory, Path.GetFileName(relative));

            foreach (var path in new[] { _root, directory, target })
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new UnauthorizedAccessException(
                        "Linked diagnostic paths cannot be opened.");
            }

            if (File.Exists(target) == false)
                throw new FileNotFoundException(
                    "The diagnostic log is no longer available.", target);

            return target;
        }

        public Task<string?> RecordErrorAsync(string category, Exception error, string? diffId = null, string? provider = null,
            string? projectName = null, string? context = null)
        {
            ArgumentNullException.ThrowIfNull(error);
            lock (_errorGate)
            {
                var previous = _errors;

                var operation = Task.Run(async () =>
                {
                    try
                    {
                        await previous.ConfigureAwait(false);
                    }
                    catch (Exception previousFailure)
                    {
                        DiagnosticFailureReporter.Report("previous-log-write", previousFailure);
                    }

                    return TryWriteError(category, error, diffId, provider, projectName, context);
                });

                _errors = operation;

                return operation;
            }
        }

        public string? TryWriteError(string category, Exception error, string? diffId = null, string? provider = null,
            string? projectName = null, string? context = null)
        {
            ArgumentNullException.ThrowIfNull(error);

            try
            {
                string details;

                try
                {
                    details = ErrorDetails.Capture(error);
                }
                catch (Exception captureError)
                {
                    DiagnosticFailureReporter.Report("error-capture", captureError);

                    details = "Diagnostic capture failed. Original type: " + error.GetType().FullName
                        + "\nHResult: " + error.HResult;
                }

                return WriteFile("error-" + category, details + "\nContext: "
                    + ErrorDetails.Redact(context
                        ?? ""), diffId, provider, projectName, false);
            }
            catch (Exception loggingError)
            {
                DiagnosticFailureReporter.Report("error-log", loggingError);

                return null;
            }
        }

        public string? TryWriteFailure(FailureReportDto failure, string watchId, string? readId, string? activityId,
            string diffId, string provider, string projectName)
        {
            ArgumentNullException.ThrowIfNull(failure);

            try
            {
                using var details = JsonDocument.Parse(failure.Details);

                var text = JsonSerializer.Serialize(new
                {
                    format = "gamestudio.failure/v1", failure.Id, failure.CapturedAtUtc, failure.Category, failure.Address,
                    watchId, readId, activityId, details = details.RootElement
                });

                return WriteFile("error-" + failure.Category, text, diffId, provider, projectName, false);
            }
            catch (Exception error)
            {
                DiagnosticFailureReporter.Report("failure-log", error);

                return null;
            }
        }

        public string? TryWrite(string category, string message, string? diffId = null, string? provider = null, string? projectName = null)
            => WriteFile(category, message, diffId, provider, projectName, true);

        public Task<string?> RecordAsync(string category, string message, string? diffId = null, string? provider = null, string? projectName = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(category);
            ArgumentNullException.ThrowIfNull(message);
            var capturedAtUtc = DateTime.UtcNow;
            lock (_errorGate)
            {
                var previous = _errors;

                var operation = Task.Run(async () =>
                {
                    try
                    {
                        await previous.ConfigureAwait(false);
                    }
                    catch (Exception previousFailure)
                    {
                        DiagnosticFailureReporter.Report("previous-log-write", previousFailure);
                    }

                    try
                    {
                        return WriteFile(category, ErrorDetails.Redact(message), diffId, provider, projectName, true, capturedAtUtc);
                    }
                    catch (Exception error)
                    {
                        DiagnosticFailureReporter.Report("queued-log", error);

                        return null;
                    }
                });

                _errors = operation;

                return operation;
            }
        }

        public string? TryWriteIgnoredDownload(string message, string diffId, string provider, string projectName)
        {
            ArgumentNullException.ThrowIfNull(message);
            if (Encoding.UTF8.GetByteCount(message) > 65536)
                message = "{\"format\":\"gamestudio.ignored-download/v1\",\"capture\":\"omitted: diagnostic exceeded 64 KiB\"}";

            return WriteFile("diff-download-ignored", message, diffId, provider, projectName, false);
        }

        private string? WriteFile(string category, string message, string? diffId, string? provider, string? projectName, bool truncate, DateTime? capturedAtUtc = null)
        {
            try
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(category);
                ArgumentException.ThrowIfNullOrWhiteSpace(message);

                var directory = Path.Combine(_root, "logs");

                foreach (var path in new[] { _root, directory })
                {
                    if (Directory.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                        return null;
                }

                Directory.CreateDirectory(directory);

                var captured = capturedAtUtc
                    ?? DateTime.UtcNow;

                var stamp = captured.ToString("yyyyMMdd-HHmmss-fff", System.Globalization.CultureInfo.InvariantCulture);
                var file = Path.Combine(directory, "log-" + stamp + "-" + Guid.NewGuid().ToString("N")[..8] + ".txt");

                var text = "UTC: " + captured.ToString("O") + "\nCategory: " + category
                    + "\nProject: " + projectName + "\nProvider: " + provider + "\nDiff: " + diffId + "\n\n" + message;

                if (truncate && text.Length > 4096)
                    text = text[..4096] + "\n[truncated]\n";

                using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                using var writer = new StreamWriter(stream, new UTF8Encoding(false));
                writer.Write(text);

                return file;
            }
            catch (Exception error)
            {
                DiagnosticFailureReporter.Report("log-write", error);
                return null;
            }
        }

        public string? TryWriteRejection(string message, string? decision, string watchId,
            IReadOnlyList<RejectedPatchEvidenceDto> patches, string diffId, string provider, string projectName, string? activityId = null,
            string? outgoingFormat = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(message);
            ArgumentNullException.ThrowIfNull(patches);
            ArgumentNullException.ThrowIfNull(watchId);
            ArgumentNullException.ThrowIfNull(diffId);
            ArgumentNullException.ThrowIfNull(provider);
            ArgumentNullException.ThrowIfNull(projectName);

            string? target = null;
            var ownsTarget = false;

            try
            {
                var directory = Path.Combine(_root, "logs");
                foreach (var path in new[] { _root, directory })
                    if (Directory.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                        return null;
                Directory.CreateDirectory(directory);
                using var buffer = new MemoryStream();
                using (var writer = new Utf8JsonWriter(buffer))
                {
                    writer.WriteStartObject();
                    writer.WriteString("format", "scg.rejected-patch.v1");
                    writer.WriteString("category", "diff-rejected");
                    writer.WriteString("utc", DateTimeOffset.UtcNow);
                    writer.WriteString("project", projectName);
                    writer.WriteString("provider", provider);
                    writer.WriteString("diffId", diffId);
                    writer.WriteString("watchId", watchId);
                    writer.WriteString("activityId", activityId);
                    if (outgoingFormat != null)
                        writer.WriteString("outgoingFormat", outgoingFormat);

                    writer.WriteString("report", BoundedReportText(message));
                    WriteDecision(writer, decision);
                    writer.WriteString("textEncoding", "UTF-8 without BOM; received text is Studio input, not original provider transport bytes");
                    writer.WriteNumber("patchCount", patches.Count);
                    writer.WriteNumber("omittedPatchCount", Math.Max(0, patches.Count - 16));
                    writer.WriteStartArray("patches");
                    writer.Flush();
                    for (var index = 0; index < Math.Min(patches.Count, 16); index++)
                    {
                        var evidence = patches[index];
                        ArgumentNullException.ThrowIfNull(evidence);
                        var remaining = RejectionReportMaximumBytes - buffer.Length - (Math.Min(patches.Count, 16) - index) * 2048 - 64;
                        var entry = RejectionEntry(evidence, remaining);
                        writer.WriteRawValue(entry);
                        writer.Flush();
                    }
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }
                if (buffer.Length > RejectionReportMaximumBytes)
                    return null;

                var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff", System.Globalization.CultureInfo.InvariantCulture);
                target = Path.Combine(directory, "log-rejected-" + stamp + "-" + Guid.NewGuid().ToString("N") + ".txt");
                using (var stream = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    ownsTarget = true;
                    buffer.WriteTo(stream);
                }

                return target;
            }
            catch (Exception error)
            {
                DiagnosticFailureReporter.Report("log-write", error);
                if (ownsTarget && target != null)
                {
                    try
                    {
                        File.Delete(target);
                    }
                    catch (Exception cleanup)
                    {
                        DiagnosticFailureReporter.Report("log-cleanup", cleanup);
                        // A partial owned report remains eligible for normal retention.
                    }
                }

                return null;
            }
        }

        private static void WriteDecision(Utf8JsonWriter writer, string? decision)
        {
            writer.WritePropertyName("decision");
            var text = BoundedReportText(decision);
            if (text == null)
            {
                writer.WriteNullValue();

                return;
            }

            try
            {
                using var document = JsonDocument.Parse(text);
                document.RootElement.WriteTo(writer);
            }
            catch (JsonException)
            {
                writer.WriteStringValue(text);
            }
        }

        private static string? BoundedReportText(string? text)
            => text?.Length > 65536
                ? text[..65536] + "\n[report metadata truncated; retained patch text is unaffected]"
                : text;

        private static byte[] RejectionEntry(RejectedPatchEvidenceDto evidence, long remaining)
        {
            var status = "saved";
            byte[]? received = null;
            byte[]? validated = null;

            try
            {
                var utf8 = new UTF8Encoding(false, true);
                received = utf8.GetBytes(evidence.ReceivedText);
                validated = utf8.GetBytes(evidence.ValidatedText);
                if (received.Length > RejectedTextMaximumBytes || validated.Length > RejectedTextMaximumBytes)
                    status = "omitted-text-size-limit";
            }
            catch (EncoderFallbackException)
            {
                status = "omitted-invalid-unicode";
            }
            var same = string.Equals(evidence.ReceivedText, evidence.ValidatedText, StringComparison.Ordinal);

            byte[] Serialize(string storage)
                => JsonSerializer.SerializeToUtf8Bytes(new
                {
                    editSha256 = evidence.EditSha256, observedSourceSha256 = evidence.ObservedSourceSha256,
                    route = evidence.Route, readId = evidence.ReadId, acquisitionCandidate = evidence.AcquisitionCandidate, bodyInCandidate = evidence.BodyInCandidate,
                    storage, receivedUtf8Bytes = received?.Length, validatedUtf8Bytes = validated?.Length,
                    receivedSha256 = received == null
                        ? null
                        : Convert.ToHexString(SHA256.HashData(received)).ToLowerInvariant(),
                    validatedSha256 = validated == null
                        ? null
                        : Convert.ToHexString(SHA256.HashData(validated)).ToLowerInvariant(),
                    validatedTextIsReceived = same,
                    receivedText = storage == "saved"
                        ? evidence.ReceivedText
                        : null,
                    validatedText = storage == "saved" && same == false
                        ? evidence.ValidatedText
                        : null
                });

            var entry = Serialize(status);
            if (entry.Length > remaining)
                entry = Serialize("omitted-report-size-limit");

            return entry;
        }

        public string? TryWriteProgress(string watchId, string message)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(message);
            if (Guid.TryParseExact(watchId, "N", out _) == false)
                throw new ArgumentException(
                    "A progress log requires its watch identity.", nameof(watchId));

            string? temporary = null;

            try
            {
                var directory = Path.Combine(_root, "logs");

                foreach (var path in new[] { _root, directory })
                    if (Directory.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                        return null;

                Directory.CreateDirectory(directory);
                var target = Path.Combine(directory, "log-watch-" + watchId + ".txt");

                if (File.Exists(target) && (File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0)
                    return null;

                var bytes = Encoding.UTF8.GetBytes(message);
                if (bytes.Length > 8192)
                    return null;

                temporary = Path.Combine(directory, "log-watch-" + watchId + "-" + Guid.NewGuid().ToString("N") + ".tmp");
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    stream.Write(bytes);

                File.Move(temporary, target, true);

                return target;
            }
            catch (Exception error)
            {
                DiagnosticFailureReporter.Report("log-write", error);
                return null;
            }
            finally
            {
                if (temporary != null)
                {
                    try
                    {
                        File.Delete(temporary);
                    }
                    catch (Exception error)
                    {
                        DiagnosticFailureReporter.Report("log-cleanup", error);
                        // Only this failed write's owned temporary file may remain.
                    }
                }
            }
        }
    }
}
