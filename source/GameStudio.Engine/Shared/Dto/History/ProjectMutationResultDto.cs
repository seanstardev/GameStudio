using System;

namespace GameStudio.Engine
{
    public sealed class ProjectMutationResultDto
    {
        public MutationOutcomeEnum Outcome { get; }
        public int Completed { get; }
        public int Total { get; }
        public string? HistoryName { get; }

        internal ProjectMutationResultDto(MutationOutcomeEnum outcome, int completed, int total, string? historyName)
        {
            if (completed < 0 || total < completed)
                throw new ArgumentOutOfRangeException(nameof(completed));

            Outcome = outcome;
            Completed = completed;
            Total = total;
            HistoryName = historyName;
        }
    }
}
