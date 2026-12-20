using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Presents a captured or saved resource and lets the user choose a destination or starting point.</summary>
    internal static class ResourcePreviewView
    {
        public static async Task<ResourcePreviewOutcomeEnum> ShowAsync(
            Control source, ResourceBundleDto bundle, ResourceRequestSession? request = null, AgentDefinitionDto? agent = null)
            => (await ShowCoreAsync(source, bundle, request, agent, null, null)).Outcome;

        public static Task<ResourcePreviewResultDto> ShowCaptureAsync(Control source, ResourceCaptureSession capture, AgentDefinitionDto agent)
        {
            ArgumentNullException.ThrowIfNull(capture);

            return ShowCoreAsync(source, capture.Bundle
                ?? throw new InvalidOperationException(
                    "The captured resource is not ready."), null, agent, null, null, capture: capture);
        }

        public static Task<ResourcePreviewResultDto> ShowSavedAsync(
            Control source, ResourceBundleDto bundle, AgentDefinitionDto? agent, IReadOnlyList<string> occupiedNames, bool isGlobal, ResourceLibraryStore library)
        {
            ArgumentNullException.ThrowIfNull(occupiedNames);

            return ShowCoreAsync(source, bundle, null, agent, occupiedNames, isGlobal, library: library);
        }

        public static async Task<bool> SelectStartingPointAsync(Control source, ResourceBundleDto bundle)
            => (await ShowCoreAsync(source, bundle, null, null, null, null, true)).Outcome == ResourcePreviewOutcomeEnum.StartingPointSelected;

        private static async Task<ResourcePreviewResultDto> ShowCoreAsync(
            Control source, ResourceBundleDto bundle, ResourceRequestSession? request,
            AgentDefinitionDto? agent, IReadOnlyList<string>? occupiedNames, bool? isGlobal, bool selecting = false, ResourceCaptureSession? capture = null, ResourceLibraryStore? library = null)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(bundle);
            var startingPoint = selecting || bundle.IsStartingPoint;

            using var overlay = ReadOnlyDetailsView.Begin(source, startingPoint
                ? "Starting point"
                : request != null || capture != null
                    ? "Save resource"
                    : "Resource details", "ResourcePreview");

            if (overlay == null)
                return new ResourcePreviewResultDto(ResourcePreviewOutcomeEnum.Closed);

            using var captureCancellation = capture == null
                ? default(CancellationTokenRegistration)
                : capture.Cancellation.Register(() => Dispatcher.UIThread.Post(overlay.Dispose));

            overlay.UseAvailableHeight = true;

            overlay.TitleIcon = startingPoint
                ? StudioIcons.Lock
                : StudioIcons.ResourceTiles;

            await overlay.WaitForLoadingAsync();

            await using var content = new ResourcePreviewContent(bundle);
            var browser = new BrowserView("resource-preview") { MinHeight = 240, IsVisible = false };
            browser.DiagnosticErrorEvt += error => _ = source.GetValue(PatchCodeView.LogProperty)?.RecordErrorAsync("resource-preview", error);
            var progress = new ResourcePreviewProgressView();
            var savingProgress = new ResourcePreviewProgressView("Saving preview\u2026", "ResourcePreviewSaving");
            var previewArea = new Grid();
            AutomationProperties.SetAutomationId(previewArea, "ResourcePreviewArea");

            var savedText = library == null
                ? null
                : await library.ReadSavedTextAsync(bundle, CancellationToken.None);

            var originalText = capture?.OriginalText
                ?? savedText;

            var editor = originalText != null
                ? new ResourceTextEditorView(originalText, savedText != null,
                    bundle.Files.Count == 1 && ResourceMarkdownView.Supports(bundle.Files[0].Name, bundle.Files[0].MediaType))
                : null;

            previewArea.Children.Add(editor == null
                ? browser
                : editor);
            previewArea.Children.Add(progress);
            browser.ConfigureResourcePreview(content);
            var outcome = new ResourcePreviewResultDto(ResourcePreviewOutcomeEnum.Closed);

            var snapshots = new ResourcePreviewSnapshots(browser, bundle,
                problem => _ = source.GetValue(PatchCodeView.LogProperty)?.RecordErrorAsync("resource-preview-snapshot", problem));

            Window? previewWindow = null;
            var closingPrepared = false;
            var closing = false;
            var previewFailed = false;
            var previewLoading = true;
            Button? acceptStartingPoint = null;
            using var artwork = CachedArtwork(agent);

            try
            {
                var information = new StackPanel { Spacing = 12 };
                var title = new TextBlock { Text = bundle.Name, FontSize = 20, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
                AutomationProperties.SetAutomationId(title, "ResourceNameHeading");
                information.Children.Add(title);
                var titleDivider = Divider();
                AutomationProperties.SetAutomationId(titleDivider, "ResourceNameDivider");
                information.Children.Add(titleDivider);
                if (bundle.IsStartingPoint)
                    information.Children.Add(new StartingPointBadgeView());
                if (string.IsNullOrWhiteSpace(bundle.Description) == false)
                {
                    information.Children.Add(new TextBlock { Text = "Agent description", FontWeight = FontWeight.SemiBold, Foreground = Brushes.LightSlateGray });
                    information.Children.Add(new TextBlock { Text = bundle.Description, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSteelBlue });
                    information.Children.Add(Divider());
                }

                var identity = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };

                identity.Children.Add(artwork == null
                    ? StudioIcons.Create("M21 12 A9 9 0 1 1 3 12 A9 9 0 1 1 21 12 M3 12 L21 12 M12 3 L12 21", Brushes.LightSteelBlue, 16)
                    : new Image { Source = artwork, Width = 16, Height = 16 });

                AutomationProperties.SetAutomationId(identity, "ResourceAgentIdentity");
                identity.Children.Add(new StudioCaptionView { Text = bundle.Agent, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });

                var metadata = new StackPanel { Spacing = 12 };
                var metadataRow = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 12, LineSpacing = 6 };

                metadataRow.Children.Add(new Border
                {
                    Child = identity, Padding = new Thickness(10, 5, 12, 5), CornerRadius = new CornerRadius(14),
                    BorderThickness = new Thickness(1), BorderBrush = StudioTheme.Brush("#405A73")
                });

                var size = new StudioCaptionView { Foreground = Brushes.LightSlateGray, VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetAutomationId(size, "ResourcePayloadSize");
                metadataRow.Children.Add(size);

                void ShowSize(long bytes)
                {
                    size.Text = CountText.Files(bundle.Files.Count, bytes);
                    ToolTip.SetTip(size, bytes.ToString("N0") + " bytes");
                }

                if (editor == null)
                    ShowSize(bundle.Files.Sum(file => file.Bytes));
                else
                {
                    ShowSize(Encoding.UTF8.GetByteCount(editor.Text));
                    editor.TextChangedEvt += text => ShowSize(Encoding.UTF8.GetByteCount(text));
                }

                metadata.Children.Add(metadataRow);
                metadata.Children.Add(Divider());
                overlay.InformationHeader = metadata;
                var error = new TextBlock { Foreground = Brushes.Salmon, TextWrapping = TextWrapping.Wrap, IsVisible = false };
                Grid? actions = null;

                browser.PreviewLoadingChangedEvt += async loading =>
                {
                    previewLoading = loading;
                    if (loading)
                        previewFailed = false;
                    if (acceptStartingPoint != null)
                        acceptStartingPoint.IsEnabled = loading == false && previewFailed == false;
                    snapshots.SetLoading(loading || previewFailed);
                    if (loading)
                    {
                        error.IsVisible = false;
                        progress.Show(previewArea);
                    }
                    else
                    {
                        progress.Hide();
                        if (closing || previewFailed || overlay.IsClosed)
                            return;
                        await browser.FocusResourcePreviewAsync();

                        await Task.Delay(120);

                        await snapshots.CaptureAsync();
                    }
                };

                browser.FailedEvt += message =>
                {
                    previewFailed = true;
                    if (acceptStartingPoint != null)
                        acceptStartingPoint.IsEnabled = false;
                    snapshots.SetLoading(true);
                    progress.Hide();
                    error.Text = "Preview unavailable: " + message;
                    error.IsVisible = true;
                };

                if (request != null || capture != null)
                {
                    var name = new TextBox { Text = bundle.Name, Watermark = "Resource name" };

                    AutomationProperties.SetAutomationId(name, "ResourceNameInput");
                    name.TextChanged += (_, _) => title.Text = name.Text;

                    var global = string.IsNullOrEmpty(request?.Owner.Name
                        ?? capture!.ProjectName);

                    var project = DestinationButton("Game", StudioIcons.Joystick);
                    var shared = DestinationButton("Global", StudioIcons.Globe);
                    project.IsEnabled = global == false;
                    var choices = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 2 };
                    choices.Children.Add(project);
                    Grid.SetColumn(shared, 1);
                    choices.Children.Add(shared);

                    void RefreshDestination()
                    {
                        SelectDestination(project, global == false);
                        SelectDestination(shared, global);
                    }

                    project.Click += (_, _) => { global = false; RefreshDestination(); };
                    shared.Click += (_, _) => { global = true; RefreshDestination(); };
                    RefreshDestination();


                    var destination = new Border
                    {
                        Child = choices, Padding = new Thickness(3), CornerRadius = new CornerRadius(8),
                        Background = StudioTheme.Brush("#07101E"),
                        BorderBrush = StudioTheme.Brush("#33465F"), BorderThickness = new Thickness(1)
                    };

                    var save = new Button { Content = StudioIcons.Label("Save & close", StudioIcons.Save), HorizontalAlignment = HorizontalAlignment.Stretch };
                    var cancel = new Button { Content = StudioIcons.Label("Cancel", StudioIcons.Clear), HorizontalAlignment = HorizontalAlignment.Stretch };
                    AutomationProperties.SetAutomationId(save, "ResourceSave");
                    ActionButtonStyle.Green(save);
                    AutomationProperties.SetAutomationId(cancel, "ResourceCancel");
                    ActionButtonStyle.Neutral(cancel);
                    actions = DialogLayout.Editor(cancel, save);
                    var form = new StackPanel { Spacing = 8 };
                    form.Children.Add(Heading("Name"));
                    form.Children.Add(name);
                    form.Children.Add(Heading("Destination"));
                    form.Children.Add(destination);
                    information.Children.Add(form);

                    cancel.Click += (_, _) =>
                    {
                        outcome = new ResourcePreviewResultDto(ResourcePreviewOutcomeEnum.Canceled);
                        overlay.Dispose();
                    };

                    save.Click += async (_, _) =>
                    {
                        if (closing || overlay.IsClosed)
                            return;
                        var editedText = editor?.Text;
                        if (editor != null)
                            editor.IsEnabled = false;
                        form.IsEnabled = false;
                        actions.IsEnabled = false;
                        overlay.SetDismissalEnabled(false);
                        error.IsVisible = false;

                        try
                        {
                            await savingProgress.ShowAsync(previewArea);

                            await snapshots.SuspendAsync();

                            if (capture != null)
                                await capture.SaveAsync(name.Text
                                    ?? "", global, editedText);
                            else
                                await request!.SaveAsync(name.Text
                                    ?? "", global);
                            outcome = new ResourcePreviewResultDto(ResourcePreviewOutcomeEnum.Saved);
                            overlay.Dispose();
                        }
                        catch (Exception problem)
                        {
                            snapshots.Resume();
                            error.Text = problem.Message;
                            error.IsVisible = true;
                            form.IsEnabled = true;
                            if (editor != null)
                                editor.IsEnabled = true;
                            actions.IsEnabled = true;
                            overlay.SetDismissalEnabled(true);
                        }
                        finally
                        {
                            savingProgress.Hide();
                        }
                    };
                }
                if (request == null && capture == null && selecting == false)
                {
                    var global = isGlobal
                        ?? bundle.Scope == "Global";

                    var location = global
                        ? StudioIcons.Label("Global", StudioIcons.Globe)
                        : StudioIcons.Label("Game", StudioIcons.Joystick);

                    location.IsHitTestVisible = false;

                    var destination = new Border
                    {
                        Child = location, Padding = new Thickness(10, 6), CornerRadius = new CornerRadius(7),
                        HorizontalAlignment = HorizontalAlignment.Left, Background = StudioTheme.Brush("#192B40"),
                        BorderBrush = StudioTheme.Brush("#33465F"), BorderThickness = new Thickness(1)
                    };

                    AutomationProperties.SetAutomationId(destination, "ResourceSavedDestination");
                    information.Children.Add(Heading("Saved in"));
                    information.Children.Add(destination);

                    if (occupiedNames != null)
                    {
                        var rename = new Button { Content = StudioIcons.Label("Rename resource", StudioIcons.Pencil), HorizontalAlignment = HorizontalAlignment.Stretch };
                        var delete = new Button { Content = StudioIcons.Label("Delete resource", StudioIcons.Bin), HorizontalAlignment = HorizontalAlignment.Stretch };
                        ActionButtonStyle.Blue(rename);
                        ActionButtonStyle.DestructiveEntry(delete);
                        AutomationProperties.SetAutomationId(rename, "ResourceRename");
                        AutomationProperties.SetAutomationId(delete, "ResourceDelete");
                        delete.IsEnabled = bundle.IsStartingPoint == false;
                        if (bundle.IsStartingPoint)
                            ToolTip.SetTip(delete, "This game's starting-point resource is kept for creation and cannot be deleted.");
                        actions = DialogLayout.Management(delete, rename);


                        if (editor != null && library != null && savedText != null)
                        {
                            var hint = new TextBlock
                            {
                                Text = "Save or undo your edits before closing.",
                                TextWrapping = TextWrapping.Wrap, Foreground = StudioTheme.Brush("#9EB5CF"), IsVisible = false
                            };

                            information.Children.Add(hint);

                            var baseline = savedText;

                            void UpdateEditing()
                            {
                                rename.IsEnabled = delete.IsEnabled = !editor.Changed;
                                overlay.SetDismissalEnabled(!editor.Changed);
                                error.IsVisible = false;
                                hint.IsVisible = editor.Changed;
                            }

                            editor.TextChangedEvt += _ => UpdateEditing();

                            editor.Save.Click += async (_, _) =>
                            {
                                if (closing || overlay.IsClosed || !editor.Changed || !editor.IsEnabled)
                                    return;

                                editor.IsEnabled = false;

                                try
                                {
                                    await library.SaveTextAsync(bundle, baseline, editor.Text, CancellationToken.None);
                                    baseline = editor.Text;
                                    editor.Accept();
                                    UpdateEditing();
                                }
                                catch (Exception problem)
                                {
                                    hint.IsVisible = false;
                                    error.Text = problem.Message;
                                    error.IsVisible = true;
                                }
                                finally
                                {
                                    editor.IsEnabled = true;
                                }
                            };
                        }

                        async Task ManageAsync(ResourcePreviewOutcomeEnum action)
                        {
                            if (closing || overlay.IsClosed)
                                return;
                            if (TopLevel.GetTopLevel(rename) is not Window owner)
                                return;

                            var result = await ResourceActionDialog.ShowOwnedAsync(owner, action, bundle.Name, occupiedNames);
                            if (result == null || result.Outcome == ResourcePreviewOutcomeEnum.Closed)
                            {
                                if (editor == null)
                                    await browser.FocusResourcePreviewAsync();
                                return;
                            }

                            outcome = result;
                            overlay.Dispose();
                        }

                        rename.Click += async (_, _) => await ManageAsync(ResourcePreviewOutcomeEnum.RenameRequested);
                        delete.Click += async (_, _) => await ManageAsync(ResourcePreviewOutcomeEnum.DeleteRequested);
                    }
                }
                if (selecting)
                {
                    var back = new Button { Content = StudioIcons.Label("Back", StudioIcons.LeftArrow), HorizontalAlignment = HorizontalAlignment.Stretch };
                    var accept = new Button { Content = StudioIcons.Label("Use starting point", StudioIcons.CreateGame), HorizontalAlignment = HorizontalAlignment.Stretch };
                    ActionButtonStyle.Neutral(back);
                    ActionButtonStyle.Green(accept);
                    acceptStartingPoint = accept;
                    accept.IsEnabled = previewLoading == false && previewFailed == false;
                    AutomationProperties.SetAutomationId(accept, "ResourceUseStartingPoint");
                    AutomationProperties.SetAutomationId(back, "ResourceBackStartingPoint");
                    actions = DialogLayout.Selection(back, accept);

                    back.Click += (_, _) =>
                    {
                        outcome = new ResourcePreviewResultDto(ResourcePreviewOutcomeEnum.Canceled);
                        overlay.Dispose();
                    };

                    accept.Click += (_, _) =>
                    {
                        if (closing || overlay.IsClosed || previewFailed || previewLoading)
                            return;
                        outcome = new ResourcePreviewResultDto(ResourcePreviewOutcomeEnum.StartingPointSelected);
                        overlay.Dispose();
                    };
                }
                information.Children.Add(error);

                var single = bundle.Files.Count == 1;

                var details = new Grid { RowDefinitions = new RowDefinitions(single
                    ? "*"
                    : "Auto,Auto,*"), RowSpacing = 12 };

                var fields = new ScrollViewer
                {
                    Content = information,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
                };

                details.Children.Add(fields);
                ListBox? index = null;
                if (single)
                {
                    var file = bundle.Files[0];
                    var row = StudioIcons.Label(file.Name, ResourceThumbnailView.FallbackIcon(file.MediaType, file.Name));
                    var caption = (TextBlock)row.Children[1];
                    caption.TextTrimming = TextTrimming.CharacterEllipsis;
                    // A horizontal stack measures text unconstrained. Bound the caption to the available file row.
                    row.SizeChanged += (_, args) => caption.MaxWidth = Math.Max(0, args.NewSize.Width - row.Spacing - row.Children[0].Bounds.Width);
                    row.HorizontalAlignment = HorizontalAlignment.Stretch;
                    ToolTip.SetTip(row, file.Name + " · " + file.MediaType);
                    AutomationProperties.SetAutomationId(row, "ResourceSingleFile");
                    information.Children.Add(Heading("File"));
                    information.Children.Add(row);
                }
                else
                {
                    index = new ListBox
                    {
                        ItemsSource = bundle.Files.Select(file => file.Name).ToArray(), HorizontalAlignment = HorizontalAlignment.Stretch,
                        Background = StudioTheme.Brush("#0B1828"), BorderThickness = new Thickness(0)
                    };

                    ScrollViewer.SetVerticalScrollBarVisibility(index, ScrollBarVisibility.Auto);
                    ScrollViewer.SetHorizontalScrollBarVisibility(index, ScrollBarVisibility.Disabled);
                    AutomationProperties.SetAutomationId(index, "ResourceFiles");
                    details.SizeChanged += (_, _) => fields.MaxHeight = Math.Max(80, details.Bounds.Height - 110);
                    var filesHeading = Heading("Files");
                    Grid.SetRow(filesHeading, 1);
                    details.Children.Add(filesHeading);
                    Grid.SetRow(index, 2);
                    details.Children.Add(index);

                    index.SelectionChanged += async (_, _) =>
                    {
                        var selected = index.SelectedIndex;
                        if (selected < 0 || closing || overlay.IsClosed || editor != null)
                            return;
                        await snapshots.CaptureAsync();
                        if (selected != index.SelectedIndex || closing || overlay.IsClosed)
                            return;
                        snapshots.SetLoading(true);
                        browser.Navigate(content.Preview(selected));
                    };
                }

                await overlay.PresentAsync("", details, previewArea, actions, false);

                previewWindow = TopLevel.GetTopLevel(previewArea) as Window;
                if (previewWindow != null && editor == null)
                    previewWindow.Closing += OnClosing;
                if (editor == null)
                {
                    await progress.ShowAsync(previewArea);
                    browser.IsVisible = true;
                    if (index == null)
                    {
                        snapshots.SetLoading(true);
                        browser.Navigate(content.Preview(0));
                    }
                    else
                        index.SelectedIndex = Math.Max(0, bundle.Files.ToList().FindIndex(file => file.MediaType == "text/html"));
                }
                else
                {
                    progress.Hide();
                    previewLoading = false;
                    if (index != null)
                        index.SelectedIndex = 0;
                }

                await overlay.Completion;
            }
            finally
            {
                if (previewWindow != null)
                    previewWindow.Closing -= OnClosing;

                await snapshots.DisposeAsync();
                progress.Hide();
                savingProgress.Hide();
                browser.CloseBrowser();
            }

            return outcome;

            async void OnClosing(object? sender, WindowClosingEventArgs args)
            {
                if (args.Cancel || closingPrepared || outcome.Outcome is ResourcePreviewOutcomeEnum.Saved or ResourcePreviewOutcomeEnum.Canceled)
                    return;
                args.Cancel = true;
                if (closing)
                    return;
                closing = true;
                if (previewWindow != null)
                    previewWindow.IsEnabled = false;

                await savingProgress.ShowAsync(previewArea);

                await snapshots.SuspendAsync();
                closingPrepared = true;
                if (overlay.IsClosed == false)
                    previewWindow?.Close();
            }
        }

        private static TextBlock Heading(string text)
            => StudioLayout.Heading(text);

        private static Border Divider()
            => new() { Height = 1, Background = StudioTheme.Brush("#33465F") };

        private static Button DestinationButton(string title, string icon)
        {
            var button = SegmentedChoiceStyle.Create(title);
            button.Content = StudioIcons.Label(title, icon);
            AutomationProperties.SetAutomationId(button, "ResourceDestination-" + title);

            return button;
        }

        private static void SelectDestination(Button button, bool selected)
        {
            SegmentedChoiceStyle.Select(button, selected);
            var caption = ((StackPanel)button.Content!).Children.OfType<TextBlock>().Single();
            AutomationProperties.SetName(button, caption.Text + (selected
                ? ", selected"
                : ", not selected"));
        }

        private static Bitmap? CachedArtwork(AgentDefinitionDto? agent)
        {
            if (agent == null || Uri.TryCreate(agent.Url, UriKind.Absolute, out var provider) == false)
                return null;

            Uri? custom = null;
            if (agent.IconSource != "favicon" && Uri.TryCreate(agent.IconSource, UriKind.Absolute, out custom) == false)
                return null;

            return ProviderFaviconCache.Create(provider, custom);
        }
    }
}
