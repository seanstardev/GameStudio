using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace GameStudio.App
{
    /// <summary>Describes the outcome of reading a provider response.</summary>
    internal sealed record DiffReadStatusDto
    {
        public string Status { get; }
        public string Metadata { get; }
        public string Signature { get; }
        public IReadOnlyList<FailureReportDto> ErrorReports { get; }
        public IReadOnlyList<IgnoredDiffDownloadDto> IgnoredDownloads { get; }

        public DiffReadStatusDto(string status, string metadata, string signature, IEnumerable<FailureReportDto>? errorReports = null,
            IEnumerable<IgnoredDiffDownloadDto>? ignoredDownloads = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(status);
            ArgumentException.ThrowIfNullOrWhiteSpace(metadata);
            ArgumentException.ThrowIfNullOrWhiteSpace(signature);
            Status = status;
            Metadata = metadata;
            Signature = signature;

            ErrorReports = Array.AsReadOnly(errorReports?.ToArray()
                ?? Array.Empty<FailureReportDto>());

            IgnoredDownloads = Array.AsReadOnly(ignoredDownloads?.Take(16).ToArray()
                ?? Array.Empty<IgnoredDiffDownloadDto>());
        }

        public static DiffReadStatusDto FromReply(JsonElement reply, string? origin, DiffLinkReadDto? downloads = null,
            DateTimeOffset? snapshotStartedUtc = null, DateTimeOffset? snapshotFinishedUtc = null, int? downloadDocumentVersion = null, int? discoveryChunks = null, long? discoveryMilliseconds = null)
        {
            var status = reply.GetProperty("status").GetString();
            if (status is not ("waiting" or "scanning" or "partial" or "prose" or "invalid" or "oversize" or "candidate" or "lost"))
                status = "unknown";

            reply.TryGetProperty("scan", out var scan);
            reply.TryGetProperty("diagnostics", out var parse);

            var category = parse.ValueKind == JsonValueKind.Object && parse.TryGetProperty("parserMessage", out var message) && message.ValueKind == JsonValueKind.String
                ? message.GetString()
                : null;

            if (category is not ("Unexpected end" or "Unexpected token" or "Unexpected non-whitespace" or "Unterminated string"
                or "Bad control character" or "Bad escaped character" or "Expected property name" or "Expected double-quoted property name"
                or "Expected colon" or "Expected comma" or "Invalid JSON"))
                category = null;

            var incomplete = scan.ValueKind == JsonValueKind.Object && scan.TryGetProperty("incomplete", out var part) && part.ValueKind == JsonValueKind.True;

            if (status == "candidate" || downloads?.Candidates.Count > 0)
                status = "candidate";
            else if (downloads?.Pending == true)
                status = "scanning";
            else if (downloads?.Failures > 0 && Count(scan, "candidates") is null or 0)
                status = "download-unavailable";

            var metadata = JsonSerializer.Serialize(new
            {
                discoveryChunks, discoveryMilliseconds,
                downloadLinks = downloads?.Links, downloadCandidates = downloads?.Candidates.Count, downloadAttempts = downloads?.Attempts,
                downloadIgnored = downloads?.Ignored, downloadDocumentVersion, downloadProtocol = "exact-markers",
                downloadIgnoredIds = downloads?.IgnoredReports.Select(report => report.Id).ToArray(),
                downloadErrorIds = downloads?.ErrorReports.Select(error => error.Id).ToArray(),
                downloadFailures = downloads?.Failures, downloadPending = downloads?.Pending, downloadFailure = downloads?.Failure,
                downloadExact = Count(scan, "downloadExact"), downloadGeneric = Count(scan, "downloadGeneric"),
                downloadBaseline = Count(scan, "downloadBaseline"), downloadOmitted = Count(scan, "downloadOmitted"),
                downloadNewLinks = Count(scan, "downloadNewLinks"),
                status, origin, baselinePartial = reply.TryGetProperty("baselinePartial", out var partial) && partial.ValueKind == JsonValueKind.True,
                nodes = Count(scan, "nodes"), eligible = Count(scan, "eligible"), changed = Count(scan, "changed"),
                excluded = Count(scan, "excluded"), editable = Count(scan, "editable"),
                complete = Count(scan, "complete"), ignoredProse = Count(scan, "prose"), ignoredPrompt = Count(scan, "prompt"),
                malformed = Count(scan, "malformed"), incomplete,
                candidates = Count(scan, "candidates"), candidateCharacters = Count(scan, "candidateCharacters"),
                artifactContainers = Count(scan, "artifactContainers"),
                artifactChanged = Count(scan, "artifactChanged"),
                artifactBaseline = Count(scan, "artifactBaseline"),
                artifactNewResponses = Count(scan, "artifactNewResponses"),
                artifactChangedResponses = Count(scan, "artifactChangedResponses"),
                artifactUnchangedResponses = Count(scan, "artifactUnchangedResponses"),
                snapshotPhase = reply.TryGetProperty("snapshotPhase", out var snapshotPhase)
                    ? snapshotPhase.GetString()
                    : null,
                snapshotComplete = reply.TryGetProperty("baselineComplete", out var snapshotComplete) && snapshotComplete.ValueKind == JsonValueKind.True,
                snapshotCoverageComplete = reply.TryGetProperty("snapshotCoverageComplete", out var coverage) && coverage.ValueKind == JsonValueKind.True,
                snapshotNodes = Count(scan, "snapshotNodes"), snapshotSlices = Count(scan, "snapshotSlices"),
                snapshotStartedUtc, snapshotFinishedUtc,
                snapshotNodeYields = Count(scan, "snapshotNodeYields"), snapshotTimeYields = Count(scan, "snapshotTimeYields"),
                artifactIncomplete = Count(scan, "artifactIncomplete"),
                artifactMalformed = Count(scan, "artifactMalformed"),
                artifactWrongId = Count(scan, "artifactWrongId"),
                artifactUnsupported = Count(scan, "artifactUnsupported"),
                artifactPrompt = Count(scan, "artifactPrompt"),
                artifactCandidates = Count(scan, "artifactCandidates"),
                artifactExcluded = Count(scan, "artifactExcluded"),
                collapsedCodeTextNodes = Count(scan, "collapsedCodeTextNodes"),
                artifactOversize = Count(scan, "artifactOversize"),
                artifactOmitted = Count(scan, "artifactOmitted"),
                artifactCharacters = Count(scan, "artifactCharacters"),
                artifactNumericNodes = Count(scan, "artifactNumericNodes"),
                frames = Count(scan, "frames"), frameDocuments = Count(scan, "frameDocuments"),
                frameInaccessible = Count(scan, "frameInaccessible"), frameNotReady = Count(scan, "frameNotReady"),
                frameExcluded = Count(scan, "frameExcluded"), frameLimit = Count(scan, "frameLimit"),
                frameDepth = Count(scan, "frameDepth"), frameChanged = Count(scan, "frameChanged"),
                nativeFrameDocuments = Count(scan, "nativeFrameDocuments"), nativeFrameUnavailable = Count(scan, "nativeFrameUnavailable"),
                nativeFrameStale = Count(scan, "nativeFrameStale"), nativeFrameOmitted = Count(scan, "nativeFrameOmitted"),
                nativeFrameUnmatched = Count(scan, "nativeFrameUnmatched"), nativeFrameExcluded = Count(scan, "nativeFrameExcluded"),
                nativeFrameNotReady = Count(scan, "nativeFrameNotReady"), nativeFrameUnsupportedLinks = Count(scan, "nativeFrameUnsupportedLinks"),
                parseCategory = category, characters = Count(parse, "characters"), position = Count(parse, "position"),
                line = Count(parse, "line"), column = Count(parse, "column"), lineBreaks = Count(parse, "lineBreaks"),
                tokenCodePoint = Count(parse, "tokenCodePoint"), textNodes = Count(parse, "textNodes"), numericOnlyTextNodes = Count(parse, "numericOnlyTextNodes")
            });

            var signature = string.Join("|", downloads?.Links, downloads?.Attempts, downloads?.Failures, downloads?.Pending, downloads?.Failure, status, origin, Count(scan, "downloadExact"), Count(scan, "downloadGeneric"), Count(scan, "downloadBaseline"), Count(scan, "downloadOmitted"), Count(scan, "complete"), Count(scan, "prose"), incomplete,
                Count(scan, "artifactContainers"), Count(scan, "artifactChanged"), Count(scan, "artifactBaseline"),
                Count(scan, "artifactNewResponses"), Count(scan, "artifactChangedResponses"), Count(scan, "artifactUnchangedResponses"),
                Count(scan, "snapshotNodes"), Count(scan, "snapshotSlices"),
                Count(scan, "artifactIncomplete"), Count(scan, "artifactMalformed"), Count(scan, "artifactWrongId"),
                Count(scan, "artifactUnsupported"), Count(scan, "artifactPrompt"), Count(scan, "artifactCandidates"),
                Count(scan, "artifactExcluded"), Count(scan, "artifactOversize"), Count(scan, "artifactOmitted"),
                Count(scan, "artifactCharacters"), Count(scan, "artifactNumericNodes"), Count(scan, "collapsedCodeTextNodes"),
                Count(scan, "frames"), Count(scan, "frameDocuments"), Count(scan, "frameInaccessible"),
                Count(scan, "frameNotReady"), Count(scan, "frameExcluded"), Count(scan, "frameLimit"),
                Count(scan, "frameDepth"), Count(scan, "frameChanged"),
                Count(scan, "nativeFrameDocuments"), Count(scan, "nativeFrameUnavailable"),
                Count(scan, "nativeFrameStale"), Count(scan, "nativeFrameOmitted"),
                Count(scan, "nativeFrameUnmatched"), Count(scan, "nativeFrameExcluded"),
                Count(scan, "nativeFrameNotReady"), Count(scan, "nativeFrameUnsupportedLinks"),
                Count(scan, "candidates"), Count(scan, "candidateCharacters"), category, Count(parse, "characters"), Count(parse, "position"));

            return new DiffReadStatusDto(status, metadata, signature, downloads?.ErrorReports, downloads?.IgnoredReports);
        }

        private static long? Count(JsonElement source, string name)
        {
            if (source.ValueKind == JsonValueKind.Object && source.TryGetProperty(name, out var value)
                && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number))
                return Math.Clamp(number, 0, 1000000000);

            return null;
        }
    }
}
