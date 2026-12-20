using System;

namespace GameStudio.Engine
{
    public sealed class RecordMutationException : Exception
    {
        public MutationOutcomeEnum Outcome { get; }
        public string Kind { get; }
        public string Key { get; }

        internal RecordMutationException(MutationOutcomeEnum outcome, string kind, string key, Exception inner)
            : base(MessageFor(outcome) + inner.Message, inner)
        {
            Outcome = outcome;

            Kind = kind
                ?? throw new ArgumentNullException(nameof(kind));

            Key = key
                ?? throw new ArgumentNullException(nameof(key));
        }

        private static string MessageFor(MutationOutcomeEnum outcome)
        {
            if (outcome == MutationOutcomeEnum.NotApplied)
                return "No private-record replacement was admitted. ";
            if (outcome == MutationOutcomeEnum.CommittedWithWarning)
                return "The private record committed, but cleanup failed. ";

            return "Read the private record's current state before retrying; the write outcome was not fully confirmed. ";
        }
    }
}
