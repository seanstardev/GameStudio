using System;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using GameStudio.Engine;

namespace GameStudio.App
{
    internal static class PendingUpdateDiscardView
    {
        public static async Task<bool> ShowAsync(Control source, string game, PendingUpdateDto update)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(game);
            ArgumentNullException.ThrowIfNull(update);
            using var overlay = ReadOnlyDetailsView.Begin(source, "Discard pending update?", "PendingUpdateDiscard");
            if (overlay == null)
                return false;
            overlay.TitleIcon = StudioIcons.Bin;
            var confirmed = false;
            var content = new StackPanel { Spacing = 16 };
            content.Children.Add(new TextBlock { Text = game + " · " + update.Provider, FontWeight = FontWeight.SemiBold });
            content.Children.Add(new TextBlock { Text = update.Task, MaxLines = 4, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.Wrap });
            content.Children.Add(new TextBlock { Text = "This pending update will be discarded. Nothing from it has been applied to the game.", TextWrapping = TextWrapping.Wrap });
            var no = new Button { Content = StudioIcons.Label("Keep update", StudioIcons.LeftArrow), IsDefault = true, HorizontalAlignment = HorizontalAlignment.Stretch };
            var yes = new Button { Content = StudioIcons.Label("Discard update", StudioIcons.Bin), HorizontalAlignment = HorizontalAlignment.Stretch };
            ActionButtonStyle.Neutral(no);
            ActionButtonStyle.Danger(yes);
            AutomationProperties.SetAutomationId(no, "PendingUpdateDiscardNo");
            AutomationProperties.SetAutomationId(yes, "PendingUpdateDiscardYes");
            no.Click += (_, _) => overlay.Dispose();
            yes.Click += (_, _) => { confirmed = true; overlay.Dispose(); };
            overlay.CaptionContent = DialogLayout.Divider();
            overlay.FooterContent = DialogLayout.Decision(no, yes);
            await overlay.WaitForLoadingAsync();

            await overlay.PresentAsync(string.Empty, content);
            no.Focus();
            await overlay.Completion;

            return confirmed;
        }
    }
}
