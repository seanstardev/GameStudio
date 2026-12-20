namespace GameStudio.App.NativeUiTests
{
    // Legacy harness entry point; the replaced tab/cap contract is tested as inset controls.
    internal static class PromptUploadCapChecks
    {
        public static void Run()
            => InsetPromptControlsChecks.Run(false);
    }
}
