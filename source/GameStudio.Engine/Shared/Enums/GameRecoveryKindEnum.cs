namespace GameStudio.Engine
{
    /// <summary>Distinguishes changed contents from unreadable, missing or unverifiable game files.</summary>
    public enum GameRecoveryKindEnum
    {
        Healthy, Changed, Different, Invalid, Missing, Unavailable, Unverified
    }
}
