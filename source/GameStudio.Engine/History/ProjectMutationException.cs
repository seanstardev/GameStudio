using System;

namespace GameStudio.Engine
{
    public sealed class ProjectMutationException : Exception
    {
        public ProjectMutationResultDto Result { get; }

        internal ProjectMutationException(ProjectMutationResultDto result, Exception inner)
            : base(MessageFor(result) + inner.Message, inner)
        {
            Result = result
                ?? throw new ArgumentNullException(nameof(result));
        }

        private static string MessageFor(ProjectMutationResultDto result)
        {
            if (result == null)
                throw new ArgumentNullException(nameof(result));

            if (result.Outcome == MutationOutcomeEnum.NotApplied)
                return "No game replacement was admitted. ";
            if (result.Outcome == MutationOutcomeEnum.CommittedWithWarning)
                return "The change committed, but follow-up work failed. ";
            if (result.Outcome == MutationOutcomeEnum.PartiallyCommitted)
                return "The verified completed changes were retained; a later step was not admitted. ";

            return "Application was not fully confirmed. Check this game's history before retrying. ";
        }
    }
}
