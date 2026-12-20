using System;
using System.Globalization;

namespace GameStudio.App
{
    /// <summary>Formats prompt times for the library and history views.</summary>
    internal static class PromptTimestampFormatter
    {
        public static string Format(DateTimeOffset? sentAtUtc, DateTimeOffset now)
        {
            if (sentAtUtc == null)
                return "Date unknown";

            var date = sentAtUtc.Value.ToLocalTime().ToString("dd MMM yyyy, HH:mm", CultureInfo.CurrentCulture);

            return date + " · " + Relative(sentAtUtc.Value, now);
        }

        public static string Relative(DateTimeOffset sentAtUtc, DateTimeOffset now)
        {
            var elapsed = now - sentAtUtc;
            var age = elapsed.Duration();
            if (age.TotalMinutes < 1)
                return "just now";

            int count;
            string unit;
            if (age.TotalHours < 1)
            {
                count = (int)age.TotalMinutes;
                unit = "minute";
            }
            else if (age.TotalDays < 1)
            {
                count = (int)age.TotalHours;
                unit = "hour";
            }
            else if (age.TotalDays < 7)
            {
                count = (int)age.TotalDays;
                unit = "day";
            }
            else if (age.TotalDays < 30)
            {
                count = (int)(age.TotalDays / 7);
                unit = "week";
            }
            else if (age.TotalDays < 365)
            {
                count = (int)(age.TotalDays / 30);
                unit = "month";
            }
            else
            {
                count = (int)(age.TotalDays / 365);
                unit = "year";
            }

            var plural = count == 1
                ? ""
                : "s";

            var description = count.ToString(CultureInfo.CurrentCulture) + " " + unit + plural;

            return elapsed < TimeSpan.Zero
                ? "in " + description
                : description + " ago";
        }
    }
}
