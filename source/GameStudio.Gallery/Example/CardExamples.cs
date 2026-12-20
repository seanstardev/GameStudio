using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using GameStudio.App;
using GameStudio.Core.Response;
using GameStudio.Engine;
using static GameStudio.Gallery.ControlExamples;

namespace GameStudio.Gallery
{
    /// <summary>Models patch evidence, state transitions and missing historical metadata for review.</summary>
    internal static class CardExamples
    {
        private const string Patch = """
            *** Begin Patch
            *** Update File: host/main.js
            @@
            -const glow = 0.24;
            +const glow = 0.82;
             drawLights(glow);
            *** Add File: host/lantern.js
            +export const radius = 16;
            *** End Patch
            """;

        private const string Replacement = """
            host/main.js
            <<<<<<< SEARCH
            const glow = 0.24;
            =======
            const glow = 0.82;
            >>>>>>> REPLACE
            """;

        internal static DiffActivityDto Request(string phase, bool numbered = true)
        {
            var time = DateTimeOffset.UtcNow.AddMinutes(-4);
            var ended = phase is "failed" or "canceled" or "succeeded";
            var hasPatch = phase is "ready" or "blocked" or "applying" or "succeeded";

            var faults = phase switch
            {
                "rejected" => new[]
                {
                    new ActivityFailureDto("fault-2", 2, time.AddMinutes(3).ToUnixTimeMilliseconds(),
                        "Patch rejected: The search text in host/main.js did not match the current source.\n\n" + Replacement),
                    new ActivityFailureDto("fault-1", 1, time.AddMinutes(1).ToUnixTimeMilliseconds(),
                        "Missing closing marker in the second edit.")
                },
                "failed" when numbered => new[] { new ActivityFailureDto("fault-1", 1, time.AddMinutes(2).ToUnixTimeMilliseconds(), Problem) },
                _ => Array.Empty<ActivityFailureDto>()
            };

            var notice = phase switch
            {
                "blocked" => "Finish the earlier pending update before applying this one.",
                "ready" => "Ready to apply the lantern changes.",
                "canceled" => "Listening stopped.",
                _ => null
            };

            return new DiffActivityDto("diff-harbour", Agents[0].Name, Games[0], Brief, phase, time.ToUnixTimeMilliseconds(),
                ended
                    ? time.AddMinutes(2).ToUnixTimeMilliseconds()
                    : null,
                numbered
                    ? faults.FirstOrDefault()?.Message
                    : Problem, notice, faults, Agents[0])
            {
                PendingBody = hasPatch
                    ? Patch
                    : null,
                CanApply = phase == "ready"
            };
        }

        // MainWindowView composes this status body inline. Keep retry local to the example.
        internal static Task ResourceStatusAsync(Window owner, bool listening)
        {
            var status = listening
                ? "Waiting for the marked Resource reply. Review the agent's conversation and press Send if necessary."
                : "Listening stopped.";

            var content = new StackPanel { Spacing = 12 };
            content.Children.Add(new TextBlock { Text = "Create a harbour lighting plan.", TextWrapping = TextWrapping.Wrap });
            content.Children.Add(new TextBlock { Text = status, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSteelBlue });
            if (listening)
            {
                var retry = new Button { Content = StudioIcons.Label("Retry this delivery", StudioIcons.Refresh) };
                retry.Click += (_, _) => retry.IsEnabled = false;
                content.Children.Add(retry);
            }

            return ReadOnlyDetailsView.ShowAsync(owner, "Resource activity", Agents[0].Name, content, "ResourceStatus", titleIcon: StudioIcons.ResourceTiles);
        }

        internal static HistoryPreviewDto Change(string format, string state)
        {
            var date = new DateTimeOffset(2026, 12, 15, 9, 30, 0, TimeSpan.Zero);
            var data = format == "none";
            var legacy = format == "unknown";

            var source = format switch
            {
                "v4a" => Patch,
                "aider" => Replacement,
                "aider-explicit" => AiderExplicitSyntax.Header + "\n" + Replacement,
                "none" => """{"lanterns":3,"tide":"high"}""",
                _ => ""
            };

            var edits = data || legacy
                ? Array.Empty<AppliedEditDto>()
                : new[] { Fixture<AppliedEditDto>("update", "host/main.js", "Brighten the harbour reflection.", null) };

            var entry = Fixture<HistoryEntryDto>("change-1", "diff-harbour",
                data
                    ? "Record the lights along the quay."
                    : "Brighten the lanterns at high tide.",
                data
                    ? "data"
                    : "regular", "fingerprint", date, null,
                state == "Applied"
                    ? null
                    : date.AddHours(1),
                state == "Redone"
                    ? date.AddHours(2)
                    : null,
                state == "Undone"
                    ? HistoryStateEnum.Undone
                    : HistoryStateEnum.Applied, edits,
                data || legacy
                    ? null
                    : new HistoryAgentDto(Agents[0].Name, Agents[0].Id, Agents[0].Url, Agents[0].IconSource),
                format, null, 1L);

            return Fixture<HistoryPreviewDto>(entry, source);
        }
    }
}
