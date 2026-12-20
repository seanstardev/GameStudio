using System;

namespace GameStudio.App
{
    internal sealed record ActivityActionRequestDto
    {
        public string ProjectId { get; }
        public string ActivityId { get; }
        public ActivityActionEnum Action { get; }
        public string? FailureId { get; }

        public ActivityActionRequestDto(string projectId, string activityId, ActivityActionEnum action, string? failureId = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(projectId);
            ArgumentNullException.ThrowIfNull(activityId);
            if (action is not (ActivityActionEnum.CancelAll or ActivityActionEnum.CheckPages))
                ArgumentException.ThrowIfNullOrWhiteSpace(activityId);
            if (Enum.IsDefined(action) == false)
                throw new ArgumentOutOfRangeException(nameof(action));
            if (action is ActivityActionEnum.PostError or ActivityActionEnum.RemoveFailure)
                ArgumentException.ThrowIfNullOrWhiteSpace(failureId);

            ProjectId = projectId;
            ActivityId = activityId;
            Action = action;
            FailureId = failureId;
        }
    }
}
