using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Coordinates the choices presented when opening, creating or copying a game.</summary>
    internal static class GameWorkspaceDialogs
    {
        public static Task NewAsync(Window owner, Func<string, Task> create)
        {
            ArgumentNullException.ThrowIfNull(create);

            return NewWithSourcesAsync(owner, create, Array.Empty<ProjectInfoDto>(), Array.Empty<GameStudio.Engine.ResourceBundleDto>());
        }

        public static Task NewWithSourcesAsync(Window owner, Func<string, Task> create,
            IReadOnlyList<ProjectInfoDto> projects, IReadOnlyList<GameStudio.Engine.ResourceBundleDto> resources)
            => NewWithSourcesCoreAsync(owner, create, projects, resources, null, null, null);

        public static Task NewWithCopySourcesAsync(Window owner, Func<string, Task> create,
            IReadOnlyList<ProjectInfoDto> projects, IReadOnlyList<ResourceBundleDto> resources, NewGameSourcesModel sources,
            Func<string, CancellationToken, Task<ProjectCopySourceDto>> inspect, Func<ProjectCopyRequestDto, IProgress<string>, Task> copy,
            ResourceLibraryStore? prototypeLibrary = null, Func<string, ResourceBundleDto, IProgress<string>, Task>? createPrototype = null,
            IReadOnlyList<DemoGameDto>? demos = null, Func<DemoGameDto, string, IProgress<string>, Task>? createDemo = null,
            bool returnToLanding = false, Func<string, PublishedGameImport, Task>? importGame = null)
        {
            ArgumentNullException.ThrowIfNull(sources);
            ArgumentNullException.ThrowIfNull(inspect);
            ArgumentNullException.ThrowIfNull(copy);

            return NewWithSourcesCoreAsync(owner, create, projects, resources, sources, inspect, copy, prototypeLibrary, createPrototype, demos, createDemo,
                returnToLanding: returnToLanding, importGame: importGame);
        }

        public static Task LandingCreationAsync(Window owner, LandingPageView landing,
            Func<string, Task> create, IReadOnlyList<ProjectInfoDto> projects, IReadOnlyList<ResourceBundleDto> resources,
            NewGameSourcesModel sources, Func<string, CancellationToken, Task<ProjectCopySourceDto>> inspect,
            Func<ProjectCopyRequestDto, IProgress<string>, Task> copy, ResourceLibraryStore library,
            Func<string, ResourceBundleDto, IProgress<string>, Task> createPrototype, IReadOnlyList<DemoGameDto> demos,
            Func<DemoGameDto, string, IProgress<string>, Task> createDemo, CancellationToken cancellation, Func<string, PublishedGameImport, Task> importGame)
            => NewWithSourcesCoreAsync(owner, create, projects, resources, sources, inspect, copy, library,
                createPrototype, demos, createDemo, landing, cancellation, importGame: importGame);

        private static async Task NewWithSourcesCoreAsync(Window owner, Func<string, Task> create,
            IReadOnlyList<ProjectInfoDto> projects, IReadOnlyList<ResourceBundleDto> resources, NewGameSourcesModel? sources,
            Func<string, CancellationToken, Task<ProjectCopySourceDto>>? inspect, Func<ProjectCopyRequestDto, IProgress<string>, Task>? copy,
            ResourceLibraryStore? prototypeLibrary = null, Func<string, ResourceBundleDto, IProgress<string>, Task>? createPrototype = null,
            IReadOnlyList<DemoGameDto>? demos = null, Func<DemoGameDto, string, IProgress<string>, Task>? createDemo = null,
            LandingPageView? landing = null, CancellationToken cancellation = default, bool returnToLanding = false, Func<string, PublishedGameImport, Task>? importGame = null)
        {
            ArgumentNullException.ThrowIfNull(owner);
            ArgumentNullException.ThrowIfNull(create);
            ArgumentNullException.ThrowIfNull(projects);
            ArgumentNullException.ThrowIfNull(resources);
            var previews = await LoadPreviewsAsync(projects.Take(64).ToArray());

            var demoInfos = (demos
                ?? Array.Empty<DemoGameDto>()).Select(demo =>
                new ProjectInfoDto(demo.Name, demo.CreatedAt, demo.ModifiedAt, demo.Bytes, demo.CopyPreview())).ToArray();

            var demoPreviews = await LoadPreviewsAsync(demoInfos);
            var content = new NewGameCreationView(projects, previews, resources, demos, demoPreviews);
            if (returnToLanding)
            {
                content.EnableReturnToLanding();
                content.PreferDemos();
            }
            using var inspectionLifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            var inspections = new List<Task>();
            var sourceVersion = 0;
            var imports = new List<ResourceBundleDto>();
            var creation = Task.CompletedTask;

            var dialog = landing == null
                ? new GameDialogView("New game", content, () => returnToLanding == false && content.IsNaming && content.HasDraft, StudioIcons.CreateGame)
                    { CardWidth = 1520, ScrollContent = false }
                : null;

            var host = (Window?)dialog
                ?? owner;

            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var registration = cancellation.Register(() => completion.TrySetResult());
            if (landing != null)
            {
                landing.Present(content);
            }
            content.CancelRequestedEvt += Complete;
            content.BusyChangedEvt += SetBusy;
            if (createDemo != null)
                content.DemoRequestedEvt += (demo, name) => RunCreateAsync(() => createDemo(demo, name, new Progress<string>(content.SetPhase)));

            void Complete()
            {
                if (dialog != null)
                    dialog.Complete();
                completion.TrySetResult();
            }

            void SetBusy(bool busy)
            {
                if (dialog != null)
                    dialog.Busy = busy;
            }

            content.CreateRequestedEvt += name => RunCreateAsync(() => create(name));
            if (sources != null && inspect != null && copy != null)
            {
                content.CopyRequestedEvt += request => RunCreateAsync(() => copy(request, new Progress<string>(content.SetPhase)));
                content.SourceRequestedEvt += name => inspections.Add(InspectAsync(name, ++sourceVersion));
                content.EnableGameCopies(sources);
            }
            if (prototypeLibrary != null && createPrototype != null)
            {
                if (importGame != null)
                    content.ImportGameRequestedEvt += (name, game) => RunCreateAsync(() => importGame(name, game));
                content.PrototypeCreateRequestedEvt += (name, bundle) => RunCreateAsync(() => createPrototype(name, bundle, new Progress<string>(content.SetPhase)));

                content.PrototypePreviewRequestedEvt += bundle =>
                {
                    var preview = ResourcePreviewView.SelectStartingPointAsync(host, bundle);
                    inspections.Add(preview);

                    return preview;
                };

                content.ImportRequestedEvt += () =>
                {
                    var import = ImportAsync();
                    inspections.Add(import);

                    return import;
                };

                content.EnablePrototypes();
            }

            async Task<ResourceBundleDto?> ImportAsync()
            {
                var selected = await host.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Choose an HTML game or prototype", AllowMultiple = false,
                    FileTypeFilter = new[] { new FilePickerFileType("HTML game") { Patterns = new[] { "*.html", "*.htm" } } }
                });

                if (selected.Count == 0)
                    return null;
                using var input = await selected[0].OpenReadAsync();
                using var output = new MemoryStream();
                var buffer = new byte[65536];
                int count;
                while ((count = await input.ReadAsync(buffer, inspectionLifetime.Token)) > 0)
                {
                    if (output.Length + count > ResourceLibraryStore.MaximumFileBytes)
                        throw new InvalidDataException(
                            "The HTML file exceeds the resource size limit.");
                    await output.WriteAsync(buffer.AsMemory(0, count), inspectionLifetime.Token);
                }
                var filename = selected[0].Name;
                var bytes = output.ToArray();
                var token = inspectionLifetime.Token;
                var game = await Task.Run(() => PublishedGameImport.Inspect(filename, bytes, token), token);
                token.ThrowIfCancellationRequested();
                if (game != null)
                {
                    if (importGame == null)
                        throw new InvalidOperationException("Game import is unavailable.");
                    content.SelectPublishedGame(game);

                    return null;
                }
                var bundle = await prototypeLibrary!.ImportHtmlAsync(filename, bytes, token);
                imports.Add(bundle);

                return bundle;
            }

            async Task InspectAsync(string name, int version)
            {
                try
                {
                    if (inspect == null)
                        throw new InvalidOperationException(
                            "Base-game inspection is unavailable.");
                    var source = await inspect(name, inspectionLifetime.Token);
                    if (inspectionLifetime.IsCancellationRequested == false && version == sourceVersion)
                        content.SetCopySource(source);
                }
                catch (OperationCanceledException) when (inspectionLifetime.IsCancellationRequested) { }
                catch (Exception error)
                {
                    if (inspectionLifetime.IsCancellationRequested == false && version == sourceVersion)
                        content.SourceFailed(name, error.Message);
                }
            }

            Task RunCreateAsync(Func<Task> action)
            {
                if (inspectionLifetime.IsCancellationRequested)
                    return Task.CompletedTask;

                creation = CreateAsync(action);

                return creation;
            }

            async Task CreateAsync(Func<Task> action)
            {
                SetBusy(true);
                content.ShowError("");
                content.SetPhase("Creating your game\u2026");
                content.SetBusy(true);

                try
                {
                    await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { }, Avalonia.Threading.DispatcherPriority.Background);

                    await Task.Delay(32);

                    await action();

                    SetBusy(false);
                    Complete();
                }
                catch (Exception failure)
                {
                    content.ShowError(failure.Message);
                }
                finally
                {
                    SetBusy(false);
                    content.SetBusy(false);
                }
            }

            if (dialog != null)
            {
                dialog.Opened += (_, _) => { Resize(); content.FocusName(); };

                dialog.PropertyChanged += (_, change) =>
                {
                    if (change.Property.Name == "ClientSize")
                        Resize();
                };
            }
            content.StepChangedEvt += Resize;

            try
            {
                if (dialog != null)
                    await dialog.ShowOwnedAsync(owner);
                else
                    await completion.Task;
            }
            finally
            {
                inspectionLifetime.Cancel();

                await creation;

                await Task.WhenAll(inspections);
                if (prototypeLibrary != null)
                    foreach (var import in imports)
                        await prototypeLibrary.DiscardAsync(import.Id);
                content.DetachSources();
                if (landing != null)
                    landing.Clear();
                content.Children.Clear();
                foreach (var preview in demoPreviews.Values)
                    preview.Dispose();
                foreach (var preview in previews.Values)
                    preview.Dispose();
            }

            void Resize()
            {
                if (dialog == null)
                {
                    content.MaxWidth = content.IsNaming
                        ? 620
                        : double.PositiveInfinity;

                    content.HorizontalAlignment = content.IsNaming
                        ? HorizontalAlignment.Center
                        : HorizontalAlignment.Stretch;

                    content.VerticalAlignment = content.IsNaming
                        ? VerticalAlignment.Center
                        : VerticalAlignment.Stretch;

                    return;
                }

                dialog.CardWidth = content.IsNaming
                    ? 620
                    : 1520;

                dialog.ScrollContent = content.IsNaming;

                content.Height = content.IsNaming
                    ? double.NaN
                    : Math.Clamp(dialog.ClientSize.Height - 170, 260, 900);
            }
        }

        public static Task NewFromCheckpointAsync(Window owner, Func<string, IProgress<string>, Task> create, string suggestedName)
            => NewCoreAsync(owner, create, suggestedName, "New game from checkpoint", "Choose a name for your new game. The original game will stay unchanged.");

        private static async Task NewCoreAsync(Window owner, Func<string, IProgress<string>, Task> create, string initialName, string title, string description)
        {
            ArgumentNullException.ThrowIfNull(owner);
            ArgumentNullException.ThrowIfNull(create);
            var name = new TextBox { Watermark = "Game name", Text = initialName, MaxLength = 80 };
            AutomationProperties.SetAutomationId(name, "NativeNewGameName");
            var error = Notice();
            var content = new StackPanel { Spacing = 14 };
            content.Children.Add(new TextBlock { Text = description, TextWrapping = TextWrapping.Wrap });
            content.Children.Add(new TextBlock { Text = "Game name", FontWeight = FontWeight.SemiBold });
            content.Children.Add(name);
            content.Children.Add(error);
            var phase = new TextBlock { Text = "Creating game…", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            var loading = new StackPanel { Spacing = 12, IsVisible = false, Margin = new Thickness(0, 8) };
            loading.Children.Add(new OverlaySpinnerView { Width = 38, Height = 38, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center });
            loading.Children.Add(phase);
            loading.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 4 });
            AutomationProperties.SetAutomationId(loading, "NewGameProgress");
            content.Children.Add(loading);
            var progress = new Progress<string>(value => phase.Text = value);
            var dialog = new GameDialogView(title, content, () => false, StudioIcons.CreateGame);
            var save = new Button { Content = StudioIcons.Label("Create game", StudioIcons.ProjectRequest) };
            AutomationProperties.SetAutomationId(save, "NativeNewGameCreate");
            ActionButtonStyle.Green(save);
            dialog.SetFooter(DialogLayout.Editor(DialogLayout.Cancel(dialog.Close), save));

            save.Click += async (_, _) =>
            {
                dialog.Busy = true;
                save.IsEnabled = false;
                name.IsEnabled = false;
                error.Text = "";
                phase.Text = "Preparing game…";
                loading.IsVisible = true;

                try
                {
                    await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { }, Avalonia.Threading.DispatcherPriority.Background);

                    await Task.Delay(32);

                    await create(name.Text
                        ?? "", progress);
                    dialog.Busy = false;
                    dialog.Complete();
                }
                catch (Exception failure)
                {
                    error.Text = failure.Message;
                }
                finally
                {
                    dialog.Busy = false;
                    save.IsEnabled = true;
                    name.IsEnabled = true;
                    loading.IsVisible = false;
                }
            };

            dialog.Opened += (_, _) => { name.Focus(); name.SelectAll(); };
            await dialog.ShowOwnedAsync(owner);
        }

        public static async Task OpenAsync(Window owner, IReadOnlyList<ProjectInfoDto> projects, Func<string, Task> open, IReadOnlyList<string> openNames)
        {
            ArgumentNullException.ThrowIfNull(owner);
            ArgumentNullException.ThrowIfNull(projects);
            ArgumentNullException.ThrowIfNull(openNames);
            ArgumentNullException.ThrowIfNull(open);
            var previews = await LoadPreviewsAsync(projects);
            var content = new OpenGameListView(projects, previews, openNames);
            var dialog = new GameDialogView("Open game", content, () => false, StudioIcons.OpenFolder) { CardWidth = 900 };
            content.MaxHeight = 600;
            content.BusyChangedEvt += busy => dialog.Busy = busy;

            content.OpenRequestedEvt += async name =>
            {
                await open(name);
                dialog.Busy = false;
                dialog.Complete();
            };

            try
            {
                await dialog.ShowOwnedAsync(owner);
            }
            finally
            {
                content.Children.Clear();
                foreach (var preview in previews.Values)
                    preview.Dispose();
            }
        }

        public static async Task SettingsAsync(Window owner, string gameName, Func<string, Task> rename, Func<Task<string>> publish, Func<Task<bool>> deleteGame, string? deleteBlockReason,
            ProjectSessionView? project = null, Func<Window, Task>? showSaves = null)
        {
            ArgumentNullException.ThrowIfNull(owner);
            ArgumentNullException.ThrowIfNull(gameName);
            ArgumentNullException.ThrowIfNull(rename);
            ArgumentNullException.ThrowIfNull(publish);
            ArgumentNullException.ThrowIfNull(deleteGame);
            var name = new TextBox { Text = gameName, MaxLength = 80 };
            AutomationProperties.SetAutomationId(name, "NativeRenameGameName");
            var content = new StackPanel { Spacing = 12 };
            var dialog = new GameDialogView("Game settings", content, () => name.Text != gameName, StudioIcons.Gear);
            var publishButton = Action("Publish", StudioIcons.Upload);
            var manage = Action("Manage saves", StudioIcons.User);
            var save = Action("Rename and reload", StudioIcons.Save);
            ActionButtonStyle.Green(publishButton);
            ActionButtonStyle.Regular(manage);
            ActionButtonStyle.Green(save);
            AutomationProperties.SetAutomationId(manage, "ManageUserSaves");
            manage.IsEnabled = showSaves != null;
            save.IsEnabled = false;
            name.TextChanged += (_, _) => save.IsEnabled = string.IsNullOrWhiteSpace(name.Text) == false && name.Text != gameName;
            var info = Note("");
            AddSection(gameName, StudioIcons.Joystick, Note("Export an HTML game with its editor and data."), publishButton);
            AddSection("User saves", StudioIcons.User, info, manage);
            AddSection("Rename game", StudioIcons.EditorChange, name, save);
            var status = Notice();
            status.IsVisible = false;

            status.PropertyChanged += (_, args) =>
            {
                if (args.Property == TextBlock.TextProperty)
                    status.IsVisible = string.IsNullOrEmpty(status.Text) == false;
            };

            content.Children.Add(status);

            void UpdateSummary()
            {
                var summary = project?.Saves;

                info.Text = summary == null
                    ? "Save details unavailable"
                    : summary.Count == 0
                        ? "No saved progress"
                        : summary.Total + "\nLast saved " + PromptTimestampFormatter.Format(summary.Latest, DateTimeOffset.Now);
            }

            manage.Click += async (_, _) =>
            {
                if (showSaves != null)
                    await showSaves(dialog);
            };

            static Button Action(string title, string icon)
            {
                var button = new Button { Content = StudioIcons.Label(title, icon), Width = 166, VerticalAlignment = VerticalAlignment.Center };
                CenterContents(button);

                return button;
            }

            static TextBlock Note(string text)
                => new() { Text = text, Foreground = Brushes.LightSteelBlue, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

            void AddSection(string title, string icon, Control detail, Button action)
            {
                content.Children.Add(StudioIcons.Title(title, icon, 16));
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 16 };
                row.Children.Add(detail);
                Grid.SetColumn(action, 1);
                row.Children.Add(action);
                content.Children.Add(row);
                content.Children.Add(new Border { Height = 1, Background = StudioTheme.Brush("#334C65"), Margin = new Thickness(0, 4) });
            }

            var delete = new Button { Content = StudioIcons.Label("Delete game", StudioIcons.Bin), IsEnabled = deleteBlockReason == null };
            ActionButtonStyle.DestructiveEntry(delete);
            AutomationProperties.SetAutomationId(delete, "NativeDeleteGame");
            ToolTip.SetShowOnDisabled(delete, true);
            ToolTip.SetTip(delete, deleteBlockReason
                ?? "Move this game and its checkpoints to the system " + GameDeleteDialog.TrashName + ".");
            ActionButtonStyle.Green(save);

            delete.HorizontalAlignment = HorizontalAlignment.Left;
            CenterContents(delete);
            content.Children.Add(DialogLayout.Management(delete));

            delete.Click += async (_, _) =>
            {
                if (dialog.Busy || delete.IsEnabled == false)
                    return;
                dialog.Busy = true;
                content.IsEnabled = false;

                try
                {
                    if (await deleteGame())
                    {
                        dialog.Busy = false;
                        dialog.Complete();
                    }
                }
                catch (Exception failure)
                {
                    status.Text = failure.Message;
                }
                finally
                {
                    dialog.Busy = false;
                    content.IsEnabled = true;
                }
            };

            save.Click += async (_, _) =>
            {
                dialog.Busy = true;
                content.IsEnabled = false;

                try
                {
                    if (name.Text != gameName)
                        await rename(name.Text
                        ?? "");
                    dialog.Busy = false;
                    dialog.Complete();
                }
                catch (Exception failure)
                {
                    status.Text = failure.Message;
                }
                finally
                {
                    dialog.Busy = false;
                    content.IsEnabled = true;
                }
            };

            publishButton.Click += async (_, _) =>
            {
                dialog.Busy = true;
                content.IsEnabled = false;

                try
                {
                    status.Text = await publish();
                }
                catch (Exception failure)
                {
                    status.Text = failure.Message;
                }
                finally
                {
                    dialog.Busy = false;
                    content.IsEnabled = true;
                }
            };

            if (project != null)
            {
                project.SavesUpdatedEvt += UpdateSummary;
                project.RefreshSaves();
            }
            UpdateSummary();

            try { await dialog.ShowOwnedAsync(owner); }
            finally
            {
                if (project != null)
                    project.SavesUpdatedEvt -= UpdateSummary;
            }
        }

        internal static async Task<Dictionary<string, Bitmap>> LoadPreviewsAsync(IReadOnlyList<ProjectInfoDto> projects)
        {
            return await Task.Run(() =>
            {
                var previews = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
                foreach (var project in projects)
                {
                    var bytes = project.CopyPreview();
                    if (bytes == null)
                        continue;

                    try
                    {
                        using var stream = new MemoryStream(bytes, false);

                        var width = bytes.Length >= 24
                            ? ((long)bytes[16] << 24) | ((long)bytes[17] << 16) | ((long)bytes[18] << 8) | bytes[19]
                            : 352;

                        // Never upscale a narrow/portrait capture while decoding a thumbnail.
                        previews.Add(project.Name, Bitmap.DecodeToWidth(stream, (int)Math.Clamp(width, 1, 352)));
                    }
                    catch (Exception error) when (error is ArgumentException or InvalidOperationException or IOException or NullReferenceException)
                    {
                        // Skia's invalid-codec path can throw NullReferenceException for damaged image bytes.
                        _ = Program.ErrorLog.RecordErrorAsync("game-preview", error, projectName: project.Name);
                    }
                }

                return previews;
            });
        }

        private static TextBlock Notice()
            => new() { Foreground = Brushes.LightSalmon, TextWrapping = TextWrapping.Wrap };

        private static void CenterContents(Button button)
        {
            ActionButtonStyle.Regular(button);
        }
    }
}
