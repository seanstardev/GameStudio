namespace GameStudio.App.NativeUiTests
{
    // Legacy harness entry point; the replaced tab/cap contract is tested as inset controls.
    internal static class PostingBusyChecks
    {
        public static void Run()
            => InsetPromptControlsChecks.Run(true);
    }
}
