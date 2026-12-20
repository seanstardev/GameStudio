using System;

namespace GameStudio.Engine
{
    public sealed class CheckpointDeletionResultDto
    {
        public MutationOutcomeEnum Outcome { get; }
        public bool CanDeletePermanently { get; }
        public string Message { get; }

        internal CheckpointDeletionResultDto(MutationOutcomeEnum outcome, bool canDeletePermanently, string message)
        {
            Message = message
                ?? throw new ArgumentNullException(nameof(message));

            Outcome = outcome;
            CanDeletePermanently = canDeletePermanently;
        }
    }
}
