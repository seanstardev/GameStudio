namespace GameStudio.App.NativeUiTests
{
    // Legacy harness entry point; the replaced tab/cap contract is tested as inset controls.
    internal static class PromptTabsChecks
    {
        public static void Run(bool styleOnly = false)
            => InsetPromptControlsChecks.Run(false);
    }
}
