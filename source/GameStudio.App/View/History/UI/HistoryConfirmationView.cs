using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using GameStudio.Engine;

namespace GameStudio.App
{
    internal static class HistoryConfirmationView
    {
        private const int PreviewLimit = 3;

        internal static async Task<bool> ShowAsync(
            Control source,
            HistoryDirectionEnum direction,
            int count,
            IEnumerable<string> summaries)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(summaries);

            var action = direction == HistoryDirectionEnum.Undo
                ? "Undo"
                : "Redo";

            var title = action + " " + CountText.Format(count, "change", "changes") + "?";
            using var overlay = ReadOnlyDetailsView.Begin(source, title, "HistoryConfirmation");

            if (overlay == null)
                return false;

            var icon = direction == HistoryDirectionEnum.Undo
                ? StudioIcons.Undo
                : StudioIcons.Redo;

            overlay.TitleIcon = icon;

            overlay.CaptionContent = DialogLayout.Divider();
            var confirmed = false;
            var content = new StackPanel { Spacing = 12 };

            foreach (var summary in summaries.Take(PreviewLimit))
            {
                if (content.Children.Count > 0)
                    content.Children.Add(new Border { Height = 1, Background = StudioTheme.Brush("#334C65"), Opacity = 0.55 });

                content.Children.Add(new TextBlock
                {
                    Text = summary, TextWrapping = TextWrapping.Wrap, Foreground = StudioTheme.Brush("#DCE7F7"),
                    MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis
                });
            }

            var remaining = count - PreviewLimit;

            if (remaining > 0)
            {
                content.Children.Add(new TextBlock
                {
                    Text = "and " + CountText.Format(remaining, "other change", "other changes"),
                    Foreground = StudioTheme.Brush("#91ABC6")
                });
            }

            var confirm = new Button { Content = StudioIcons.Label(action, icon), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
            if (direction == HistoryDirectionEnum.Undo)
                ActionButtonStyle.Amber(confirm);
            else
                ActionButtonStyle.Blue(confirm);
            AutomationProperties.SetAutomationId(confirm, "HistoryConfirmationConfirm");
            AutomationProperties.SetName(confirm, action);
            confirm.Click += (_, _) => { confirmed = true; overlay.Dispose(); };
            var footer = new StackPanel { Spacing = 12 };

            footer.Children.Add(new TextBlock
            {
                Text = "The game will reload automatically.", FontSize = 12, Foreground = StudioTheme.Brush("#A9BED4"),
                HorizontalAlignment = HorizontalAlignment.Center
            });

            var back = ActionButtonStyle.CreateBack("HistoryConfirmationBack");
            back.Click += (_, _) => overlay.Dispose();
            footer.Children.Add(DialogLayout.Decision(back, confirm));
            overlay.FooterContent = footer;

            await overlay.WaitForLoadingAsync();

            await overlay.PresentAsync(string.Empty, content);

            await overlay.Completion;

            return confirmed;
        }
    }
}
