namespace GameStudio.App
{
    /// <summary>Exposes development options that control optional host facilities during testing.</summary>
    internal static class DevelopmentSwitches
    {
        // Single compile-time control point. Rebuild/restart after changes; no settings or runtime overrides.
        // False keeps the workspace loader up until every returning game has been prepared.
        public const bool RestoreGameTabsInBackground = false;
        // Trial: in-window overlay; false restores the retained third-column layout.
        public const bool OverlayRightPanels = true;
        // Retain supplementary controls while keeping the prompt upload row focused.
        public const bool SourceUploadVisible = false;
        public const bool ManualActivityVisible = false;
        // Retain the tag feature for a future revisit; hide it and omit tag persistence for now.
        public const bool GlobalAgentTagsEnabled = false;
        public const bool DisableWebViewsForTesting = false;
        public const bool RequireUsablePromptCandidates = true;
        // Temporary: suppress repeat-rejection notices while retaining validation and replay protection.
        public const bool SuppressIdenticalRejectedPatchFaults = true;
    }
}
