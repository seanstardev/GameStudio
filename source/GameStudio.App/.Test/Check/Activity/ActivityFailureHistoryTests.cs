using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.App
{
    internal static class ActivityFailureHistoryTests
    {
        public static void Run()
        {
            var model = new DiffActivityModel();
            var agent = new AgentDefinitionDto("agent", "Agent", "favicon", "https://example.invalid/", "", false, "", Array.Empty<string>());
            var request = "Change a scene. " + new string('x', 1000) + " Keep this final requirement.";
            model.BeginForAgent("one", "Agent", "Game", request, agent);
            var initial = model.Snapshot().Single();
            Check(initial.Task == request, "Activity data retains the complete request beyond the former 240-character preview");
            var firstError = "Patch rejected: first document.\n" + new string('x', 2000) + " end of full diagnostic · logs/log-first.txt";
            model.SetState("one", DiffImportPhaseEnum.Rejected, firstError);
            var first = model.Snapshot().Single();
            Check(initial.Failures.Count == 0 && first.Failures.Count == 1, "Failure snapshots do not mutate previously published activities");
            Check(first.Failures[0].Message.EndsWith("end of full diagnostic", StringComparison.Ordinal), "Failure history retains the full diagnostic beyond the activity summary limit");
            Check(first.Failures[0].LogPath == "logs/log-first.txt" && first.Failures[0].Message.Contains("logs/") == false,
                "Each failure separates its validated log reference from its message");
            Check(ActivityFeedback.Message("Legacy diagnostic · Logs/log-first.txt") == "Legacy diagnostic",
                "Previously recorded log references remain separate from copied fault text");
            model.SetState("one", DiffImportPhaseEnum.Rejected, firstError);
            var second = model.Snapshot().Single();
            Check(second.Failures.Count == 2 && second.Failures[0].Number == 2 && second.Failures[1].Number == 1
                && second.Failures[0].Id != second.Failures[1].Id, "Distinct failed attempts retain separate identities even when their messages match");
            Check(first.Failures.Count == 1, "Adding another failure preserves earlier immutable history snapshots");
            foreach (var phase in new[] { DiffImportPhaseEnum.Waiting, DiffImportPhaseEnum.Processing, DiffImportPhaseEnum.Canceled, DiffImportPhaseEnum.Waiting, DiffImportPhaseEnum.Succeeded })
            {
                model.SetState("one", phase, phase.ToString());
                Check(model.Snapshot().Single().Failures.Count == 2, "Failure history survives " + phase);
                Check(ReferenceEquals(model.Snapshot().Single().Agent, agent), "The exact agent/icon definition survives " + phase);
            }

            var copied = ActivityFeedback.CopyText(second, second.Failures[1]);
            Check(copied.Contains("Game") && copied.Contains("Agent") && copied.Contains("end of full diagnostic") && copied.Contains("logs/") == false,
                "Copying an older failure preserves context and full detail without its log path");
            var supplied = second.Failures.ToArray();
            var owned = new DiffActivityDto("copy", "Agent", "Game", "Task", "rejected", 1, null, firstError, null, supplied);
            supplied[0] = supplied[1];
            Check(owned.Failures[0].Id == second.Failures[0].Id, "Activity snapshots defensively copy supplied failure collections");

            try
            {
                ((IList<ActivityFailureDto>)owned.Failures).Clear();

                throw new InvalidOperationException(
                    "Published failure collections were mutable.");
            }
            catch (NotSupportedException)
            {
            }

            Check(model.Dismiss("one") && model.Snapshot().Count == 0, "Closing a terminal activity also releases its failure history");
            model.Begin("remove", "Agent", "Game", "Task");
            model.SetState("remove", DiffImportPhaseEnum.Rejected, "First");
            model.SetState("remove", DiffImportPhaseEnum.Rejected, "Second");
            var beforeRemoval = model.Snapshot().Single();
            Check(model.RemoveFailure("remove", beforeRemoval.Failures[0].Id), "One failure can be removed by its exact identity");
            var afterRemoval = model.Snapshot().Single();
            Check(afterRemoval.Phase == "rejected" && afterRemoval.FinishedAt == null && afterRemoval.Failures.Single().Number == 1
                && beforeRemoval.Failures.Count == 2, "Removing a failure preserves listening, remaining labels and previous snapshots");
            Check(model.RemoveFailure("remove", beforeRemoval.Failures[0].Id) == false, "A stale failure removal cannot remove another failure");
            model.RemoveFailure("remove", afterRemoval.Failures[0].Id);
            model.SetState("remove", DiffImportPhaseEnum.Rejected, "Third");
            Check(model.Snapshot().Single().Failures.Single().Number == 3, "Failure numbers are never reused after removing every earlier failure");
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
