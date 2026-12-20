using System;

namespace GameStudio.Engine
{
    public sealed class WorkspaceMutationException : Exception
    {
        public WorkspaceMutationResultDto Result { get; }

        internal WorkspaceMutationException(WorkspaceMutationResultDto result, Exception inner)
            : base(MessageFor(result) + inner.Message, inner)
        {
            Result = result
                ?? throw new ArgumentNullException(nameof(result));
        }

        private static string MessageFor(WorkspaceMutationResultDto result)
        {
            if (result == null)
                throw new ArgumentNullException(nameof(result));

            return "Workspace operation: " + result.Outcome + ". ";
        }
    }
}
