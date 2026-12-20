using System;
using System.Text.RegularExpressions;
using GameStudio.Core.Response;

namespace GameStudio.Engine
{
    public sealed class PendingUpdateDto
    {
        public string Id { get; }
        public string Binding { get; }
        public string Body { get; }
        public string Provider { get; }
        public string Task { get; }
        public HistoryAgentDto? Agent { get; }
        public string Hash { get; }
        public string? OutgoingFormat { get; }
        public int? MaxProjectPartBytes { get; }
        public int? ProjectPartCount { get; }
        public ProjectUpload? Upload { get; }

        public PendingUpdateDto(string id, string binding, string body, string provider, string task, HistoryAgentDto? agent = null, string? outgoingFormat = null, int? maxProjectPartBytes = null, int? projectPartCount = null, ProjectUpload? upload = null)
        {
            if (id == null || Regex.IsMatch(id, "\\A[a-zA-Z0-9_-]{1,128}\\z") == false)
                throw new ArgumentException(
                    "A safe pending update ID is required.", nameof(id));

            Binding = binding
                ?? throw new ArgumentNullException(nameof(binding));

            Body = body
                ?? throw new ArgumentNullException(nameof(body));

            Provider = provider
                ?? throw new ArgumentNullException(nameof(provider));

            Task = task
                ?? throw new ArgumentNullException(nameof(task));

            if (body.Length == 0 || body.Length > 4194304 || binding.Length > 256 || provider.Length > 512 || task.Length > 32768)
                throw new ArgumentException(
                    "The pending update exceeds its content limits.");
            Id = id;
            Agent = agent;
            if (outgoingFormat != null)
                PatchFormat.Name(outgoingFormat);
            SourceUploadSize.Validate(maxProjectPartBytes);
            if (projectPartCount.HasValue && (projectPartCount.Value < 1 || projectPartCount.Value > 9999))
                throw new ArgumentOutOfRangeException(nameof(projectPartCount));
            MaxProjectPartBytes = maxProjectPartBytes;
            ProjectPartCount = projectPartCount;
            Upload = upload;
            OutgoingFormat = outgoingFormat;
            Hash = ContentIdentity.Hash(System.Text.Encoding.UTF8.GetBytes(PatchResponse.WithoutSummary(body).TrimEnd('\n'))).ToLowerInvariant();
        }
    }
}
