using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Threading;

namespace GameStudio.App
{
    internal static class ApplicationCloseDialog
    {
        public static async Task<bool> ShowAsync(Window owner, int activeCount)
        {
            ArgumentNullException.ThrowIfNull(owner);
            if (activeCount < 1)
                throw new ArgumentOutOfRangeException(nameof(activeCount));

            // Finish the cancelled native close before showing its owned modal.
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            if (owner.WindowState == WindowState.Minimized)
            {
                var handle = owner.TryGetPlatformHandle();
                if (OperatingSystem.IsWindows() && handle != null)
                    ShowWindow(handle.Handle, 9);
                else
                    owner.WindowState = WindowState.Normal;
            }
            owner.Activate();

            var count = activeCount == 1
                ? "1 activity is still active across your open games."
                : activeCount + " activities are still active across your open games.";

            var yes = new Button { Content = StudioIcons.Label("Close app", StudioIcons.Clear) };
            Avalonia.Automation.AutomationProperties.SetName(yes, "Close app");
            ActionButtonStyle.Amber(yes);

            var dialog = new ConfirmationOverlay("ApplicationCloseDialog", "Close Game Studio?",
                count + "\n\nClosing cancels waiting activities and discards unsaved resources."
                + "\n\nUnapplied updates will be lost. Any save in progress will finish before closing.",
                "Keep open", yes);

            void OwnerActivated(object? sender, EventArgs args)
                => Dispatcher.UIThread.Post(dialog.Raise, DispatcherPriority.Background);

            owner.Activated += OwnerActivated;

            try
            {
                var completion = dialog.ShowOwnedAsync(owner);
                await Dispatcher.UIThread.InvokeAsync(dialog.Raise, DispatcherPriority.Background);

                return await completion;
            }
            finally
            {
                owner.Activated -= OwnerActivated;
            }
        }

        public static void BringToFront(Window owner)
        {
            ArgumentNullException.ThrowIfNull(owner);
            var dialog = owner.OwnedWindows.FirstOrDefault(window => AutomationProperties.GetAutomationId(window) == "ApplicationCloseDialog");
            dialog?.Activate();
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShowWindow(IntPtr window, int command);
    }
}
