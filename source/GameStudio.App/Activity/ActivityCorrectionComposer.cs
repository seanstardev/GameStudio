using System;
using System.Threading.Tasks;
using GameStudio.Core.Response;

namespace GameStudio.App
{
    /// <summary>Composes a follow-up request from a rejected response and its diagnostic context.</summary>
    internal static class ActivityCorrectionComposer
    {
        public static Task<string> ComposeAsync(DiffActivityDto activity, ActivityFailureDto failure)
        {
            ArgumentNullException.ThrowIfNull(activity);
            ArgumentNullException.ThrowIfNull(failure);

            return Task.Run(() =>
            {
                if (activity.IsResource)
                    return ActivityFeedback.Message(failure.Message)
                        ?? throw new InvalidOperationException(
                            "The resource failure has no diagnostic message.");

                var correction = ActivityFeedback.CopyText(activity, failure);
                var context = activity.FeedbackContext;
                if (context?.OutgoingFormat == null)
                    return correction + "\n\nThe original requested patch format was not recorded for this activity. Follow the format instructions supplied with the original request; do not infer a new format from current settings.";

                var syntax = PatchFormat.Syntax(context.OutgoingFormat, path => StudioRuntime.ReadText(context.ContentRoot, path));
                if (string.IsNullOrWhiteSpace(syntax)
                    || syntax.Contains("GAMESTUDIO_DIFF_BEGIN:{{DIFF_ID}}", StringComparison.Ordinal) == false
                    || syntax.Contains("GAMESTUDIO_DIFF_END:{{DIFF_ID}}", StringComparison.Ordinal) == false)
                    throw new InvalidOperationException(
                        "The selected patch instructions are incomplete. Nothing was copied or posted.");

                return correction + "\n\nReturn the correction in " + PatchFormat.Name(context.OutgoingFormat)
                    + ". The following format instructions use this activity's original routing markers.\n\n"
                    + syntax.Replace("{{DIFF_ID}}", context.RoutingId, StringComparison.Ordinal);
            });
        }
    }
}
