using System;
using System.Text.RegularExpressions;
using GameStudio.Core.Response;
using GameStudio.Engine;

namespace GameStudio.App
{
    internal sealed class ActivityFeedbackContextDto
    {
        public string ContentRoot { get; }
        public string RoutingId { get; }
        public string? OutgoingFormat { get; }
        public int? MaxProjectPartBytes { get; }
        public int? ProjectPartCount { get; }
        public ProjectUpload? Upload { get; }

        public ActivityFeedbackContextDto(string contentRoot, string routingId, string? outgoingFormat, int? maxProjectPartBytes = null, int? projectPartCount = null, ProjectUpload? upload = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(contentRoot);
            ArgumentNullException.ThrowIfNull(routingId);
            if (Regex.IsMatch(routingId, "\\A[a-zA-Z0-9_-]{1,96}\\z") == false)
                throw new ArgumentException(
                    "A valid original routing ID is required.", nameof(routingId));

            if (outgoingFormat != null)
                PatchFormat.Name(outgoingFormat);

            GameStudio.Engine.SourceUploadSize.Validate(maxProjectPartBytes);
            if (projectPartCount.HasValue && (projectPartCount.Value < 1 || projectPartCount.Value > 9999))
                throw new ArgumentOutOfRangeException(nameof(projectPartCount));
            MaxProjectPartBytes = maxProjectPartBytes;
            ProjectPartCount = projectPartCount;
            Upload = upload;
            ContentRoot = contentRoot;
            RoutingId = routingId;
            OutgoingFormat = outgoingFormat;
        }
    }
}
