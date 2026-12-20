using System;
using System.Threading.Tasks;
using Avalonia.Controls;

namespace GameStudio.App
{
    internal static class ProjectCloseDialog
    {
        public static Task<bool> ShowAsync(Window owner, string name)
        {
            ArgumentNullException.ThrowIfNull(owner);
            ArgumentNullException.ThrowIfNull(name);

            var yes = new Button { Content = StudioIcons.Label("Close game", StudioIcons.Clear) };
            ActionButtonStyle.Amber(yes);

            var dialog = new ConfirmationOverlay("ProjectCloseDialog", "Close game?",
                "Close “" + name + "”?\n\nWaiting activities will be cancelled. Your prompt draft will be kept."
                + "\n\nUnapplied updates will be lost. Any save in progress will finish first.",
                "Keep open", yes);

            return dialog.ShowOwnedAsync(owner);
        }
    }
}
