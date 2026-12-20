using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GameStudio.App
{
    /// <summary>Selects the message and evidence to display, copy or post for an activity.</summary>
    internal static class ActivityFeedback
    {
        public const string CorrectionRequest = "Correct the reported errors and return one complete patch in the selected format with the same routing markers. Follow the supplied inline/download instructions. Use the sources already supplied; ask for more only if essential to correct the patch.";

        private const string PreviousCorrectionRequest = "Correct the reported errors and return one complete patch using the supplied instructions and the same routing markers. Use the sources already supplied. Ask for additional sources only if required to produce a correct patch.";

        private static readonly Regex LogSuffix = new(
            @" · ([Ll]ogs/log-[A-Za-z0-9-]+\.txt)\z", RegexOptions.CultureInvariant);

        public static string? LogPath(string? error)
        {
            if (error == null)
                return null;

            var match = LogSuffix.Match(error);

            return match.Success
                ? match.Groups[1].Value
                : null;
        }

        public static string? Message(string? error)
        {
            if (error == null)
                return null;

            var message = LogSuffix.Replace(error, "").Replace(
                "Upload current source and ask the agent to correct the patch.",
                CorrectionRequest,
                StringComparison.Ordinal);

            message = message.Replace("Request the current document and copy its exact lines.",
                "Use the sources already supplied; ask for additional sources only if required.", StringComparison.Ordinal);

            message = message.Replace("Please correct the patch. If current source is needed, ask for it.",
                CorrectionRequest, StringComparison.Ordinal);

            // Upgrade only the known trailing footer, not identical text quoted in a diagnostic.
            if (message.EndsWith(PreviousCorrectionRequest, StringComparison.Ordinal))
                message = message[..^PreviousCorrectionRequest.Length] + CorrectionRequest;

            var lines = message.Split('\n');
            for (var index = 0; index < lines.Length; index++)
                lines[index] = Diagnostic(lines[index]);

            return string.Join("\n", lines);
        }

        private static string Diagnostic(string line)
        {
            if (line.StartsWith('{') == false)
                return line;

            try
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object || root.TryGetProperty("code", out _) == false)
                    return line;

                var result = new List<string>();
                Add("path", "Document");
                Add("block", "Block");
                Add("hunk", "Hunk");
                Add("section", "Section");
                Add("element", "Source-line element");
                Add("responseLine", "Response body line");
                Add("sourceLine", "Source line");
                Add("sourceEndLine", "Through source line");
                Add("column", "Column");
                Add("matches", "Exact matches");

                return result.Count == 0
                    ? line
                    : string.Join("\n", result);

                void Add(string name, string caption)
                {
                    if (root.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.String or JsonValueKind.Number)
                        result.Add(caption + ": " + value.ToString());
                }
            }
            catch (JsonException)
            {
                return line;
            }
        }

        public static string CopyText(DiffActivityDto activity, ActivityFailureDto failure)
        {
            ArgumentNullException.ThrowIfNull(activity);
            ArgumentNullException.ThrowIfNull(failure);

            return AgentText(activity, PostText(failure));
        }

        public static string PostText(ActivityFailureDto failure)
        {
            ArgumentNullException.ThrowIfNull(failure);

            var message = Message(failure.Message)
                ?? throw new InvalidOperationException("The activity failure has no diagnostic message.");

            return message.Contains(CorrectionRequest, StringComparison.Ordinal)
                ? message
                : message + "\n\n" + CorrectionRequest;
        }

        public static string? CopyText(DiffActivityDto activity)
        {
            ArgumentNullException.ThrowIfNull(activity);
            var message = Message(activity.Error);

            return message == null
                ? null
                : AgentText(activity, message);
        }

        private static string AgentText(DiffActivityDto activity, string message)
        {
            var request = message.Contains(CorrectionRequest, StringComparison.Ordinal)
                ? ""
                : "\n\n" + CorrectionRequest;

            var context = activity.FeedbackContext;
            var original = "";
            if (context?.Upload is { } upload)
            {
                var count = context.MaxProjectPartBytes.HasValue
                    ? context.ProjectPartCount
                    : null;

                original = $"Use the original upload {upload.Id} only. Read {upload.InstructionName} and {upload.SourceLabel(count)}.";
                if (upload.PrototypeExtension != null)
                    original += " Starting point: " + upload.PrototypeName + ".";
                if (upload.HasScreenshot)
                    original += " Snap: " + upload.ScreenshotName + ".";

                original += " Ignore earlier extractions. Check the inventory and patch the original document paths. "
                    + "If the matching source is unavailable, ask for it before patching.\n\n";
            }

            return $"Game Studio activity error for {activity.ProjectName} ({activity.Provider}).\n\n{original}{message}{request}";
        }
    }
}
