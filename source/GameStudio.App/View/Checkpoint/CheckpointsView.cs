using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Coordinates checkpoint selection, preview and restoration in the Studio window.</summary>
    internal sealed class CheckpointsView : IAsyncDisposable
    {
        private readonly ProjectSessionView _project;
        private readonly StudioContent _content;
        private readonly Func<bool> _hasWork;
        private readonly ReadOnlyDetailsView _overlay;
        private readonly StackPanel _cards = new() { Spacing = 10 };
        private readonly Grid _detail = new() { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 14 };
        private readonly Grid _detailHost = new();
        private readonly Grid _footerActions = new();
        private readonly TextBlock _notice = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSalmon, FontSize = 12, IsVisible = false };
        private readonly Button _create = new() { Content = StudioIcons.Label("New checkpoint", StudioIcons.Checkpoint), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Height = ActionButtonStyle.RegularHeight };
        private readonly List<Bitmap> _images = new();
        private readonly List<Button> _deleteButtons = new();
        private readonly Dictionary<string, byte[]> _screenImages = new(StringComparer.Ordinal);
        private CheckpointTransitionView? _screenTransition;
        private CancellationTokenSource? _playLifetime;
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
        private CheckpointStore _store;
        private IReadOnlyList<CheckpointInfoDto> _entries = Array.Empty<CheckpointInfoDto>();
        private BrowserView? _browser;
        private ResourcePreviewContent? _preview;
        private Border? _previewProgress;
        private Bitmap? _transitionImage;
        private Border? _operationProgress;
        private string? _selected;
        private string? _createdGame;
        private bool _unchanged;
        private bool _busy;
        private bool _creating;
        private bool _closed;
        private long _selection;
        private Bitmap? _detailImage;
        private byte[]? _capture;
        private string _captureIdentity = "";

        private CheckpointsView(ProjectSessionView project, StudioContent content, Func<bool> hasWork, ReadOnlyDetailsView overlay)
        {
            _project = project
                ?? throw new ArgumentNullException(nameof(project));

            _content = content
                ?? throw new ArgumentNullException(nameof(content));

            _hasWork = hasWork
                ?? throw new ArgumentNullException(nameof(hasWork));

            _overlay = overlay
                ?? throw new ArgumentNullException(nameof(overlay));

            _store = new CheckpointStore(Path.GetDirectoryName(project.Files.ActiveGamePath)!);
            _detailHost.Children.Add(_detail);

            _notice.PropertyChanged += (_, args) =>
            {
                if (args.Property == TextBlock.TextProperty)
                    _notice.IsVisible = string.IsNullOrEmpty(_notice.Text) == false;
            };

            _create.Click += async (_, _) => await BeginCreateAsync();
            ActionButtonStyle.Blue(_create);
            AutomationProperties.SetAutomationId(_create, "NewCheckpoint");
            _timer.Tick += (_, _) => Availability();
        }

        internal static async Task<string?> ShowAsync(Control source, ProjectSessionView project, StudioContent content, Func<bool> hasWork)
        {
            using var overlay = ReadOnlyDetailsView.Begin(source, "Checkpoints", "Checkpoints");
            if (overlay == null)
                return null;
            overlay.TitleIcon = StudioIcons.Checkpoint;
            overlay.UseAvailableHeight = true;
            overlay.StackingWidth = 700;
            overlay.StackedRows = "0.65*,1.35*";
            await using var view = new CheckpointsView(project, content, hasWork, overlay);
            await overlay.WaitForLoadingAsync();

            await view.RefreshAsync();
            var list = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), RowSpacing = 12 };
            var heading = new StackPanel { Spacing = 5 };
            heading.Children.Add(new TextBlock { Text = "Saved milestones", FontSize = 17, FontWeight = FontWeight.SemiBold });
            heading.Children.Add(new TextBlock { Text = "Browse, play and return to a stable version.", Foreground = Brushes.LightSlateGray, FontSize = 12, TextWrapping = TextWrapping.Wrap });
            heading.Children.Add(view._notice);
            list.Children.Add(heading);
            var divider = Divider();
            Grid.SetRow(divider, 1);
            list.Children.Add(divider);
            var scroller = new ScrollViewer { Content = view._cards, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            Grid.SetRow(scroller, 2);
            list.Children.Add(scroller);
            var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("0.7*,1.3*"), RowDefinitions = new RowDefinitions("1,Auto"), ColumnSpacing = 24, RowSpacing = 10 };
            footer.Children.Add(Divider());
            var detailDivider = Divider();
            Grid.SetColumn(detailDivider, 1);
            footer.Children.Add(detailDivider);
            view._footerActions.VerticalAlignment = VerticalAlignment.Bottom;
            Grid.SetRow(view._create, 1);
            footer.Children.Add(view._create);
            Grid.SetRow(view._footerActions, 1);
            Grid.SetColumn(view._footerActions, 1);
            footer.Children.Add(view._footerActions);
            overlay.FooterContent = footer;

            overlay.InformationHeader = new Border
            {
                MinHeight = ActionButtonStyle.RegularHeight,
                Child = new TextBlock
                {
                    Text = "A checkpoint preserves the game and its saved state. Preview play is read-only.",
                    VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.LightSlateGray,
                    FontSize = 12, TextWrapping = TextWrapping.Wrap
                }
            };

            await overlay.PresentAsync("", list, view._detailHost, scrollInformation: false);
            view._timer.Start();
            if (view._entries.Count > 0)
                await view.SelectAsync(view._entries[0]);
            else
                view.Empty();

            await overlay.Completion;

            return view._createdGame;
        }

        private async Task RefreshAsync()
        {
            _store = new CheckpointStore(Path.GetDirectoryName(_project.Files.ActiveGamePath)!);
            var result = await Task.Run(() => (Entries: _store.List(), CanCreate: _store.CanCreate()));
            _entries = result.Entries;
            _unchanged = result.CanCreate == false;
            _cards.Children.Clear();
            _deleteButtons.Clear();
            foreach (var image in _images)
                image.Dispose();
            _images.Clear();
            foreach (var entry in _entries)
            {
                byte[]? bytes = null;

                try { bytes = await Task.Run(() => _store.ReadPreview(entry.Folder)); }
                catch (Exception error) { Report(error); }
                Bitmap? image = null;
                if (bytes != null)
                {
                    try
                    {
                        image = Bitmap.DecodeToWidth(new MemoryStream(bytes, false), 208);
                        _images.Add(image);
                    }
                    catch (Exception error) { Report(error); }
                }

                var picture = new Border
                {
                    Width = 104, Height = 70, CornerRadius = new CornerRadius(7), ClipToBounds = true,
                    Background = StudioTheme.Brush("#0B1625"), Child = image == null
                        ? StudioIcons.Create(StudioIcons.Joystick, Brushes.LightSteelBlue, 30)
                        : new Image { Source = image, Stretch = Stretch.UniformToFill }
                };

                var text = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
                text.Children.Add(new TextBlock { Text = "Checkpoint #" + entry.Number + " · " + entry.GameName, FontWeight = FontWeight.SemiBold, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis });
                var stage = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
                stage.Children.Add(StagePill(entry.Tag, 13));
                var date = new StudioCaptionView { Text = entry.CreatedAt.ToLocalTime().ToString("dd MMM, HH:mm"), FontSize = 11, Foreground = Brushes.LightSlateGray, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
                Grid.SetColumn(date, 1);
                stage.Children.Add(date);
                text.Children.Add(stage);
                text.Children.Add(new TextBlock { Text = "Game " + Size(entry.GameBytes), Foreground = Brushes.LightSteelBlue, FontSize = 13, FontWeight = FontWeight.SemiBold });
                text.Children.Add(new TextBlock { Text = "Total " + Size(entry.Bytes) + " · " + CountText.Format(entry.HistoryCount, "diff", "diffs"), Foreground = Brushes.LightSlateGray, FontSize = 11 });
                var body = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 12 };
                body.Children.Add(picture);
                Grid.SetColumn(text, 1);
                body.Children.Add(text);
                var button = StudioTabHeaderView.SelectButton(body);
                button.Padding = new Thickness(10);
                button.CornerRadius = new CornerRadius(10);
                button.HorizontalAlignment = HorizontalAlignment.Stretch;
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.BorderThickness = new Thickness(1);
                button.Tag = entry.Folder;
                button.SizeChanged += (_, _) => picture.IsVisible = button.Bounds.Width >= 310;
                button.Click += async (_, _) => await SelectAsync(entry);
                AutomationProperties.SetAutomationId(button, "Checkpoint-" + entry.Number);
                AutomationProperties.SetName(button, "Checkpoint #" + entry.Number + ", " + entry.Tag + ", " + entry.Description);

                var remove = new Button { Content = StudioIcons.Create(StudioIcons.Bin, Brushes.White, 24) };
                ActionButtonStyle.DangerIcon(remove);
                ToolTip.SetTip(remove, "Delete checkpoint #" + entry.Number);
                ToolTip.SetShowOnDisabled(remove, true);
                AutomationProperties.SetAutomationId(remove, "DeleteCheckpoint-" + entry.Number);
                AutomationProperties.SetName(remove, "Delete checkpoint #" + entry.Number);
                remove.Click += async (_, _) => await DeleteAsync(entry);
                _deleteButtons.Add(remove);
                var card = StudioLayout.ManagementRow(button, remove);
                _cards.Children.Add(card);
            }
            if (_entries.Count == 0)
                _cards.Children.Add(new TextBlock { Text = "No checkpoints yet.", Foreground = Brushes.LightSlateGray, Margin = new Thickness(4, 12) });
            Availability();
        }

        private void Availability()
        {
            var reason = _busy
                ? "A checkpoint operation is running."
                : _hasWork()
                    ? "Finish or cancel this game's running and pending activities first."
                : _unchanged
                    ? "The game and saved state are identical to the latest checkpoint."
                : "Save a milestone with a description and an Alpha, Beta or Release tag.";

            _create.IsEnabled = _busy == false && _creating == false && _hasWork() == false && _unchanged == false;
            ToolTip.SetShowOnDisabled(_create, true);
            ToolTip.SetTip(_create, reason);
            foreach (var button in _deleteButtons)
                button.IsEnabled = _busy == false && _creating == false && _hasWork() == false;
        }

        private void Empty()
        {
            _detail.Children.Clear();
            _footerActions.Children.Clear();
            var content = new StackPanel { Spacing = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 390 };
            content.Children.Add(StudioIcons.Create(StudioIcons.Checkpoint, StudioTheme.Brush("#79CFF0"), 64));
            content.Children.Add(new TextBlock { Text = "Give your progress a milestone", FontSize = 24, FontWeight = FontWeight.SemiBold, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap });
            content.Children.Add(new TextBlock { Text = "Keep a stable version you can browse, play and restore later. Your next stretch of changes starts with a clean history.", Foreground = Brushes.LightSlateGray, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap });
            Grid.SetRow(content, 1);
            _detail.Children.Add(content);
        }

        private async Task SelectAsync(CheckpointInfoDto entry)
        {
            try { await SelectCoreAsync(entry); }
            catch (Exception error) { Report(error); }
        }

        private async Task SelectCoreAsync(CheckpointInfoDto entry)
        {
            if (_busy || _creating || _closed)
                return;
            var version = ++_selection;
            _footerActions.Children.Clear();
            await StopPlayAsync();
            if (_closed || version != _selection)
                return;
            _selected = entry.Folder;
            _notice.Text = "";
            foreach (var button in _cards.GetVisualDescendants().OfType<Button>().Where(button => button.Tag is string))
            {
                var selected = (string?)button.Tag == _selected;

                button.Background = StudioTheme.Brush(selected
                    ? "#193D53"
                    : "#142337");

                button.BorderBrush = StudioTheme.Brush(selected
                    ? "#79CFF0"
                    : "#334C65");

                button.Resources["ButtonBackgroundPointerOver"] = selected
                    ? button.Background
                    : StudioTheme.Brush("#20354B");

                button.Resources["ButtonBackgroundPressed"] = StudioTheme.Brush("#316689");
                button.Resources["ButtonBorderBrushPointerOver"] = button.BorderBrush;
                button.Resources["ButtonBorderBrushPressed"] = button.BorderBrush;
            }
            _detail.Children.Clear();
            var heading = new StackPanel { Spacing = 8 };
            var titleRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 16 };
            titleRow.Children.Add(new StudioCaptionView { Text = "Checkpoint #" + entry.Number, FontSize = 25, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            var identity = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            var gameName = new StudioCaptionView { Text = entry.GameName, FontSize = 14, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            identity.Children.Add(gameName);
            var stage = StagePill(entry.Tag);
            Grid.SetColumn(stage, 1);
            identity.Children.Add(stage);
            Grid.SetColumn(identity, 1);
            titleRow.Children.Add(identity);
            heading.Children.Add(titleRow);
            heading.Children.Add(new ScrollViewer
            {
                Content = new TextBlock { Text = entry.Description, TextWrapping = TextWrapping.Wrap, FontSize = 14, Foreground = Brushes.LightSteelBlue },
                MaxHeight = 100, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            });
            _detail.Children.Add(heading);
            var area = new Grid();
            var imageBytes = await Task.Run(() => _store.ReadPreview(entry.Folder));
            if (_closed || version != _selection)
                return;
            var image = await ScreenImageAsync(imageBytes);
            if (_closed || version != _selection)
            {
                image.Dispose();
                return;
            }
            _detailImage?.Dispose();
            _detailImage = image;
            var screenshot = CheckpointTransitionView.Screen(image);
            AutomationProperties.SetAutomationId(screenshot, "CheckpointScreenshot");
            area.Children.Add(screenshot);
            Grid.SetRow(area, 1);
            _detail.Children.Add(area);
            var footer = new StackPanel { Spacing = 10 };
            var info = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
            AutomationProperties.SetAutomationId(info, "CheckpointFacts");
            info.Children.Add(Metadata("Game size", Size(entry.GameBytes), true));
            info.Children.Add(Metadata("Checkpoint total", Size(entry.Bytes)));
            info.Children.Add(Metadata("Created", entry.CreatedAt.ToLocalTime().ToString("dd MMM yyyy\nHH:mm")));
            info.Children.Add(Metadata("Last modified", entry.ModifiedAt.ToLocalTime().ToString("dd MMM yyyy\nHH:mm")));
            info.Children.Add(Metadata("Total diffs", entry.HistoryCount.ToString()));
            ArrangeFacts(info);
            info.SizeChanged += (_, _) => ArrangeFacts(info);
            footer.Children.Add(info);
            var actions = _footerActions;
            actions.Children.Clear();
            var newGame = Button("New game from checkpoint", StudioIcons.CreateGame);
            ActionButtonStyle.Green(newGame);
            AutomationProperties.SetAutomationId(newGame, "NewGameFromCheckpoint");
            newGame.Click += async (_, _) => await CreateGameAsync(entry);
            var play = Button("Play read-only", StudioIcons.Play);
            var restore = Button("Restore checkpoint", StudioIcons.Undo);
            ActionButtonStyle.Blue(play);
            ActionButtonStyle.Amber(restore);
            AutomationProperties.SetAutomationId(play, "PlayCheckpoint");
            AutomationProperties.SetAutomationId(restore, "RestoreCheckpoint");

            play.Click += async (_, _) =>
            {
                try
                {
                    play.IsEnabled = false;
                    if (_browser == null)
                    {
                        await PlayAsync(entry, area, image);
                        if (_closed == false && version == _selection)
                            play.Content = StudioIcons.Label("Stop", StudioIcons.Stop);
                    }
                    else
                    {
                        await ReturnToScreenshotAsync(area, screenshot);
                        play.Content = StudioIcons.Label("Play read-only", StudioIcons.Play);
                    }
                }
                catch (OperationCanceledException) when (_closed || version != _selection)
                {
                }
                catch (Exception error)
                {
                    if (_closed || version != _selection)
                        return;
                    await StopPlayAsync();
                    if (_closed == false && version == _selection)
                    {
                        area.Children.Clear();
                        area.Children.Add(screenshot);
                        play.Content = StudioIcons.Label("Play read-only", StudioIcons.Play);
                        Report(error);
                    }
                }
                finally
                {
                    if (_closed == false && version == _selection)
                        play.IsEnabled = true;
                }
            };

            restore.Click += async (_, _) => await RestoreAsync(entry);
            actions.Children.Add(DialogLayout.Management(play, restore, newGame));
            Grid.SetRow(footer, 2);
            _detail.Children.Add(footer);
        }

        private async Task PlayAsync(CheckpointInfoDto entry, Grid area, Bitmap image)
        {
            var version = _selection;
            await StopPlayAsync();
            var lifetime = new CancellationTokenSource();
            _playLifetime = lifetime;

            var cancellation = lifetime.Token;
            var shell = Encoding.UTF8.GetString(await _content.ReadAsync());
            var document = await Task.Run(() => CheckpointPreviewDocument.Create(shell, _store, entry));

            if (_closed || version != _selection || _selected != entry.Folder)
                return;
            _preview = new ResourcePreviewContent(document);
            _browser = new BrowserView("checkpoint-preview") { MinHeight = 180, IsVisible = false };

            _browser.ConfigureResourcePreview(_preview);
            // Keep this child HWND outside the overlay until its first frame is ready.
            // It remains attached and full-sized, but the existing top-level clips its offscreen position.
            var previewBrowser = _browser;

            previewBrowser.RenderTransform = new TranslateTransform(
                (TopLevel.GetTopLevel(area)?.Bounds.Width
                    ?? area.Bounds.Width) + area.Bounds.Width, 0);

            var loading = new StackPanel { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center };
            loading.Children.Add(new OverlaySpinnerView { Width = 38, Height = 38, HorizontalAlignment = HorizontalAlignment.Center });

            loading.Children.Add(new TextBlock { Text = "Loading checkpoint…", Foreground = Brushes.LightSteelBlue });
            loading.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 4 });

            var progress = new Border
            {
                Child = loading, Padding = new Thickness(22), CornerRadius = new CornerRadius(12),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Background = StudioTheme.Brush("#112034"), BorderBrush = StudioTheme.Brush("#45627F"), BorderThickness = new Thickness(1)
            };

            _previewProgress = progress;
            AutomationProperties.SetAutomationId(progress, "CheckpointPreviewLoading");

            previewBrowser.DiagnosticErrorEvt += error =>
            {
                if (_closed == false && version == _selection)
                    Report(error);
            };

            previewBrowser.FailedEvt += message =>
            {
                if (_closed || version != _selection)
                    return;
                _notice.Text = message;

                _ = (_detail.GetValue(PatchCodeView.LogProperty)
                    ?? Program.ErrorLog)?.RecordAsync("checkpoint-preview", message, projectName: _project.Name);
            };

            area.Children.Insert(0, previewBrowser);
            area.Children.Add(progress);
            previewBrowser.IsVisible = true;
            previewBrowser.Navigate(_preview.DocumentUri);
            await previewBrowser.WaitForCheckpointReadyAsync(cancellation);
            var frame = await previewBrowser.CaptureScreenshotAsync().WaitAsync(cancellation);
            var bitmap = await Task.Run(() => new Bitmap(new MemoryStream(frame, false)));

            if (cancellation.IsCancellationRequested)
            {
                bitmap.Dispose();
                cancellation.ThrowIfCancellationRequested();
            }
            _transitionImage = bitmap;
            var cover = new CheckpointTransitionView(bitmap);
            _screenTransition = cover;
            area.Children.Add(cover);
            progress.IsVisible = false;
            await cover.PrepareAsync(false, cancellation);

            await cover.FadeAsync(true, cancellation);
            cancellation.ThrowIfCancellationRequested();
            previewBrowser.RenderTransform = null;
            previewBrowser.TryUpdateNativeControlPosition();
            cover.Dispose();

            area.Children.Remove(cover);
            _screenTransition = null;
            _transitionImage = null;

            bitmap.Dispose();
            await previewBrowser.FocusResourcePreviewAsync();
        }

        private async Task ReturnToScreenshotAsync(Grid area, Border screenshot)
        {
            var cancellation = _playLifetime?.Token
                ?? CancellationToken.None;

            var browser = _browser
                ?? throw new InvalidOperationException(
                    "The checkpoint preview is no longer playing.");

            var frame = await browser.CaptureScreenshotAsync().WaitAsync(cancellation);

            var bitmap = await Task.Run(() => new Bitmap(new MemoryStream(frame, false)));
            if (cancellation.IsCancellationRequested)
            {
                bitmap.Dispose();

                cancellation.ThrowIfCancellationRequested();
            }
            _transitionImage = bitmap;
            var cover = new CheckpointTransitionView(bitmap);
            _screenTransition = cover;
            area.Children.Add(cover);
            await cover.PrepareAsync(true, cancellation);

            // The prepared bitmap is revealed seamlessly when the native window closes.
            await StopPlayAsync(preserveCover: true);
            area.Children.Remove(browser);
            await cover.FadeAsync(false, cancellation);

            await StopPlayAsync();
            area.Children.Clear();
            area.Children.Add(screenshot);
        }

        private async Task<Bitmap> ScreenImageAsync(byte[] png)
        {
            var key = await Task.Run(() => ContentIdentity.Hash(png));
            if (_screenImages.TryGetValue(key, out var rendered) == false)
            {
                rendered = await Task.Run(() => CheckpointScreenshotShader.Render(png));
                if (_closed == false)
                {
                    if (_screenImages.Count >= 8)
                        _screenImages.Remove(_screenImages.Keys.First());
                    _screenImages[key] = rendered;
                }
            }

            return await Task.Run(() => new Bitmap(new MemoryStream(rendered, false)));
        }

        private async Task BeginCreateAsync()
        {
            if (_busy || _hasWork() || _unchanged)
                return;
            _busy = true;
            _creating = true;
            _selection++;
            _overlay.SetDismissalEnabled(false);
            _footerActions.IsEnabled = false;
            Availability();

            try
            {
                await StopPlayAsync();

                await ShowOperationAsync("Preparing checkpoint preview…");

                _project.Browser.CheckpointBusy = true;
                _captureIdentity = await Task.Run(() => _store.CaptureIdentity());
                await _project.Browser.ReloadCommittedGameAsync();
                _capture = await _project.Browser.CaptureScreenshotAsync();
                await CreationFormAsync();
            }
            catch (Exception error)
            {
                _creating = false;
                _project.Browser.CheckpointBusy = false;
                Report(error);
            }
            finally
            {
                HideOperation();
                _busy = false;
                _footerActions.IsEnabled = true;
                _overlay.SetDismissalEnabled(true);
                Availability();
            }
        }

        private async Task CreationFormAsync()
        {
            var image = await ScreenImageAsync(_capture!);
            if (_closed)
            {
                image.Dispose();
                return;
            }
            _detail.Children.Clear();
            var title = new StackPanel { Spacing = 7 };
            title.Children.Add(new TextBlock { Text = "Create a checkpoint", FontSize = 25, FontWeight = FontWeight.SemiBold });
            title.Children.Add(new TextBlock { Text = "A fresh capture of your committed game. Add a description and choose its release stage.", Foreground = Brushes.LightSlateGray, TextWrapping = TextWrapping.Wrap });
            _detail.Children.Add(title);
            _detailImage?.Dispose();
            _detailImage = image;
            var preview = CheckpointTransitionView.Screen(image);
            Grid.SetRow(preview, 1);
            _detail.Children.Add(preview);
            var form = new StackPanel { Spacing = 10 };
            form.Children.Add(new TextBlock { Text = "Description", FontWeight = FontWeight.SemiBold });
            var description = new TextBox { Watermark = "What makes this version worth keeping?", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 65, MaxHeight = 110, MaxLength = 8000 };
            description.Background = StudioTheme.Brush("#0B1625");
            description.BorderBrush = StudioTheme.Brush("#334C65");
            description.Foreground = StudioTheme.Brush("#DCE7F7");
            description.CornerRadius = new CornerRadius(7);
            description.Resources["TextControlBackgroundFocused"] = StudioTheme.Brush("#0B1625");
            description.Resources["TextControlBackgroundPointerOver"] = StudioTheme.Brush("#0B1625");
            description.Resources["TextControlPlaceholderForeground"] = StudioTheme.Brush("#7895B4");
            AutomationProperties.SetAutomationId(description, "CheckpointDescription");
            form.Children.Add(description);
            var choices = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 8 };
            string? tag = null;
            var tags = new List<Button>();
            var save = Button("Save checkpoint", StudioIcons.Checkpoint);
            save.IsEnabled = false;
            ActionButtonStyle.Green(save);
            foreach (var value in new[] { "alpha", "beta", "release" })
            {
                var button = Button(Caption(value), Icon(value));
                button.Content = StageLabel(value, 15);

                button.Click += (_, _) =>
                {
                    tag = value;
                    foreach (var item in tags)
                        SegmentedChoiceStyle.Select(item, ReferenceEquals(item, button));
                    save.IsEnabled = string.IsNullOrWhiteSpace(description.Text) == false;
                };

                Grid.SetColumn(button, tags.Count);
                choices.Children.Add(button);
                tags.Add(button);
            }
            form.Children.Add(choices);
            description.TextChanged += (_, _) => save.IsEnabled = tag != null && string.IsNullOrWhiteSpace(description.Text) == false;
            var actions = _footerActions;
            actions.Children.Clear();
            var cancel = Button("Cancel", StudioIcons.Clear);
            ActionButtonStyle.Neutral(cancel);

            cancel.Click += async (_, _) =>
            {
                _creating = false;
                _project.Browser.CheckpointBusy = false;
                Availability();
                if (_entries.Count > 0)
                    await SelectAsync(_entries[0]);
                else
                    Empty();
            };

            save.Click += async (_, _) =>
            {
                if (tag == null || _busy || _hasWork())
                    return;
                await MutateAsync(() => _project.Browser.CheckpointOperationAsync(null, tag, description.Text!, _capture!, _captureIdentity));
            };

            AutomationProperties.SetAutomationId(save, "SaveCheckpoint");
            actions.Children.Add(DialogLayout.Editor(cancel, save));
            Grid.SetRow(form, 2);
            _detail.Children.Add(form);
            description.Focus();
        }

        private async Task CreateGameAsync(CheckpointInfoDto entry)
        {
            if (_busy || _closed || _creating || _selected != entry.Folder)
                return;

            var owner = TopLevel.GetTopLevel(_detail) as Window
                ?? throw new InvalidOperationException(
                    "The checkpoint window has closed.");

            _busy = true;
            _overlay.SetDismissalEnabled(false);
            Availability();

            try
            {
                var workspace = Path.GetDirectoryName(Path.GetDirectoryName(_store.ProjectFolder)!)!;
                var existing = await new FileWorkspaceStorage(workspace).ListAsync();
                var suggestion = ProjectNamePolicy.SuggestCopyName(entry.GameName, existing.Select(item => item.Name));

                await GameWorkspaceDialogs.NewFromCheckpointAsync(owner, async (name, progress) =>
                {
                    if (_closed || _selected != entry.Folder || _project.Closing)
                        throw new InvalidOperationException(
                            "The selected checkpoint is no longer available.");
                    var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    _project.HistoryCompletion = completion.Task;
                    _project.HistoryBusy = true;
                    _project.RefreshHistoryAdmission();

                    try
                    {
                        await _store.CreateGameAsync(entry.Folder, name, progress);
                        _createdGame = name;
                    }
                    finally
                    {
                        _project.HistoryBusy = false;
                        completion.TrySetResult(true);
                        _project.RefreshHistoryAdmission();
                    }
                }, suggestion);

                if (_createdGame != null)
                    _overlay.Dispose();
            }
            catch (Exception error) { Report(error); }
            finally
            {
                _busy = false;
                if (_closed == false)
                {
                    _overlay.SetDismissalEnabled(true);
                    Availability();
                }
            }
        }

        private async Task DeleteAsync(CheckpointInfoDto entry)
        {
            if (_busy || _creating || _closed || _hasWork())
                return;
            _busy = true;
            _selection++;
            _overlay.SetDismissalEnabled(false);
            _cards.IsEnabled = false;
            _footerActions.IsEnabled = false;
            Availability();
            TaskCompletionSource<bool>? completion = null;
            var selectionRestored = false;

            try
            {
                var previous = _selected;
                await StopPlayAsync();
                var identity = await Task.Run(() => _store.DeletionIdentity(entry.Folder));
                if (await CheckpointDeleteView.ShowAsync(_detail, entry, false) == false || _hasWork() || _project.HistoryBusy)
                    return;
                completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _project.HistoryCompletion = completion.Task;
                _project.Files.DeletingCheckpoint = true;
                _project.RefreshHistoryAdmission();
                await _project.SettingsCompletion;

                await ShowOperationAsync("Deleting checkpoint…");
                var result = await _project.Browser.DeleteCheckpointAsync(entry.Folder, identity, false);
                HideOperation();
                if (result.CanDeletePermanently
                    && await CheckpointDeleteView.ShowAsync(_detail, entry, true, result.Message, true)
                    && await CheckpointDeleteView.ShowAsync(_detail, entry, true))
                {
                    await ShowOperationAsync("Deleting checkpoint…");
                    result = await _project.Browser.DeleteCheckpointAsync(entry.Folder, identity, true);
                    HideOperation();
                }
                _notice.Text = result.Message;
                _screenImages.Clear();
                await RefreshAsync();

                var next = _entries.FirstOrDefault(item => item.Folder == previous)
                    ?? _entries.Where(item => item.Number < entry.Number).FirstOrDefault()
                    ?? _entries.FirstOrDefault();

                _busy = false;
                if (next != null)
                    await SelectAsync(next);
                else
                {
                    _selected = null;
                    Empty();
                }
                _notice.Text = result.Message;
                selectionRestored = true;
            }
            catch (Exception error) { Report(error); }
            finally
            {
                HideOperation();
                _busy = false;
                if (completion != null)
                {
                    _project.Files.DeletingCheckpoint = false;
                    _project.RefreshHistoryAdmission();
                    completion.TrySetResult(true);
                }
                _overlay.SetDismissalEnabled(true);
                _cards.IsEnabled = true;
                _footerActions.IsEnabled = true;
                Availability();
                if (selectionRestored == false && _selected != null)
                {
                    var message = _notice.Text;
                    var selected = _entries.FirstOrDefault(item => item.Folder == _selected);
                    if (selected != null)
                        await SelectAsync(selected);
                    _notice.Text = message;
                }
            }
        }

        private async Task RestoreAsync(CheckpointInfoDto entry)
        {
            if (_busy || _hasWork())
            {
                _notice.Text = "Finish or cancel this game's pending work before restoring a checkpoint.";
                return;
            }
            await StopPlayAsync();
            var newer = _entries.Where(item => item.Number > entry.Number).ToArray();

            var message = "Your current game, history and saved progress will be replaced. Unsaved edits will be lost.\n\n"
                + (newer.Length == 0
                    ? "No newer checkpoints will be deleted."
                    : "These newer checkpoints will also be permanently deleted:\n" + string.Join("\n", newer.Select(item => "Checkpoint #" + item.Number + " — " + item.Description)));

            using var confirmation = ReadOnlyDetailsView.Begin(_detail, "Restore checkpoint?", "CheckpointRestoreConfirm");
            if (confirmation == null)
                return;
            confirmation.TitleIcon = StudioIcons.Undo;
            var body = new StackPanel { Spacing = 18 };
            var question = new TextBlock { TextWrapping = TextWrapping.Wrap };
            question.Inlines!.Add(new Run("Restore checkpoint #" + entry.Number + " for "));
            question.Inlines.Add(new Run(entry.GameName) { FontWeight = FontWeight.Bold });
            question.Inlines.Add(new Run("?"));
            AutomationProperties.SetAutomationId(question, "CheckpointRestoreQuestion");
            body.Children.Add(question);
            body.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
            var no = Button("Keep current game", StudioIcons.LeftArrow);
            var yes = Button("Restore checkpoint", StudioIcons.Undo);
            ActionButtonStyle.Neutral(no);
            ActionButtonStyle.Amber(yes);
            no.IsDefault = true;
            AutomationProperties.SetAutomationId(no, "CheckpointRestoreNo");
            AutomationProperties.SetAutomationId(yes, "CheckpointRestoreYes");
            var accepted = false;
            no.Click += (_, _) => confirmation.Dispose();
            yes.Click += (_, _) => { accepted = true; confirmation.Dispose(); };
            confirmation.CaptionContent = DialogLayout.Divider();
            confirmation.FooterContent = DialogLayout.Decision(no, yes);
            await confirmation.PresentAsync(string.Empty, body);
            no.Focus();
            await confirmation.Completion;

            if (accepted && _hasWork() == false)
                await MutateAsync(() => _project.Browser.CheckpointOperationAsync(entry.Folder, "", "", Array.Empty<byte>(), ""));
        }

        private async Task MutateAsync(Func<Task> mutation)
        {
            var clock = Stopwatch.StartNew();
            var settingsMilliseconds = 0.0;
            var mutationMilliseconds = 0.0;
            var refreshMilliseconds = 0.0;

            var action = _creating
                ? "create"
                : "restore";

            _busy = true;
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _project.HistoryCompletion = completion.Task;
            _project.HistoryBusy = true;
            _project.Browser.CheckpointBusy = true;
            _project.RefreshHistoryAdmission();
            _overlay.SetDismissalEnabled(false);
            _detail.IsEnabled = false;
            _cards.IsEnabled = false;
            _footerActions.IsEnabled = false;
            Availability();

            try
            {
                await ShowOperationAsync(_creating
                    ? "Saving checkpoint…"
                    : "Restoring checkpoint…");

                var start = clock.Elapsed.TotalMilliseconds;
                await _project.SettingsCompletion;
                settingsMilliseconds = clock.Elapsed.TotalMilliseconds - start;

                start = clock.Elapsed.TotalMilliseconds;
                await mutation();
                mutationMilliseconds = clock.Elapsed.TotalMilliseconds - start;
                start = clock.Elapsed.TotalMilliseconds;
                _creating = false;
                _project.RefreshName();
                _project.BindEngine();
                await RefreshAsync();
                refreshMilliseconds = clock.Elapsed.TotalMilliseconds - start;
            }
            catch (Exception error) { Report(error); }
            finally
            {
                HideOperation();
                _busy = false;
                _project.HistoryBusy = false;
                completion.TrySetResult(true);
                _project.Browser.CheckpointBusy = _creating;
                _project.RefreshHistoryAdmission();
                _overlay.SetDismissalEnabled(true);
                _detail.IsEnabled = true;
                _cards.IsEnabled = true;
                _footerActions.IsEnabled = true;
                Availability();

                _ = (_detail.GetValue(PatchCodeView.LogProperty)
                    ?? Program.ErrorLog)?.RecordAsync("checkpoint-view-timing", JsonSerializer.Serialize(new
                    {
                        action, busyMilliseconds = clock.Elapsed.TotalMilliseconds,
                        settingsMilliseconds, mutationMilliseconds, refreshMilliseconds
                    }), projectName: _project.Name);
            }
            if (_creating == false && _entries.Count > 0)
                await SelectAsync(_entries[0]);
        }

        private void Report(Exception error)
        {
            _notice.Text = error.Message;

            _ = (_detail.GetValue(PatchCodeView.LogProperty)
                ?? Program.ErrorLog)?.RecordErrorAsync("checkpoint", error, projectName: _project.Name);
        }

        private async Task ShowOperationAsync(string message)
        {
            HideOperation();
            var content = new StackPanel { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            content.Children.Add(new OverlaySpinnerView { Width = 38, Height = 38, HorizontalAlignment = HorizontalAlignment.Center });
            content.Children.Add(new TextBlock { Text = message, Foreground = Brushes.LightSteelBlue, HorizontalAlignment = HorizontalAlignment.Center });
            content.Children.Add(new ProgressBar { IsIndeterminate = true, Width = 220, Height = 4 });

            var card = new Border
            {
                Child = content, Padding = new Thickness(24), CornerRadius = new CornerRadius(12),
                Background = StudioTheme.Brush("#112034"), BorderBrush = StudioTheme.Brush("#45627F"), BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };

            _operationProgress = new Border
            {
                Child = card, Background = StudioTheme.Brush("#D9112034"), CornerRadius = new CornerRadius(10), ZIndex = 10
            };

            AutomationProperties.SetAutomationId(_operationProgress, "CheckpointOperationProgress");
            AutomationProperties.SetName(_operationProgress, message);
            _detailHost.Children.Add(_operationProgress);
            await Dispatcher.UIThread.InvokeAsync(_operationProgress.UpdateLayout, DispatcherPriority.Loaded);
            var visual = ElementComposition.GetElementVisual(content);
            if (visual != null)
                await visual.Compositor.RequestCommitAsync();
        }

        private void HideOperation()
        {
            if (_operationProgress != null)
                _detailHost.Children.Remove(_operationProgress);
            _operationProgress = null;
        }

        private async Task StopPlayAsync(bool preserveCover = false)
        {
            if (preserveCover == false)
            {
                _playLifetime?.Cancel();
                _playLifetime?.Dispose();
                _playLifetime = null;
                _screenTransition?.Dispose();
                if (_screenTransition?.GetVisualParent() is Panel transitionParent)
                    transitionParent.Children.Remove(_screenTransition);
                _screenTransition = null;
                _transitionImage?.Dispose();
                _transitionImage = null;
            }
            if (_previewProgress != null)
            {
                _previewProgress.IsVisible = false;
                if (_previewProgress.GetVisualParent() is Panel progressParent)
                    progressParent.Children.Remove(_previewProgress);
            }
            _previewProgress = null;
            var browser = _browser;
            var preview = _preview;
            _browser = null;
            _preview = null;
            browser?.CloseBrowser();
            if (browser?.GetVisualParent() is Panel browserParent)
                browserParent.Children.Remove(browser);
            if (preview != null)
                await preview.DisposeAsync();
        }

        public async ValueTask DisposeAsync()
        {
            _closed = true;
            _selection++;
            _timer.Stop();
            HideOperation();
            _project.Browser.CheckpointBusy = false;
            await StopPlayAsync();
            _detail.Children.Clear();
            _cards.Children.Clear();
            foreach (var image in _images)
                image.Dispose();
            _detailImage?.Dispose();
            _screenImages.Clear();
        }

        private static Button Button(string text, string icon)
        {
            var button = new Button { Content = StudioIcons.Label(text, icon, 15, 7), HorizontalAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(7) };
            ActionButtonStyle.Regular(button);

            return button;
        }

        private static Border Divider()
            => new() { Height = 1, Background = StudioTheme.Brush("#334C65") };

        private static Border StagePill(string tag, double iconSize = 15)
        {
            var label = StageLabel(tag, iconSize);
            var pill = StudioIcons.Pill(label);
            pill.Width = 100;
            pill.Padding = new Thickness(11, 5);
            AutomationProperties.SetAutomationId(pill, "CheckpointStage-" + tag);

            return pill;
        }

        private static StackPanel StageLabel(string tag, double iconSize)
        {
            var label = StudioIcons.Label(Caption(tag), Icon(tag), iconSize, 8);
            ((TextBlock)label.Children[1]).FontWeight = FontWeight.SemiBold;
            ((TextBlock)label.Children[1]).Foreground = StudioTheme.Brush("#DCE7F7");
            label.HorizontalAlignment = HorizontalAlignment.Center;

            label.Children[0] = StudioIcons.Create(Icon(tag), StudioTheme.Brush(tag == "alpha"
                ? "#79CFF0"
                : tag == "beta"
                    ? "#F5BD62"
                    : "#72D5A2"), iconSize);

            return label;
        }

        private static string Icon(string tag)
            => tag == "alpha"
                ? StudioIcons.Alpha
                : tag == "beta"
                    ? StudioIcons.Beta
                    : StudioIcons.Release;

        private static string Caption(string tag)
            => char.ToUpperInvariant(tag[0]) + tag.Substring(1);

        private static string Size(long bytes)
            => bytes >= 1048576
                ? (bytes / 1048576d).ToString("0.#") + " MiB"
                : (bytes / 1024d).ToString("0.#") + " KiB";

        private static Border Metadata(string label, string value, bool prominent = false)
        {
            var content = new StackPanel { Spacing = 7 };
            content.Children.Add(new TextBlock
            {
                Text = label, FontSize = 11, Foreground = StudioTheme.Brush("#91A5BE"),
                TextWrapping = TextWrapping.Wrap
            });
            content.Children.Add(new TextBlock
            {
                Text = value, FontSize = value.Contains('\n')
                    ? 13
                    : 19,
                FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.Brush("#DCE7F7"),
                TextWrapping = TextWrapping.Wrap
            });

            return new Border
            {
                Child = content, Padding = new Thickness(12, 10), CornerRadius = new CornerRadius(8),
                Background = StudioTheme.Brush(prominent
                    ? "#193D53"
                    : "#142337"),
                BorderBrush = StudioTheme.Brush(prominent
                    ? "#456C85"
                    : "#2A4058"),
                BorderThickness = new Thickness(1)
            };
        }

        private static void ArrangeFacts(Grid facts)
        {
            var count = facts.Bounds.Width >= 740
                ? 5
                : facts.Bounds.Width >= 480
                    ? 3
                    : 2;

            if (facts.ColumnDefinitions.Count == count)
                return;

            facts.ColumnDefinitions.Clear();
            facts.RowDefinitions.Clear();
            for (var column = 0; column < count; column++)
                facts.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
            for (var row = 0; row < (facts.Children.Count + count - 1) / count; row++)
                facts.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (var index = 0; index < facts.Children.Count; index++)
            {
                Grid.SetColumn(facts.Children[index], index % count);
                Grid.SetRow(facts.Children[index], index / count);
            }
        }
    }
}
