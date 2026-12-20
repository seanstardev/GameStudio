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
    /// <summary>Displays the player saves belonging to the selected game.</summary>
    internal static class UserSavesView
    {
        public static async Task ShowAsync(Window owner, ProjectSessionView project, Func<bool> busy)
        {
            ArgumentNullException.ThrowIfNull(owner);
            ArgumentNullException.ThrowIfNull(project);
            ArgumentNullException.ThrowIfNull(busy);
            var engine = project.Files.Engine;
            if (engine == null || project.Closing)
                return;

            var body = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 0 };
            var dialog = new GameDialogView("User saves", body, () => false, StudioIcons.User) { CardWidth = 1040, ScrollContent = false };
            var total = Note("");
            body.Children.Add(Row(StudioIcons.Title(project.Name, StudioIcons.Joystick, 16), total));
            var panel = new Grid { MaxHeight = 480, Margin = new Thickness(0, 16, 0, 0) };
            Grid.SetRow(panel, 1);
            body.Children.Add(panel);
            var error = Note("");
            error.Foreground = Brushes.LightSalmon;
            error.Margin = new Thickness(0, 12, 0, 0);
            error.IsVisible = false;
            Grid.SetRow(error, 2);
            body.Children.Add(error);
            var reset = ResetButton();
            ActionButtonStyle.DestructiveEntry(reset);
            var footer = DialogLayout.Management(Note("Only this game’s Studio saves are affected."), reset);
            footer.IsVisible = false;
            dialog.SetFooter(new Border
            {
                Child = footer, BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = StudioTheme.Brush("#334C65"),
                Padding = new Thickness(0, 16, 0, 0), [!Control.IsVisibleProperty] = footer[!Control.IsVisibleProperty]
            });
            IReadOnlyList<GameRecordDto> records = Array.Empty<GameRecordDto>();

            async Task LoadAsync()
            {
                footer.IsVisible = false;
                total.Text = "";
                panel.Children.Clear();
                panel.Children.Add(Note("Reading saves…"));

                try
                {
                    var saves = await engine.PrivateRecords.ListAsync("user");
                    records = saves.OrderByDescending(item => item.UpdatedAt).ToArray();
                    var sizes = new Dictionary<string, long>();
                    foreach (var record in records)
                    {
                        var info = await engine.Storage.InspectAsync("user/" + record.Key + ".json")
                            ?? throw new InvalidOperationException("Saves changed. Reopen User saves.");

                        sizes.Add(record.Key, info.Length);
                    }
                    panel.Children.Clear();
                    if (records.Count == 0)
                    {
                        var empty = new StackPanel { Spacing = 12, Margin = new Thickness(0, 48), HorizontalAlignment = HorizontalAlignment.Center };
                        var icon = StudioIcons.Create(StudioIcons.User, Brushes.LightSteelBlue, 36);
                        icon.HorizontalAlignment = HorizontalAlignment.Center;
                        empty.Children.Add(icon);
                        empty.Children.Add(new TextBlock { Text = "No saved progress", FontSize = 18, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
                        empty.Children.Add(Note("User saves will appear here when the game saves progress."));
                        panel.Children.Add(empty);

                        return;
                    }
                    total.Text = new UserSaveSummaryDto(records.Count, sizes.Values.Sum(), records[0].UpdatedAt).Total;
                    panel.Children.Add(Files(records, sizes));
                    footer.IsVisible = true;
                }
                catch (Exception failure)
                {
                    panel.Children.Clear();
                    panel.Children.Add(Note("Could not read saves. " + failure.Message));
                }
            }

            reset.Click += async (_, _) =>
            {
                if (dialog.Busy)
                    return;
                error.IsVisible = false;
                dialog.Busy = true;
                reset.IsEnabled = false;

                try
                {
                    if (await ConfirmAsync(dialog, project.Name, records.Count) == false)
                        return;
                    if (busy() || project.Files.Engine != engine)
                        throw new InvalidOperationException("Finish the current game operation before resetting progress.");

                    var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    project.HistoryCompletion = completion.Task;
                    project.HistoryBusy = true;
                    project.RefreshHistoryAdmission();

                    try { await project.Browser.ResetUserSavesAsync(engine, records); }
                    finally
                    {
                        project.HistoryBusy = false;
                        completion.TrySetResult(true);
                        project.RefreshHistoryAdmission();
                        project.RefreshSaves();
                    }

                    dialog.Busy = false;
                    dialog.Complete();
                }
                catch (Exception failure)
                {
                    error.Text = failure.Message;
                    error.IsVisible = true;
                    await LoadAsync();
                }
                finally
                {
                    dialog.Busy = false;
                    reset.IsEnabled = true;
                }
            };

            project.RefreshSaves();
            await LoadAsync();

            if (project.Closing == false && owner.IsVisible)
                await dialog.ShowOwnedAsync(owner);
        }

        private static Grid Files(IReadOnlyList<GameRecordDto> records, Dictionary<string, long> sizes)
        {
            var layout = new Grid { ColumnDefinitions = new ColumnDefinitions("42*,58*"), ColumnSpacing = 20, RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 12, MaxHeight = 460, MinHeight = 300 };
            layout.Children.Add(Heading("Save files"));
            var name = Heading("");
            var head = Row(name, StudioIcons.Label("Read-only", StudioIcons.Lock, 14, 5));
            Grid.SetColumn(head, 1);
            layout.Children.Add(head);
            var list = new StackPanel { Spacing = 8 };
            var scroll = new ScrollViewer { Content = list };
            Grid.SetRow(scroll, 1);
            layout.Children.Add(scroll);
            var preview = new Border { Background = StudioTheme.Brush("#09121D"), CornerRadius = new CornerRadius(8), Padding = new Thickness(12), ClipToBounds = true };
            Grid.SetColumn(preview, 1);
            Grid.SetRow(preview, 1);
            layout.Children.Add(preview);
            Button? selected = null;

            foreach (var record in records)
            {
                var filename = record.Key + ".json";
                var text = new StackPanel { Spacing = 6 };
                var file = Heading(filename);
                var title = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
                title.Children.Add(StudioIcons.Create(StudioIcons.HtmlFile, Brushes.LightSteelBlue));
                Grid.SetColumn(file, 1);
                title.Children.Add(file);
                text.Children.Add(Row(title, Note(CountText.Size(sizes[record.Key]))));
                text.Children.Add(Note(PromptTimestampFormatter.Format(record.UpdatedAt, DateTimeOffset.Now)));

                var button = new Button
                {
                    Content = text, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(12), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1)
                };

                ToolTip.SetTip(button, filename);
                list.Children.Add(button);

                void Select()
                {
                    if (selected == button)
                        return;
                    if (selected != null)
                    {
                        selected.ClearValue(Button.BackgroundProperty);
                        selected.ClearValue(Button.BorderBrushProperty);
                    }
                    selected = button;
                    button.Background = StudioTheme.Brush("#1B415A");
                    button.BorderBrush = StudioTheme.Brush("#42B6DB");
                    name.Text = filename;
                    ToolTip.SetTip(name, filename);
                    preview.Child = UserSaveJsonView.Create(record.PayloadJson);
                }

                button.Click += (_, _) => Select();
                if (selected == null)
                    Select();
            }

            return layout;
        }

        private static StudioCaptionView Heading(string text)
            => new() { Text = text, FontWeight = FontWeight.SemiBold, FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };

        private static StudioCaptionView Note(string text)
            => new() { Text = text, Foreground = Brushes.LightSteelBlue, TextWrapping = TextWrapping.Wrap, FontSize = 13, VerticalAlignment = VerticalAlignment.Center };

        private static Grid Row(Control left, Control right)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
            row.Children.Add(left);
            Grid.SetColumn(right, 1);
            row.Children.Add(right);

            return row;
        }

        private static Button ResetButton()
        {
            var button = new Button { Content = StudioIcons.Label("Reset progress and reload", StudioIcons.Bin) };
            ActionButtonStyle.Danger(button);
            AutomationProperties.SetAutomationId(button, "ResetUserSaves");

            return button;
        }

        private static async Task<bool> ConfirmAsync(Window owner, string game, int count)
        {
            var text = new StackPanel { Spacing = 14 };
            text.Children.Add(new TextBlock
            {
                Text = "Delete " + CountText.Format(count, "save file", "save files") + " for " + game + " and reload the game?",
                TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold
            });
            text.Children.Add(Note("Your game files, editor data and checkpoints will stay intact. This can’t be undone."));
            var dialog = new GameDialogView("Reset progress?", text, () => false, StudioIcons.Bin) { CardWidth = DialogLayout.DecisionWidth };
            var back = ActionButtonStyle.CreateBack("BackToUserSaves");
            var reset = ResetButton();
            var confirmed = false;
            back.Click += (_, _) => dialog.Complete();

            reset.Click += (_, _) =>
            {
                confirmed = true;
                dialog.Complete();
            };

            dialog.SetFooter(DialogLayout.Decision(back, reset));
            await dialog.ShowOwnedAsync(owner);

            return confirmed;
        }
    }
}
