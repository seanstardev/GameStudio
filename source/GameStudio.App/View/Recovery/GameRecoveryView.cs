using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Presents workspace findings and lets the user review a game before deciding how to proceed.</summary>
    internal sealed class GameRecoveryView
    {
        private readonly GameRecoveryCoordinator _recovery;
        private readonly Func<string, Task> _resolved;
        private readonly StackPanel _body = new() { Spacing = 10 };
        private readonly GameDialogView _dialog;
        private readonly Button _continue;
        private string? _selected;
        private GameRecoveryDto? _review;
        private bool? _adopt;
        private string _message = "";

        public GameRecoveryView(GameRecoveryCoordinator recovery, Func<string, Task> resolved)
        {
            ArgumentNullException.ThrowIfNull(recovery);
            ArgumentNullException.ThrowIfNull(resolved);
            _recovery = recovery;
            _resolved = resolved;
            _dialog = new GameDialogView("Game recovery", _body, () => false, StudioIcons.GameRecovery) { CardWidth = 760 };
            _continue = new Button { Content = "Continue", HorizontalAlignment = HorizontalAlignment.Right };
            ActionButtonStyle.Blue(_continue);
            AutomationProperties.SetAutomationId(_continue, "RecoveryContinue");
            _continue.Click += (_, _) => _dialog.Complete();
            _dialog.SetFooter(_continue);
        }

        public async Task ShowAsync(Window owner, string? name)
        {
            Refresh();
            var shown = _dialog.ShowOwnedAsync(owner);
            if (name != null)
                await RunAsync(() => ReviewAsync(name));

            await shown;
        }

        public void Refresh()
        {
            if (_dialog.Busy)
                return;

            _body.Children.Clear();
            _body.Children.Add(Note("These games will stay closed until resolved. You can return here from the Game Studio menu."));
            if (_message.Length != 0)
                _body.Children.Add(Note(_message, true));

            foreach (var pair in _recovery.Snapshot().OrderByDescending(item => item.Key == _selected).ThenBy(item => item.Key))
            {
                var name = pair.Key;
                var selected = name == _selected;
                var panel = new StackPanel { Spacing = 10 };
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
                var heading = new StackPanel { Spacing = 3 };
                heading.Children.Add(Note(name, true));
                heading.Children.Add(Note(Reason(pair.Value)));
                row.Children.Add(heading);

                var button = selected
                    ? Command("Decide later", "Later", () => { Clear(); return Task.CompletedTask; })
                    : Command("Review", "Review-" + name, () => ReviewAsync(name));

                Grid.SetColumn(button, 1);
                row.Children.Add(button);
                panel.Children.Add(row);
                if (selected && _review != null)
                    Actions(panel, name, _review);

                _body.Children.Add(new Border
                {
                    Child = panel, Padding = new Thickness(14, 12), CornerRadius = new CornerRadius(8),
                    BorderThickness = new Thickness(1), BorderBrush = StudioTheme.Brush("#334C65")
                });
            }
        }

        private void Actions(StackPanel panel, string name, GameRecoveryDto review)
        {
            var actions = new WrapPanel();
            if (_adopt is bool adopt)
            {
                panel.Children.Add(Note(adopt
                    ? "Using the file on disk permanently clears active History, including Undo and Redo. Checkpoints and player saves stay in place. An HTML backup saves the game only, without History."
                    : review.CanCopy
                        ? "Restore the last save and replace the file on disk? Any changes in that file will be lost. Undo and Redo will be kept."
                        : "Restore game.html from the verified last save? Undo and Redo will be kept."));

                if (adopt || review.CanCopy)
                    actions.Children.Add(ExportButton(name, review, adopt));
                actions.Children.Add(Command("Back", "Back", () => { _adopt = null; return Task.CompletedTask; }));

                var confirm = Command(adopt
                    ? "Use file and clear History"
                    : "Confirm restore", "Confirm", async () =>
                {
                    Clear();
                    await _recovery.ResolveAsync(name, review, adopt);

                    await FinishAsync(name);
                });

                ActionButtonStyle.Danger(confirm);
                actions.Children.Add(confirm);
            }
            else
            {
                if (review.CanRestore)
                    panel.Children.Add(Note("Studio verified your last save from local History."));
                if (review.CanCopy)
                    actions.Children.Add(ExportButton(name, review, false));
                if (review.CanRestore)
                    actions.Children.Add(Command("Restore last save", "Restore", () => ConfirmAsync(false)));
                if (review.CanAdopt)
                    actions.Children.Add(Command("Use file on disk", "UseDisk", () => ConfirmAsync(true)));
                actions.Children.Add(Command("Try again", "Retry", () => ReviewAsync(name)));
            }
            panel.Children.Add(actions);
        }

        private Task ConfirmAsync(bool adopt)
        {
            _adopt = adopt;

            return Task.CompletedTask;
        }

        private Button ExportButton(string name, GameRecoveryDto review, bool local)
            => Command(local
                ? "Back up my last save…"
                : "Save a copy…", "Export", async () =>
            {
                var provider = _dialog.StorageProvider;

                var file = await provider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = local
                        ? "Back up my last save"
                        : "Save a copy of the file on disk",
                    SuggestedFileName = name + (local
                        ? " - last save.html"
                        : " - on disk.html"),
                    SuggestedStartLocation = await provider.TryGetWellKnownFolderAsync(WellKnownFolder.Desktop),
                    DefaultExtension = "html"
                });

                if (file == null)
                    return;

                var destination = file.TryGetLocalPath()
                    ?? throw new IOException("Choose a local file.");

                await Task.Run(() => review.Export(destination, local));
                _message = "Saved " + Path.GetFileName(destination) + ".";
            });

        private Button Command(string title, string id, Func<Task> action)
        {
            var button = new Button { Content = title, Margin = new Thickness(0, 3, 8, 3) };
            ActionButtonStyle.Regular(button);
            AutomationProperties.SetAutomationId(button, "Recovery" + id);
            button.Click += async (_, _) => await RunAsync(action);

            return button;
        }

        private async Task RunAsync(Func<Task> action)
        {
            if (_dialog.Busy)
                return;

            _dialog.Busy = true;
            _body.IsEnabled = false;
            _continue.IsEnabled = false;
            _message = "";

            try
            {
                await action();
            }
            catch (Exception error)
            {
                _message = error.Message;
            }
            finally
            {
                _dialog.Busy = false;
                _body.IsEnabled = true;
                _continue.IsEnabled = true;
                if (_recovery.Count == 0)
                    _dialog.Complete();
                else
                    Refresh();
            }
        }

        private async Task ReviewAsync(string name)
        {
            Clear();
            var result = await _recovery.ReviewAsync(name);
            if (result.Kind == GameRecoveryKindEnum.Healthy)
            {
                await FinishAsync(name);

                return;
            }

            _selected = name;
            _review = result;
        }

        private async Task FinishAsync(string name)
        {
            await _resolved(name);
            Clear();
        }

        private void Clear()
        {
            _selected = null;
            _review = null;
            _adopt = null;
        }

        private static TextBlock Note(string text, bool strong = false)
            => new()
            {
                Text = text, TextWrapping = TextWrapping.Wrap,
                FontWeight = strong
                    ? FontWeight.SemiBold
                    : FontWeight.Normal
            };

        private static string Reason(GameRecoveryKindEnum kind)
            => kind switch
            {
                GameRecoveryKindEnum.Changed => "The file on disk differs from your last save.",
                GameRecoveryKindEnum.Different => "The file belongs to a different game. Save a copy to import separately.",
                GameRecoveryKindEnum.Invalid => "Studio could not validate the game file.",
                GameRecoveryKindEnum.Missing => "game.html is missing.",
                GameRecoveryKindEnum.Unverified => "Studio could not verify local History. Recovery is unavailable.",
                _ => "Check your drive and sync status. Close other apps or File Explorer previews using this file, then try again."
            };
    }
}
