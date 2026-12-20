using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace GameStudio.App
{
    internal static class RejectedPatchEvidenceTests
    {
        public static async Task RunAsync(string root)
        {
            var workspace = Path.Combine(root, "rejected-patches");
            NativeProjectFixture.Directories(workspace);
            Directory.CreateDirectory(workspace);
            var log = new AppLog(workspace);
            var raw = "\uFEFFGAMESTUDIO_DIFF_BEGIN:fixture\r\n*** Begin Patch\r\n\t  café 👩🏽‍💻\r\n*** End Patch\r\nGAMESTUDIO_DIFF_END:fixture";
            var validated = "*** Begin Patch\n\t  café 👩🏽‍💻\n*** End Patch\n";
            var evidence = new RejectedPatchEvidenceDto("edit-hash", "source-hash", "clipboard", 1, 1, raw, validated);
            var path = log.TryWriteRejection("Unchanged full failure report.", "{\"issueCount\":1}", "watch", new[] { evidence }, "binding", "Copilot", "Game")!;
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            var saved = document.RootElement.GetProperty("patches")[0];
            Check(saved.GetProperty("receivedText").GetString() == raw && saved.GetProperty("validatedText").GetString() == validated,
                "Received and validated text round-trip exactly, including BOM, CRLF, tabs, Unicode and missing final newline");
            Check(saved.GetProperty("receivedSha256").GetString() == Hash(raw) && saved.GetProperty("validatedSha256").GetString() == Hash(validated),
                "Hashes identify exact retained text independently from semantic edit identity");
            Check(document.RootElement.GetProperty("report").GetString() == "Unchanged full failure report."
                && document.RootElement.GetProperty("decision").GetProperty("issueCount").GetInt32() == 1
                && log.ResolveLogPath("logs/" + Path.GetFileName(path)) == path,
                "Self-contained report retains structured provenance and its existing validated log path");
            var identical = new RejectedPatchEvidenceDto("same-edit", "source-hash", "page-dom", 2, 1, validated, validated);
            var samePath = log.TryWriteRejection("Same text", null, "watch", new[] { identical }, "binding", "Agent", "Game")!;
            using var sameDocument = JsonDocument.Parse(File.ReadAllBytes(samePath));
            var same = sameDocument.RootElement.GetProperty("patches")[0];
            Check(same.GetProperty("validatedTextIsReceived").GetBoolean() && same.GetProperty("validatedText").ValueKind == JsonValueKind.Null
                && same.GetProperty("receivedText").GetString() == validated, "Identical input is stored once with an explicit lossless alias");
            var large = new string('x', AppLog.RejectedTextMaximumBytes);
            var largeEvidence = new RejectedPatchEvidenceDto("large-edit", "source-hash", "download", 1, 1, large, large);
            var otherLarge = new RejectedPatchEvidenceDto("other-large-edit", "source-hash", "download", 2, 1, large, large);
            var limitedPath = log.TryWriteRejection("Limited", null, "watch", new[] { largeEvidence, otherLarge }, "binding", "Agent", "Game")!;
            using var limited = JsonDocument.Parse(File.ReadAllBytes(limitedPath));
            Check(limited.RootElement.GetProperty("patches")[0].GetProperty("storage").GetString() == "saved"
                && limited.RootElement.GetProperty("patches")[1].GetProperty("storage").GetString() == "omitted-report-size-limit"
                && new FileInfo(limitedPath).Length <= AppLog.RejectionReportMaximumBytes,
                "Eight-MiB report cap preserves complete first evidence and explicitly omits later oversized evidence");
            var oversized = new RejectedPatchEvidenceDto("oversized", "source-hash", "clipboard", 1, 1, large + "x", validated);
            var skippedPath = log.TryWriteRejection("Oversized", null, "watch", new[] { oversized }, "binding", "Agent", "Game")!;
            using var skipped = JsonDocument.Parse(File.ReadAllBytes(skippedPath));
            Check(skipped.RootElement.GetProperty("patches")[0].GetProperty("storage").GetString() == "omitted-text-size-limit"
                && skipped.RootElement.GetProperty("patches")[0].GetProperty("receivedText").ValueKind == JsonValueKind.Null,
                "Over-limit text is explicitly omitted, never silently truncated into a different patch");
            var malformed = new RejectedPatchEvidenceDto("unicode", "source-hash", "clipboard", 1, 1, "bad \uD800", validated);
            var malformedPath = log.TryWriteRejection("Malformed Unicode", null, "watch", new[] { malformed }, "binding", "Agent", "Game")!;
            using var malformedDocument = JsonDocument.Parse(File.ReadAllBytes(malformedPath));
            Check(malformedDocument.RootElement.GetProperty("patches")[0].GetProperty("storage").GetString() == "omitted-invalid-unicode",
                "Unencodable text is explicitly marked rather than silently replaced");
            for (var index = 0; index < 40; index++)
                Check(log.TryWriteRejection("Beyond trace budget " + index, null, "watch", new[] { identical }, "binding", "Agent", "Game") != null,
                    "Evidence is independent of the 32-detail trace allowance: " + index);

            var manyPath = log.TryWriteRejection("Many issues", null, "watch", Enumerable.Repeat(identical, 17).ToArray(), "binding", "Agent", "Game")!;
            using var many = JsonDocument.Parse(File.ReadAllBytes(manyPath));
            Check(many.RootElement.GetProperty("patches").GetArrayLength() == 16
                && many.RootElement.GetProperty("omittedPatchCount").GetInt32() == 1,
                "Excess evidence records are explicitly counted without losing the fault report or throwing");
            var blockedRoot = Path.Combine(root, "blocked-evidence");
            Directory.CreateDirectory(blockedRoot);
            File.WriteAllText(Path.Combine(blockedRoot, "logs"), "Not a directory");
            Check(new AppLog(blockedRoot).TryWriteRejection("Unavailable", null, "watch", new[] { evidence }, "binding", "Agent", "Game") == null,
                "Unavailable diagnostics fail without affecting validation or widening the write scope");
            var retainedRoot = Path.Combine(root, "evidence-retention");
            Directory.CreateDirectory(retainedRoot);
            var retentionLog = new AppLog(retainedRoot);
            var first = retentionLog.TryWriteRejection("Old report", null, "watch", new[] { evidence }, "binding", "Agent", "Game")!;
            File.SetLastWriteTimeUtc(first, DateTime.UtcNow.AddDays(-1));
            retentionLog.TryWrite("fixture", "Third log");
            var newest = retentionLog.TryWriteRejection("New report", null, "watch", new[] { identical }, "binding", "Agent", "Game")!;
            var retention = new LogRetention(retainedRoot, 2);
            await retention.StartupCompletion;

            await retention.StopAsync();
            Check(File.Exists(first) == false && File.Exists(newest), "Old report and all its patch texts expire together under existing file-count cleanup");
            var quotaRoot = Path.Combine(root, "evidence-byte-quota");
            Directory.CreateDirectory(quotaRoot);
            var quotaLog = new AppLog(quotaRoot);
            var largePath = quotaLog.TryWriteRejection("Large report", null, "watch", new[] { largeEvidence }, "binding", "Agent", "Game")!;
            var quota = new LogRetention(quotaRoot, 100, 32768);
            await quota.StartupCompletion;

            await quota.StopAsync();
            Check(File.Exists(largePath) == false && Directory.GetFiles(Path.Combine(quotaRoot, "logs"), "log-*.txt").Sum(file => new FileInfo(file).Length) <= 32768,
                "Evidence bytes participate in the existing total-byte retention limit");
        }

        private static string Hash(string text)
            => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
