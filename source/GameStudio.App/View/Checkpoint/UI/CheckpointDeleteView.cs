using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using GameStudio.Engine;

namespace GameStudio.App
{
    internal static class CheckpointDeleteView
    {
        internal static async Task<bool> ShowAsync(Control source, CheckpointInfoDto entry, bool permanently, string? failure = null, bool offer = false)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(entry);

            using var confirmation = ReadOnlyDetailsView.Begin(source, permanently
                ? "Delete checkpoint permanently?"
                : "Delete checkpoint?", "CheckpointDeleteConfirm");

            if (confirmation == null)
                return false;
            confirmation.TitleIcon = StudioIcons.Bin;
            var body = new StackPanel { Spacing = 18 };
            var question = new TextBlock { TextWrapping = TextWrapping.Wrap };
            question.Inlines!.Add(new Run("Delete checkpoint #" + entry.Number + " for "));
            question.Inlines.Add(new Run(entry.GameName) { FontWeight = FontWeight.Bold });
            question.Inlines.Add(new Run("?"));
            body.Children.Add(question);
            body.Children.Add(new TextBlock
            {
                Text = failure
                    ?? (permanently
                        ? "This permanently deletes its entire folder without using the Recycle Bin or Trash. This cannot be undone."
                        : "Its entire folder will move to the Recycle Bin or Trash. Your current game and other checkpoints are unaffected."),
                TextWrapping = TextWrapping.Wrap
            });

            var back = Button("Back", StudioIcons.LeftArrow);

            var yes = Button(permanently
                ? offer
                    ? "Delete permanently…"
                    : "Delete permanently"
                : OperatingSystem.IsWindows()
                    ? "Move to Recycle Bin"
                    : "Move to Trash", StudioIcons.Bin);

            ActionButtonStyle.Neutral(back);
            ActionButtonStyle.Danger(yes);
            back.IsDefault = true;
            back.IsCancel = true;
            AutomationProperties.SetAutomationId(back, "CheckpointDeleteBack");
            AutomationProperties.SetAutomationId(yes, offer
                ? "CheckpointDeleteOfferPermanent"
                : permanently
                    ? "CheckpointDeletePermanent"
                    : "CheckpointDeleteRecycle");

            var accepted = false;
            back.Click += (_, _) => confirmation.Dispose();
            yes.Click += (_, _) => { accepted = true; confirmation.Dispose(); };
            confirmation.CaptionContent = DialogLayout.Divider();
            confirmation.FooterContent = DialogLayout.Decision(back, yes);
            await confirmation.PresentAsync("", body);
            back.Focus();
            await confirmation.Completion;

            return accepted;
        }

        private static Button Button(string text, string icon)
        {
            var button = new Button { Content = StudioIcons.Label(text, icon, 15, 7), HorizontalAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(7) };
            ActionButtonStyle.Regular(button);

            return button;
        }
    }
}
