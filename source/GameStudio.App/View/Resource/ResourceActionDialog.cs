using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using GameStudio.Engine;

namespace GameStudio.App
{
    internal static class ResourceActionDialog
    {
        internal static async Task<ResourcePreviewResultDto?> ShowOwnedAsync(Window owner, ResourcePreviewOutcomeEnum action,
            string name, IReadOnlyList<string> occupiedNames)
        {
            ArgumentNullException.ThrowIfNull(owner);
            ArgumentNullException.ThrowIfNull(name);
            ArgumentNullException.ThrowIfNull(occupiedNames);
            if (action is not (ResourcePreviewOutcomeEnum.RenameRequested or ResourcePreviewOutcomeEnum.DeleteRequested))
                throw new ArgumentOutOfRangeException(nameof(action));

            var deleting = action == ResourcePreviewOutcomeEnum.DeleteRequested;
            var occupied = occupiedNames.ToArray();

            var title = deleting
                ? "Delete resource?"
                : "Rename resource";

            var content = new StackPanel { Spacing = 14 };

            var titleIcon = deleting
                ? StudioIcons.Bin
                : StudioIcons.EditorChange;

            var dialog = new GameDialogView(title, content, () => false, titleIcon)
            {
                CardWidth = deleting
                    ? DialogLayout.DecisionWidth
                    : 480
            };

            AutomationProperties.SetAutomationId(dialog, "ResourceActionDialog");
            ResourcePreviewResultDto? result = null;

            content.Children.Add(new TextBlock { Text = deleting
                ? "Delete “" + name + "” and all its resource files?\n\nThis cannot be undone."
                : "Choose a new resource name.", TextWrapping = TextWrapping.Wrap });

            var input = new TextBox { Text = name, IsVisible = deleting == false };
            AutomationProperties.SetAutomationId(input, "ResourceRenameInput");
            content.Children.Add(input);
            var error = new TextBlock { Foreground = Brushes.Salmon, TextWrapping = TextWrapping.Wrap, IsVisible = false };
            content.Children.Add(error);


            var cancel = new Button { Content = deleting
                ? StudioIcons.Label("Keep resource", StudioIcons.LeftArrow)
                : StudioIcons.Label("Cancel", StudioIcons.Clear, 14, 6), IsCancel = true, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };

            var confirm = new Button { Content = deleting
                ? StudioIcons.Label("Delete resource", StudioIcons.Bin)
                : StudioIcons.Label("Rename resource", StudioIcons.Pencil), HorizontalAlignment = HorizontalAlignment.Stretch };

            cancel.IsDefault = deleting;
            confirm.IsDefault = deleting == false;
            if (deleting)
            {
                ActionButtonStyle.Neutral(cancel);
                ActionButtonStyle.Danger(confirm);
            }
            else
            {
                ActionButtonStyle.Neutral(cancel);
                ActionButtonStyle.Green(confirm);
            }
            AutomationProperties.SetAutomationId(cancel, "ResourceActionCancel");
            AutomationProperties.SetAutomationId(confirm, "ResourceActionConfirm");
            cancel.Click += (_, _) => dialog.Complete();

            confirm.Click += (_, _) =>
            {
                var proposed = input.Text
                    ?? "";

                if (deleting == false)
                {
                    try
                    {
                        ResourceLibraryStore.ValidateName(proposed);
                        if (occupied.Any(existing => existing.Equals(proposed, StringComparison.OrdinalIgnoreCase)))
                            throw new ArgumentException("That resource name is already used. Choose another name.");
                    }
                    catch (ArgumentException problem)
                    {
                        error.Text = problem.Message;
                        error.IsVisible = true;
                        input.Focus();
                        return;
                    }
                }

                result = new ResourcePreviewResultDto(action, deleting
                    ? null
                    : proposed);

                dialog.Complete();
            };

            dialog.SetFooter(deleting
                ? DialogLayout.Decision(cancel, confirm)
                : DialogLayout.Editor(cancel, confirm));

            dialog.Opened += (_, _) =>
            {
                if (deleting)
                    cancel.Focus();
                else
                {
                    input.Focus();
                    input.SelectAll();
                }
            };

            await dialog.ShowOwnedAsync(owner);

            return result;
        }
    }
}
