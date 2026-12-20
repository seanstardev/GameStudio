using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.App
{
    internal sealed record DiffActivityDto
    {
        public string DiffId { get; }
        public bool IsResource
            => DiffId.StartsWith("resource-", StringComparison.Ordinal);
        public string Provider { get; }
        public string ProjectName { get; }
        public string Task { get; }
        public string Phase { get; }
        public string? PendingBody { get; init; }
        public UpdatePreviewDto? Preview { get; init; }
        public bool CanApply { get; init; } = true;
        public long StartedAt { get; }
        public long? FinishedAt { get; }
        public string? Error { get; }
        public string? Notice { get; }
        public IReadOnlyList<ActivityFailureDto> Failures { get; }
        public AgentDefinitionDto? Agent { get; }
        public ActivityFeedbackContextDto? FeedbackContext { get; init; }
        public string? ErrorText
            => ActivityFeedback.Message(Error);

        public string? LogPath
            => ActivityFeedback.LogPath(Error);

        public string? CopyText
            => ActivityFeedback.CopyText(this);

        public DiffActivityDto(string diffId, string provider, string projectName, string task,
            string phase, long startedAt, long? finishedAt, string? error, string? notice = null)
            : this(diffId, provider, projectName, task, phase, startedAt, finishedAt, error, notice, InitialFailures(diffId, startedAt, error))
        {
        }

        public DiffActivityDto(string diffId, string provider, string projectName, string task,
            string phase, long startedAt, long? finishedAt, string? error, string? notice, IReadOnlyList<ActivityFailureDto> failures)
            : this(diffId, provider, projectName, task, phase, startedAt, finishedAt, error, notice, failures, null)
        {
        }

        public DiffActivityDto(string diffId, string provider, string projectName, string task,
            string phase, long startedAt, long? finishedAt, string? error, string? notice, IReadOnlyList<ActivityFailureDto> failures,
            AgentDefinitionDto? agent)
        {
            ArgumentNullException.ThrowIfNull(failures);
            if (failures.Any(failure => failure == null))
                throw new ArgumentException(
                    "Failures must not contain null entries.", nameof(failures));

            ArgumentException.ThrowIfNullOrWhiteSpace(diffId);
            ArgumentException.ThrowIfNullOrWhiteSpace(provider);
            ArgumentException.ThrowIfNullOrWhiteSpace(projectName);
            ArgumentNullException.ThrowIfNull(task);
            ArgumentException.ThrowIfNullOrWhiteSpace(phase);
            DiffId = diffId;
            Provider = provider;
            ProjectName = projectName;
            Task = task;
            Phase = phase;
            StartedAt = startedAt;
            FinishedAt = finishedAt;
            Error = error;
            Notice = notice;
            Failures = Array.AsReadOnly(failures.ToArray());
            Agent = agent;
        }
        private static IReadOnlyList<ActivityFailureDto> InitialFailures(string id, long time, string? error)
        {
            if (string.IsNullOrWhiteSpace(error))
                return Array.Empty<ActivityFailureDto>();

            return Array.AsReadOnly(new[]
            {
                new ActivityFailureDto(id + "-error", 1, time, error)
            });
        }
    }
}
