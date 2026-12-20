using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using GameStudio.Engine;

namespace GameStudio.App
{
    internal static class SnapshotPreviewView
    {
        public static async Task<bool> ShowAsync(Control source, GameSnapshotDto snapshot, ProjectSnapshotStore store)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(snapshot);
            ArgumentNullException.ThrowIfNull(store);
            using var overlay = ReadOnlyDetailsView.Begin(source, "Snapshot", "SnapshotPreview");
            if (overlay == null)
                return false;
            overlay.TitleIcon = StudioIcons.Camera;
            overlay.UseAvailableHeight = true;
            var caption = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            caption.Children.Add(new TextBlock { Text = snapshot.TakenAtUtc.ToLocalTime().ToString("dd MMM yyyy, HH:mm:ss"), FontWeight = FontWeight.SemiBold });
            caption.Children.Add(new TextBlock { Text = "· " + PromptTimestampFormatter.Relative(snapshot.TakenAtUtc, DateTimeOffset.UtcNow), FontWeight = FontWeight.Normal, Foreground = Brushes.LightSlateGray });
            AutomationProperties.SetAutomationId(caption, "SnapshotTimestamp");
            overlay.CaptionContent = caption;
            var image = new SnapshotImageView(snapshot, store);
            var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSalmon, IsVisible = false };
            var content = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), RowSpacing = 12 };
            content.Children.Add(image);
            Grid.SetRow(error, 1);
            content.Children.Add(error);
            var deleted = false;
            var delete = new Button { Content = StudioIcons.Label("Delete snapshot", StudioIcons.Bin), IsEnabled = false, MinWidth = 132 };
            AutomationProperties.SetAutomationId(delete, "DeleteSnapshot");
            ActionButtonStyle.Danger(delete);
            if (snapshot.IsLatest)
                ToolTip.SetTip(delete, "The latest snapshot is used as the game preview and cannot be deleted. Take another snap to archive it first.");
            delete.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
            overlay.FooterContent = DialogLayout.Management(delete);

            image.LoadedEvt += problem =>
            {
                error.Text = problem;
                error.IsVisible = problem != null;
                delete.IsEnabled = snapshot.IsLatest == false && image.Sha256 != null;
            };

            delete.Click += async (_, _) =>
            {
                if (snapshot.IsLatest || image.Sha256 == null)
                    return;
                delete.IsEnabled = false;
                overlay.SetDismissalEnabled(false);

                try
                {
                    await store.DeleteAsync(snapshot, image.Sha256);
                    deleted = true;
                    overlay.Dispose();
                }
                catch (Exception problem)
                {
                    error.Text = problem.Message;
                    error.IsVisible = true;
                    delete.IsEnabled = true;
                    overlay.SetDismissalEnabled(true);
                }
            };

            await overlay.WaitForLoadingAsync();

            await overlay.PresentAsync("", content, scrollInformation: false);

            await overlay.Completion;

            return deleted;
        }
    }
}
