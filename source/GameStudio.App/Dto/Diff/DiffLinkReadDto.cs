using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.App
{
    internal sealed record DiffLinkReadDto
    {
        public IReadOnlyList<string> Candidates { get; }
        public int Links { get; }
        public int Attempts { get; }
        public int Failures { get; }
        public bool Pending { get; }
        public int Ignored { get; }
        public string? Failure { get; }
        public IReadOnlyList<FailureReportDto> ErrorReports { get; }
        public IReadOnlyList<IgnoredDiffDownloadDto> IgnoredReports { get; }

        public DiffLinkReadDto(IEnumerable<string> candidates, int links, int attempts, int failures, bool pending, string? failure, int ignored = 0,
            IEnumerable<FailureReportDto>? errorReports = null, IEnumerable<IgnoredDiffDownloadDto>? ignoredReports = null)
        {
            ArgumentNullException.ThrowIfNull(candidates);
            Candidates = Array.AsReadOnly(candidates.ToArray());
            Links = links;
            Attempts = attempts;
            Failures = failures;
            Pending = pending;
            Failure = failure;
            Ignored = ignored;

            ErrorReports = Array.AsReadOnly(errorReports?.ToArray()
                ?? Array.Empty<FailureReportDto>());

            IgnoredReports = Array.AsReadOnly(ignoredReports?.Take(16).ToArray()
                ?? Array.Empty<IgnoredDiffDownloadDto>());
        }
    }
}
