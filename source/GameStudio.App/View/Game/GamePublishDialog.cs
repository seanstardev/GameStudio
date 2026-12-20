using System;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;

namespace GameStudio.App
{
    internal static class GamePublishDialog
    {
        public static async Task<IStorageFile?> ShowAsync(IStorageProvider provider, string gameName, string? folder)
        {
            ArgumentNullException.ThrowIfNull(provider);
            NativeWorkspaceAdapter.ValidateName(gameName);
            if (provider.CanSave == false)
                throw new InvalidOperationException(
                    "The system Save dialog is unavailable.");

            var remembered = folder == null
                ? null
                : await provider.TryGetFolderFromPathAsync(folder);

            using var start = remembered
                ?? await provider.TryGetWellKnownFolderAsync(WellKnownFolder.Desktop);

            return await provider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Publish " + gameName,
                SuggestedFileName = gameName + ".html",
                DefaultExtension = "html",
                SuggestedStartLocation = start,
                ShowOverwritePrompt = true,
                FileTypeChoices = new[]
                {
                    new FilePickerFileType("HTML game")
                    {
                        Patterns = new[]
                        {
                            "*.html", "*.htm"
                        }
                    }
                }
            });
        }
    }
}
