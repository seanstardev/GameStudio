using System;
using System.Text;

namespace GameStudio.App
{
    /// <summary>Builds the report shown for a failed activity, including any available correction.</summary>
    internal static class ActivityFaultReport
    {
        public static string Create(DiffActivityDto activity, ActivityFailureDto failure, long capturedAt)
            => CreateCore(activity, failure, capturedAt, null);

        public static string CreateWithCorrection(DiffActivityDto activity, ActivityFailureDto failure, long capturedAt, string correction)
        {
            ArgumentNullException.ThrowIfNull(correction);

            return CreateCore(activity, failure, capturedAt, correction);
        }

        private static string CreateCore(DiffActivityDto activity, ActivityFailureDto failure, long capturedAt, string? correction)
        {
            ArgumentNullException.ThrowIfNull(activity);
            ArgumentNullException.ThrowIfNull(failure);

            var finish = activity.FinishedAt
                ?? capturedAt;

            var elapsed = TimeSpan.FromMilliseconds(Math.Max(0, finish - activity.StartedAt));
            var report = new StringBuilder();
            report.AppendLine("Game Studio fault #" + failure.Number);
            report.AppendLine("Details captured: " + Time(capturedAt));
            report.AppendLine("Game: " + activity.ProjectName);
            report.AppendLine("Agent: " + activity.Provider);
            report.AppendLine("Activity phase at capture: " + activity.Phase);
            report.AppendLine("Started: " + Time(activity.StartedAt));
            if (activity.FinishedAt is { } ended)
                report.AppendLine("Finished: " + Time(ended));
            report.AppendLine("Elapsed at capture: " + (int)elapsed.TotalMinutes + ":" + elapsed.Seconds.ToString("00"));
            report.AppendLine("Fault occurred: " + Time(failure.OccurredAt));
            report.AppendLine();
            report.AppendLine("Fault");
            report.AppendLine(correction
                ?? failure.Message);
            report.AppendLine();
            report.AppendLine("Request");
            report.AppendLine(activity.Task);
            if (string.IsNullOrWhiteSpace(activity.Notice) == false)
            {
                report.AppendLine();
                report.AppendLine("Notice");
                report.AppendLine(activity.Notice);
            }
            report.AppendLine();
            report.AppendLine("Technical information");
            report.AppendLine("Activity ID: " + activity.DiffId);
            report.AppendLine("Fault ID: " + failure.Id);
            if (activity.Agent is { } agent)
                report.AppendLine("Agent ID: " + agent.Id);

            return report.ToString();
        }

        private static string Time(long milliseconds)
            => DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).ToString("O");
    }
}
