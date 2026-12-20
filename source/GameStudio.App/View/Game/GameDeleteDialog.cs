using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;

namespace GameStudio.App
{
    /// <summary>Shows what will move to the Recycle Bin and requests confirmation before game deletion.</summary>
    internal static class GameDeleteDialog
    {
        internal static string TrashName
            => RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? "Recycle Bin"
                : "Trash";

        public static async Task ShowAsync(Window owner, ProjectDeletionInfoDto target, Func<IProgress<string>, Task> recycle, Func<IProgress<string>, Task> deletePermanently)
        {
            ArgumentNullException.ThrowIfNull(owner);
            ArgumentNullException.ThrowIfNull(target);
            ArgumentNullException.ThrowIfNull(recycle);
            ArgumentNullException.ThrowIfNull(deletePermanently);
            var trash = TrashName;

            var body = new StackPanel { Spacing = 16 };
            var question = new TextBlock { TextWrapping = TextWrapping.Wrap };
            question.Inlines!.Add(new Run("Move "));
            question.Inlines.Add(new Run(target.Name) { FontWeight = FontWeight.Bold });
            question.Inlines.Add(new Run(" to the " + trash + "?"));
            body.Children.Add(question);

            var contents = new List<string>();
            if (target.CheckpointCount > 0)
                contents.Add(target.CheckpointCount + (target.CheckpointCount == 1
                    ? " checkpoint"
                    : " checkpoints"));
            if (target.HasHistory)
                contents.Add("history");
            if (target.HasSavedProgress)
                contents.Add("saved progress");
            if (target.HasResources)
                contents.Add("local resources");
            if (target.HasPrompts)
                contents.Add("prompts");

            var included = contents.Count == 0
                ? ""
                : ", including " + (contents.Count == 1
                    ? contents[0]
                    : string.Join(", ", contents.GetRange(0, contents.Count - 1)) + " and " + contents[contents.Count - 1]);

            var effects = new TextBlock
            {
                Text = "The whole game folder will move" + included + "."
                    + "\n\nAny unsaved edits will be lost.",
                TextWrapping = TextWrapping.Wrap
            };

            body.Children.Add(effects);
            var phase = new TextBlock { Text = "Closing game…", HorizontalAlignment = HorizontalAlignment.Center };
            var progressUi = new StackPanel { Spacing = 12, IsVisible = false, Margin = new Thickness(0, 8) };
            progressUi.Children.Add(new OverlaySpinnerView { Width = 38, Height = 38, HorizontalAlignment = HorizontalAlignment.Center });
            progressUi.Children.Add(phase);
            progressUi.Children.Add(new ProgressBar { Height = 4, IsIndeterminate = true });
            AutomationProperties.SetAutomationId(progressUi, "DeleteGameProgress");
            body.Children.Add(progressUi);
            var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSalmon, IsVisible = false };
            AutomationProperties.SetAutomationId(error, "DeleteGameError");
            body.Children.Add(error);
            var back = ActionButtonStyle.CreateBack("DeleteGameNo");
            back.IsDefault = true;
            back.IsCancel = true;
            var yes = new Button { Content = StudioIcons.Label("Move to " + trash, StudioIcons.Bin) };
            var permanent = new Button { Content = StudioIcons.Label("Delete permanently…", StudioIcons.Bin), IsVisible = false };
            ActionButtonStyle.Danger(yes);
            ActionButtonStyle.Danger(permanent);
            AutomationProperties.SetAutomationId(yes, "DeleteGameYes");
            AutomationProperties.SetAutomationId(permanent, "DeleteGamePermanent");
            var actions = DialogLayout.Decision(back, yes, permanent);
            var dialog = new GameDialogView("Delete game?", body, () => false, StudioIcons.Bin) { CardWidth = DialogLayout.DecisionWidth };
            dialog.SetFooter(actions);
            AutomationProperties.SetAutomationId(dialog, "DeleteGameDialog");

            back.Click += (_, _) =>
            {
                if (dialog.Busy == false)
                    dialog.Complete();
            };

            var confirmingPermanent = false;
            yes.Click += async (_, _) => await RunDeletionAsync(false);

            permanent.Click += async (_, _) =>
            {
                if (dialog.Busy)
                    return;
                if (confirmingPermanent == false)
                {
                    confirmingPermanent = true;
                    effects.IsVisible = true;
                    question.Inlines!.Clear();
                    question.Inlines.Add(new Run("Permanently delete "));
                    question.Inlines.Add(new Run(target.Name) { FontWeight = FontWeight.Bold });
                    question.Inlines.Add(new Run("?"));

                    effects.Text = "This permanently deletes the remaining game folder" + included
                        + ". It will not go to the " + trash
                        + ".\n\nThis cannot be undone.";

                    permanent.Content = StudioIcons.Label("Delete permanently", StudioIcons.Bin);
                    error.IsVisible = false;
                    back.Focus();

                    return;
                }
                await RunDeletionAsync(true);
            };

            async Task RunDeletionAsync(bool permanently)
            {
                if (dialog.Busy)
                    return;
                dialog.Busy = true;
                actions.IsEnabled = false;
                progressUi.IsVisible = true;
                error.IsVisible = false;

                try
                {
                    await OverlayChrome.FlushAsync(dialog);

                    phase.Text = permanently
                        ? "Permanently deleting game…"
                        : "Closing game…";

                    var operation = permanently
                        ? deletePermanently
                        : recycle;

                    await operation(new Progress<string>(value => phase.Text = value));
                    dialog.Busy = false;
                    dialog.Complete();
                }
                catch (Exception failure)
                {
                    var log = owner.GetValue(PatchCodeView.LogProperty)
                        ?? Program.ErrorLog;

                    _ = log?.RecordErrorAsync("delete-game", failure, projectName: target.Name);
                    error.Text = failure.Message;
                    error.IsVisible = true;
                    yes.IsEnabled = false;
                    permanent.IsEnabled = permanently == false;
                    permanent.IsVisible = permanently == false && failure is GameRecycleFailedException;
                    if (permanent.IsVisible)
                    {
                        yes.IsVisible = false;
                        effects.IsVisible = false;
                        question.Inlines!.Clear();
                        question.Inlines.Add(new Run("Could not move "));
                        question.Inlines.Add(new Run(target.Name) { FontWeight = FontWeight.Bold });
                        question.Inlines.Add(new Run(" to the " + trash + "."));

                        error.Text += "\n\nKeep the remaining folder, or choose Delete permanently."
                            + " Permanent deletion cannot be undone.";
                    }
                }
                finally
                {
                    dialog.Busy = false;
                    actions.IsEnabled = true;
                    progressUi.IsVisible = false;
                }
            }

            dialog.Opened += (_, _) => back.Focus();
            await dialog.ShowOwnedAsync(owner);
        }
    }
}
