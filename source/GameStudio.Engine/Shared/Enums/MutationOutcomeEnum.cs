namespace GameStudio.Engine
{
    public enum MutationOutcomeEnum
    {
        Committed,
        CommittedWithWarning,
        PartiallyCommitted,
        AlreadyReceived,
        Unchanged,
        NotApplied,
        RecoveryRequired
    }
}
