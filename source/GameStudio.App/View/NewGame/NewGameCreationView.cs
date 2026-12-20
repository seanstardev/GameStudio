using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Collects the name and starting material for a new game.</summary>
    internal sealed class NewGameCreationView : Grid
    {
        private readonly TextBox _name = new() { Watermark = "Game name", MaxLength = 80, Height = 46, FontSize = 16, CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10), Background = StudioTheme.Brush("#0B1625") };
        private readonly Grid _choices = new() { ColumnSpacing = 14, RowSpacing = 14 };
        private readonly Grid _starting = new() { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 16 };
        private readonly StackPanel _naming = new() { Spacing = 16, IsVisible = false };
        private readonly TextBlock _startingPoint = Copy("An empty template for your next game.", 13);
        private readonly Border[] _panels = new Border[5];
        private readonly TextBlock?[] _routeStatus = new TextBlock?[5];

        private readonly Button _import = ChoiceButton();

        private ResourceBundleDto? _prototype;
        private PublishedGameImport? _published;
        public event Func<string, PublishedGameImport, Task>? ImportGameRequestedEvt;
        private string[] _gameNames = Array.Empty<string>();
        public event Func<ResourceBundleDto, Task<bool>>? PrototypePreviewRequestedEvt;
        public event Func<Task<ResourceBundleDto?>>? ImportRequestedEvt;
        public event Func<string, ResourceBundleDto, Task>? PrototypeCreateRequestedEvt;
        public event Action<bool>? BusyChangedEvt;
        private readonly Button _create = new() { Content = StudioIcons.Label("Create game", StudioIcons.CreateGame), MinWidth = 132 };
        private readonly Button _leave = ActionButtonStyle.CreateBack("NewGameCancel");
        private readonly Button _back = new() { Content = StudioIcons.Label("Back", StudioIcons.LeftArrow), MinWidth = 92, IsVisible = false };
        private readonly TextBlock _summary = Copy("", 12);
        private readonly TextBlock _error = new() { Foreground = Brushes.LightSalmon, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        private readonly StackPanel _progress = new() { Orientation = Orientation.Horizontal, Spacing = 9, IsVisible = false };
        private readonly TextBlock _phase = Copy("Creating your game\u2026", 12);
        private readonly CheckBox _includeProgress = new() { Content = "Include saved progress", IsChecked = true, IsVisible = false };
        private readonly StackPanel _sourceLoading = new() { Orientation = Orientation.Horizontal, Spacing = 8, IsVisible = false };
        private NewGameSourcesModel? _sources;
        private ProjectCopySourceDto? _copySource;
        private string? _baseGame;
        private string? _suggestedName;
        private Action? _refreshGames;
        private TextBlock? _gameRouteStatus;
        private bool _busy;
        private int _selected = -1;
        private int _columns;
        private bool _returnToLanding;
        private readonly Grid _footer = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 14, Margin = new Thickness(0, 16, 0, 0) };
        private readonly bool _showSourceSelector;
        private DemoGameDto? _demo;
        public event Func<DemoGameDto, string, Task>? DemoRequestedEvt;

        public event Func<string, Task>? CreateRequestedEvt;
        public event Func<ProjectCopyRequestDto, Task>? CopyRequestedEvt;
        public event Action<string>? SourceRequestedEvt;
        public event Action? CancelRequestedEvt;
        public event Action? StepChangedEvt;
        public bool IsNaming { get; private set; }
        public bool HasDraft
            => string.IsNullOrWhiteSpace(_name.Text) == false;

        public NewGameCreationView(IReadOnlyList<ProjectInfoDto> projects, IReadOnlyDictionary<string, Bitmap> previews,
            IReadOnlyList<ResourceBundleDto> resources)
            : this(projects, previews, resources, null, null)
        {
        }

        public NewGameCreationView(IReadOnlyList<ProjectInfoDto> projects, IReadOnlyDictionary<string, Bitmap> previews,
            IReadOnlyList<ResourceBundleDto> resources, IReadOnlyList<DemoGameDto>? demos,
            IReadOnlyDictionary<string, Bitmap>? demoPreviews)
        {
            ArgumentNullException.ThrowIfNull(projects);
            ArgumentNullException.ThrowIfNull(previews);
            ArgumentNullException.ThrowIfNull(resources);
            if (demos != null)
                ArgumentNullException.ThrowIfNull(demoPreviews);
            if (projects.Any(item => item == null) || resources.Any(item => item == null))
                throw new ArgumentException(
                    "Starting-point lists must not contain null entries.");
            _showSourceSelector = demos is { Count: > 0 } && projects.Count > 0 && HasHtmlResources(resources);
            _gameNames = projects.Select(project => project.Name).ToArray();

            base.RowDefinitions = new RowDefinitions("*,Auto,Auto");
            _error.Margin = new Thickness(0, 16, 0, 0);
            AutomationProperties.SetAutomationId(this, "NewGameCreation");
            AutomationProperties.SetAutomationId(_name, "NativeNewGameName");
            AutomationProperties.SetName(_name, "Game name");
            _starting.Children.Add(new TextBlock { Text = "Choose your starting point", FontSize = 18, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
            AutomationProperties.SetAutomationId(_starting, "NewGameStartingPoint");
            base.Children.Add(_starting);
            _naming.Children.Add(new TextBlock { Text = "Name your game", FontSize = 18, FontWeight = FontWeight.SemiBold });
            _naming.Children.Add(_startingPoint);
            _naming.Children.Add(new TextBlock { Text = "Game name", FontWeight = FontWeight.SemiBold });
            _naming.Children.Add(_name);
            AutomationProperties.SetAutomationId(_includeProgress, "NewGameIncludeProgress");
            _naming.Children.Add(_includeProgress);
            _sourceLoading.Children.Add(new OverlaySpinnerView { Width = 18, Height = 18 });
            _sourceLoading.Children.Add(Copy("Checking game\u2026", 12));
            _naming.Children.Add(_sourceLoading);
            AutomationProperties.SetAutomationId(_naming, "NewGameNaming");
            base.Children.Add(_naming);

            _panels[0] = Panel(0, "Start fresh", StudioIcons.CreateGame,
                "An empty template for your next game.", Fresh(), false);

            _panels[1] = Panel(1, "Use an existing game", StudioIcons.Joystick,
                "Create a separate game based on an existing game.", Games(projects.ToArray(), previews), false);

            _panels[2] = Panel(2, "Use a resource", StudioIcons.ResourceTiles,
                "Build an HTML game from your proof of concept.", ResourceChoices(resources.ToArray()), true);

            _panels[3] = Panel(3, "Import HTML", StudioIcons.HtmlFile,
                "Import a Game Studio game or an HTML prototype.", Import(), true);

            if (demos != null)
            {
                _panels[2].IsVisible = HasHtmlResources(resources);
                _panels[1].IsVisible = projects.Count > 0;
                if (demos.Count > 0)
                {
                    _panels[4] = Panel(4, "Use an existing demo", StudioIcons.Demo,
                        "Make a game of your own from a demo.", Demos(demos, demoPreviews!), false);

                    _panels[4].IsVisible = _showSourceSelector == false;
                }
            }
            foreach (var panel in _panels.Where(panel => panel != null))
                _choices.Children.Add(panel);

            AutomationProperties.SetAutomationId(_choices, "NewGameChoices");
            Grid.SetRow(_choices, 1);
            _starting.Children.Add(_choices);
            Grid.SetRow(_error, 1);
            base.Children.Add(_error);
            var status = new StackPanel { Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
            status.Children.Add(_summary);
            _progress.Children.Add(new OverlaySpinnerView { Width = 20, Height = 20 });
            _progress.Children.Add(_phase);
            status.Children.Add(_progress);
            _footer.Children.Add(status);
            var actions = DialogLayout.Management(null, _leave, _back, _create);
            ActionButtonStyle.Neutral(_back);
            ActionButtonStyle.Green(_create);
            _leave.Click += (_, _) => CancelRequestedEvt?.Invoke();
            _back.Click += (_, _) => SetStep(false);

            _create.Click += async (_, _) =>
            {
                if (_busy == false && IsNaming && _selected == 0 && CreateRequestedEvt != null)
                    await CreateRequestedEvt(_name.Text?.Trim()
                        ?? "");
                else if (_busy == false && IsNaming && _selected == 1 && _copySource != null && CopyRequestedEvt != null && IsOpen(_copySource.Name) == false)
                    await CopyRequestedEvt(new ProjectCopyRequestDto(_copySource, _name.Text?.Trim()
                        ?? "", _includeProgress.IsChecked == true && _copySource.HasSavedProgress));
                else if (_busy == false && IsNaming && _selected == 3 && _published != null && ImportGameRequestedEvt != null)
                    await ImportGameRequestedEvt(_name.Text?.Trim()
                        ?? "", _published);
                else if (_busy == false && IsNaming && _selected is 2 or 3 && _prototype != null && PrototypeCreateRequestedEvt != null)
                    await PrototypeCreateRequestedEvt(_name.Text?.Trim()
                        ?? "", _prototype);
                else if (_busy == false && IsNaming && _selected == 4 && _demo != null && DemoRequestedEvt != null)
                    await DemoRequestedEvt(_demo, _name.Text?.Trim()
                        ?? "");
            };

            AutomationProperties.SetAutomationId(_create, "NativeNewGameCreate");
            AutomationProperties.SetAutomationId(_leave, "NewGameCancel");
            AutomationProperties.SetAutomationId(_back, "NewGameBack");
            Grid.SetColumn(actions, 1);
            _footer.Children.Add(actions);
            Grid.SetRow(_footer, 2);
            base.Children.Add(_footer);
            _name.TextChanged += (_, _) => UpdateCreate();
            base.SizeChanged += (_, _) => Reflow();
            Reflow();
            Choose(-1, "Choose a starting point for your new game.");
            SetStep(false);
        }

        public void FocusName()
        {
            if (IsNaming)
            {
                _name.Focus();
                _name.SelectAll();
            }
        }

        private void SetStep(bool naming)
        {
            if (_busy)
                return;

            IsNaming = naming;
            _starting.IsVisible = naming == false;
            _naming.IsVisible = naming;
            _back.IsVisible = naming;
            _create.IsVisible = naming;
            UpdateFooter();

            _create.Content = _selected == 3 && _published != null
                ? StudioIcons.Label("Import game", StudioIcons.HtmlFile)
                : StudioIcons.Label("Create game", StudioIcons.CreateGame);

            _startingPoint.Text = _selected switch
            {
                0 => "Starting fresh with an empty game template.",
                1 => "Starting from " + _baseGame + ". The original game won't be changed.",
                3 when _published != null => "Game Studio game recognised. Import " + _published.Name
                    + " as a fully editable copy with its saved Data. History and player progress start fresh. The original file stays unchanged.",
                2 or 3 => "Starting from " + _prototype?.Name + ". An agent will port this prototype into your new game.",
                4 => "Starting from demo " + _demo?.Name + ". The original demo won't be changed.",
                _ => "Choose a starting point for your new game."
            };

            ShowError("");
            UpdateCreate();
            StepChangedEvt?.Invoke();
            FocusName();
        }

        public void EnableGameCopies(NewGameSourcesModel sources)
        {
            ArgumentNullException.ThrowIfNull(sources);
            if (_sources != null)
                throw new InvalidOperationException(
                    "Game sources are already connected.");
            _sources = sources;
            _sources.ChangedEvt += SourcesChanged;
            if (_gameRouteStatus != null)
            {
                _gameRouteStatus.Text = "Ready to create";
                _gameRouteStatus.Foreground = StudioTheme.Brush("#67DBF2");
            }
            SourcesChanged();
        }

        public void DetachSources()
        {
            if (_sources != null)
                _sources.ChangedEvt -= SourcesChanged;
            _sources = null;
        }

        public void EnablePrototypes()
        {
            _import.IsEnabled = true;
            foreach (var index in new[] { 2, 3 })
                if (_routeStatus[index] is { } status)
                {
                    status.Text = index == 3
                        ? "Choose a file"
                        : "Preview to choose";

                    status.Foreground = StudioTheme.Brush("#67DBF2");
                }

            _import.Click += async (_, _) =>
            {
                if (_busy || ImportRequestedEvt == null)
                    return;
                SetBusy(true);
                SetPhase("Checking HTML file\u2026");

                try
                {
                    var prototype = await ImportRequestedEvt();
                    if (prototype != null)
                        await SelectPrototypeAsync(prototype, 3);
                }
                catch (Exception error)
                {
                    ShowError(error.Message);
                }
                finally
                {
                    SetBusy(false);
                }
            };
        }

        public void SelectPublishedGame(PublishedGameImport game)
        {
            ArgumentNullException.ThrowIfNull(game);
            _prototype = null;
            _published = game;
            SuggestName(game.Name);
            SetBusy(false);
            Choose(3, "Game Studio game recognised.");
            SetStep(true);
        }

        private void SuggestName(string name)
        {
            if (string.IsNullOrWhiteSpace(_name.Text) || _name.Text == _suggestedName)
            {
                _suggestedName = _gameNames.Contains(name, StringComparer.OrdinalIgnoreCase)
                    ? ProjectNamePolicy.SuggestCopyName(name, _gameNames)
                    : name;

                _name.Text = _suggestedName;
            }
        }

        private async Task SelectPrototypeAsync(ResourceBundleDto prototype, int selected)
        {
            if (PrototypePreviewRequestedEvt == null)
                return;
            Choose(-1, "Choose a starting point for your new game.");
            SetBusy(true);
            SetPhase("Opening prototype preview\u2026");

            try
            {
                if (await PrototypePreviewRequestedEvt(prototype) == false)
                    return;
                _prototype = prototype;
                SuggestName(prototype.Name);
                SetBusy(false);
                Choose(selected, "Starting from " + prototype.Name + ".");
                SetStep(true);
            }
            catch (Exception error)
            {
                ShowError(error.Message);
            }
            finally
            {
                SetBusy(false);
            }
        }

        public void SetCopySource(ProjectCopySourceDto source)
        {
            ArgumentNullException.ThrowIfNull(source);
            if (_selected != 1 || _baseGame != source.Name || IsOpen(source.Name))
                return;
            _copySource = source;
            _sourceLoading.IsVisible = false;
            _includeProgress.IsChecked = true;
            _includeProgress.IsVisible = source.HasSavedProgress;
            if (string.IsNullOrWhiteSpace(_name.Text) || _name.Text == _suggestedName)
            {
                _suggestedName = source.SuggestedName;
                _name.Text = _suggestedName;
                FocusName();
            }
            _summary.Text = "Starting from " + source.Name + ". The original game won't be changed.";
            UpdateCreate();
        }

        public void SourceFailed(string name, string message)
        {
            if (_selected != 1 || _baseGame != name)
                return;
            _sourceLoading.IsVisible = false;
            ShowError(message);
            UpdateCreate();
        }

        public void SetPhase(string message)
            => _phase.Text = message;

        private bool IsOpen(string name)
            => _sources?.OpenGames.Contains(name, StringComparer.OrdinalIgnoreCase) == true;

        private void SourcesChanged()
        {
            if (_baseGame != null && IsOpen(_baseGame))
            {
                _baseGame = null;
                _copySource = null;
                _includeProgress.IsVisible = false;
                _sourceLoading.IsVisible = false;
                if (_selected == 1)
                {
                    _summary.Text = "Choose a closed game to use as your starting point.";
                    SetStep(false);
                }
            }
            _refreshGames?.Invoke();
            UpdateCreate();
        }

        public void SetBusy(bool busy)
        {
            _busy = busy;
            BusyChangedEvt?.Invoke(busy);
            _name.IsEnabled = busy == false;
            _choices.IsEnabled = busy == false;
            _leave.IsEnabled = busy == false;
            _back.IsEnabled = busy == false;
            _progress.IsVisible = busy;
            UpdateFooter();
            UpdateCreate();
        }

        public void ShowError(string message)
        {
            ArgumentNullException.ThrowIfNull(message);
            _error.Text = message;
            _error.IsVisible = message.Length > 0;
        }

        private static Button ChoiceButton()
            => new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center,
                CornerRadius = new CornerRadius(12), Background = Brushes.Transparent, BorderThickness = new Thickness(0)
            };

        private Control Fresh()
        {
            var body = new StackPanel { Spacing = 14, MinHeight = 248, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            body.Children.Add(Artwork(StudioIcons.Joystick));
            body.Children.Add(new TextBlock { Text = "A blank canvas", FontSize = 24, FontWeight = FontWeight.SemiBold, TextAlignment = TextAlignment.Center });
            var hint = Copy("Add your ideas with an agent.", 13);
            hint.TextAlignment = TextAlignment.Center;
            body.Children.Add(hint);
            var button = ChoiceButton();
            button.Content = body;

            button.Click += (_, _) =>
            {
                Choose(0, "An empty game, ready for your ideas.");
                SetStep(true);
            };

            AutomationProperties.SetAutomationId(button, "NewGameFresh");

            return button;
        }

        private Control Games(IReadOnlyList<ProjectInfoDto> projects, IReadOnlyDictionary<string, Bitmap> previews)
        {
            var body = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
            var filter = Search("Search games");
            filter.IsVisible = false;
            var rows = new StackPanel { Spacing = 8 };
            body.Children.Add(filter);
            var list = Scroll(rows, "NewGamePanelContent-1");
            Grid.SetRow(list, 1);
            body.Children.Add(list);
            _refreshGames = Refresh;
            filter.TextChanged += (_, _) => Refresh();
            Refresh();

            return body;

            void Refresh()
            {
                rows.Children.Clear();
                foreach (var project in projects.Where(item => item.Name.Contains(filter.Text
                    ?? "", StringComparison.OrdinalIgnoreCase)).Take(12))
                {
                    previews.TryGetValue(project.Name, out var preview);
                    var button = new OpenGameItemView(project, preview, false, true);
                    if (_sources != null)
                        button.SetCopyAvailability(IsOpen(project.Name) == false);

                    button.BorderBrush = StudioTheme.Brush(_baseGame == project.Name
                        ? "#67DBF2"
                        : "#334C65");

                    button.Click += (_, _) =>
                    {
                        if (_busy || IsOpen(project.Name))
                            return;
                        if (_selected == 1 && _baseGame == project.Name && _copySource != null)
                        {
                            SetStep(true);

                            return;
                        }
                        _baseGame = project.Name;
                        _copySource = null;
                        _includeProgress.IsVisible = false;
                        ShowError("");
                        Choose(1, "Starting from " + project.Name + ".");
                        _sourceLoading.IsVisible = _sources != null;
                        Refresh();
                        SetStep(true);
                        SourceRequestedEvt?.Invoke(project.Name);
                    };

                    rows.Children.Add(button);
                }
                if (rows.Children.Count == 0)
                    rows.Children.Add(Copy(projects.Count == 0
                        ? "Your games will appear here."
                        : "No matching games.", 12));
            }
        }

        private Control ResourceChoices(IReadOnlyList<ResourceBundleDto> resources)
        {
            var body = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
            var filter = Search("Search HTML resources");
            filter.IsVisible = false;
            var rows = new StackPanel { Spacing = 8 };
            body.Children.Add(filter);
            var list = Scroll(rows, "NewGamePanelContent-2");
            Grid.SetRow(list, 1);
            body.Children.Add(list);
            filter.TextChanged += (_, _) => Refresh();
            Refresh();

            return body;

            void Refresh()
            {
                rows.Children.Clear();
                foreach (var resource in resources.Where(item => item.Scope == "Global"
                    && item.Files.Any(file => file.MediaType == "text/html" || System.IO.Path.GetExtension(file.Name).ToLowerInvariant() is ".html" or ".htm")
                    && item.Name.Contains(filter.Text
                    ?? "", StringComparison.OrdinalIgnoreCase)).Take(12))
                {
                    var words = new ResourceItemDetailsView(resource);
                    var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 12 };
                    row.Children.Add(new ResourceThumbnailView(resource, width: 72, height: 62));
                    Grid.SetColumn(words, 1);
                    row.Children.Add(words);
                    var button = new Button { Content = row, Padding = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, MinHeight = 86, CornerRadius = new CornerRadius(10) };
                    AutomationProperties.SetAutomationId(button, "NewGameResource-" + resource.Id);

                    button.Click += async (_, _) =>
                    {
                        if (_busy)
                            return;
                        if (PrototypePreviewRequestedEvt != null)
                        {
                            await SelectPrototypeAsync(resource, 2);

                            // Only this row's artwork can have changed while the preview was open.
                            row.Children[0] = new ResourceThumbnailView(resource, width: 72, height: 62);
                        }
                        else
                            Choose(2, "Preview " + resource.Name + " to use it as a starting point.");
                    };

                    rows.Children.Add(button);
                }
                if (rows.Children.Count == 0)
                {
                    var empty = new StackPanel { Spacing = 15, Margin = new Thickness(8, 28) };
                    empty.Children.Add(StudioIcons.Create(StudioIcons.HtmlFile, StudioTheme.Brush("#7895B4"), 42));
                    empty.Children.Add(Copy("Your global HTML games will appear here.", 13));
                    rows.Children.Add(empty);
                }
            }
        }

        private Control Import()
        {
            var body = new StackPanel { Spacing = 14, MinHeight = 248, VerticalAlignment = VerticalAlignment.Center };
            body.Children.Add(Artwork(StudioIcons.HtmlFile));
            body.Children.Add(new TextBlock { Text = "Your HTML file", TextWrapping = TextWrapping.Wrap, FontSize = 24, FontWeight = FontWeight.SemiBold, TextAlignment = TextAlignment.Center });
            var hint = Copy("Choose an HTML file to import.", 13);
            hint.TextAlignment = TextAlignment.Center;
            body.Children.Add(hint);
            _import.Content = body;
            _import.IsEnabled = false;
            AutomationProperties.SetName(_import, "Import HTML");
            AutomationProperties.SetAutomationId(_import, "NewGameImportHtml");

            return _import;
        }

        private Border Panel(int index, string title, string icon, string description, Control content, bool preview)
        {
            var heading = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 14, Height = 90 };
            var artwork = NewGameHeaderArtwork.Background(index);
            Grid.SetRowSpan(artwork, 3);
            heading.Children.Add(artwork);
            var titleRow = StudioIcons.Label(title, icon, 22, 10);
            foreach (var text in titleRow.Children.OfType<StudioCaptionView>())
            {
                text.IsHeading = true;
                text.FontSize = 18;
                text.FontWeight = FontWeight.SemiBold;
            }
            AutomationProperties.SetAutomationId(titleRow, "NewGameCardHeading-" + index);
            heading.Children.Add(titleRow);
            var explanation = Copy(description, 13);
            Grid.SetRow(explanation, 1);
            heading.Children.Add(explanation);
            var separator = new Border { Height = 1, Margin = new Thickness(-18, 0), Background = StudioTheme.Brush("#334C65"), Opacity = 0.65 };
            Grid.SetRow(separator, 2);
            heading.Children.Add(separator);
            var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 16 };
            layout.Children.Add(heading);
            if (_showSourceSelector && index is 1 or 4)
                content = WithSourceSelector(content, index == 4);

            Grid.SetRow(content, 1);
            layout.Children.Add(content);

            var status = new StudioCaptionView { Text = index == 3
                    ? "Choose a file"
                    : preview
                        ? "Preview to choose"
                        : "Ready to create", FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.Brush("#67DBF2") };

            var foot = new Border
            {
                Child = status,
                Background = StudioTheme.Brush("#183447"), CornerRadius = new CornerRadius(6), Padding = new Thickness(9, 5), HorizontalAlignment = HorizontalAlignment.Left
            };

            _routeStatus[index] = status;

            Control footer = foot;
            if (index == 1)
            {
                _gameRouteStatus = status;
                var line = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
                line.Children.Add(foot);

                var note = new StudioCaptionView
                {
                    Text = "The original game won't be changed.", FontSize = 11,
                    Foreground = StudioTheme.Brush("#9AB1CC"), TextTrimming = TextTrimming.CharacterEllipsis
                };

                ToolTip.SetTip(note, note.Text);
                Grid.SetColumn(note, 1);
                line.Children.Add(note);
                footer = line;
            }
            Grid.SetRow(footer, 2);
            layout.Children.Add(footer);

            layout.Margin = new Thickness(18);

            var panel = new Border { Child = index is 1 or 2 or 4
                    ? layout
                    : Scroll(layout, "NewGamePanelContent-" + index), CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), ClipToBounds = true };

            if (index is 0 or 3)
                panel.SizeChanged += (_, _) => layout.MinHeight = Math.Max(0, panel.Bounds.Height - 38);

            AutomationProperties.SetAutomationId(panel, "NewGameRoute-" + index);

            return panel;
        }

        private void Choose(int selected, string summary)
        {
            _selected = selected;
            if (selected != 1)
            {
                _baseGame = null;
                _copySource = null;
                _includeProgress.IsVisible = false;
                _sourceLoading.IsVisible = false;
                _refreshGames?.Invoke();
            }
            if (selected != 4)
                _demo = null;
            if (selected != 3)
                _published = null;
            if (selected is not (2 or 3))
                _prototype = null;
            _summary.Text = summary;
            for (var index = 0; index < _panels.Length; index++)
            {
                if (_panels[index] == null)
                    continue;

                _panels[index].Background = StudioTheme.Brush(index == selected
                    ? "#142E42"
                    : "#0D1725");

                _panels[index].BorderBrush = StudioTheme.Brush(index == selected
                    ? "#67DBF2"
                    : "#334C65");
            }
            UpdateCreate();
        }

        private void UpdateCreate()
            => _create.IsEnabled = _busy == false && IsNaming && string.IsNullOrWhiteSpace(_name.Text) == false
                && (_selected == 0 || _selected == 1 && _copySource != null && IsOpen(_copySource.Name) == false
                    || _selected is 2 or 3 && _prototype != null
                    || _selected == 3 && _published != null && ImportGameRequestedEvt != null || _selected == 4 && _demo != null);

        public static bool HasHtmlResources(IReadOnlyList<ResourceBundleDto> resources)
            => resources.Any(item => item.Scope == "Global" && item.Files.Any(file => file.MediaType == "text/html"
                || System.IO.Path.GetExtension(file.Name).ToLowerInvariant() is ".html" or ".htm"));

        public void EnableReturnToLanding()
        {
            _returnToLanding = true;
            UpdateFooter();
        }

        private void UpdateFooter()
        {
            _leave.IsVisible = _returnToLanding && IsNaming == false;
            _summary.IsVisible = _leave.IsVisible && _busy == false;
            _footer.IsVisible = IsNaming || _busy || _leave.IsVisible;
        }

        public void PreferDemos()
            => SwitchSource(true);

        private Control Demos(IReadOnlyList<DemoGameDto> demos, IReadOnlyDictionary<string, Bitmap> previews)
        {
            var body = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 10 };
            var filter = Search("Search demos");
            var rows = new StackPanel { Spacing = 8 };
            body.Children.Add(filter);
            var scroll = Scroll(rows, "NewGameDemoList");
            Grid.SetRow(scroll, 1);
            body.Children.Add(scroll);
            filter.TextChanged += (_, _) => Refresh();
            Refresh();

            return body;

            void Refresh()
            {
                rows.Children.Clear();
                foreach (var demo in demos.Where(item => item.Name.Contains(filter.Text
                    ?? "", StringComparison.OrdinalIgnoreCase)))
                {
                    previews.TryGetValue(demo.Name, out var preview);
                    var info = new ProjectInfoDto(demo.Name, demo.CreatedAt, demo.ModifiedAt, demo.Bytes);
                    var row = new OpenGameItemView(info, preview, false, true);

                    row.Click += (_, _) =>
                    {
                        if (_busy || DemoRequestedEvt == null)
                            return;

                        _demo = demo;
                        if (string.IsNullOrWhiteSpace(_name.Text) || _name.Text == _suggestedName)
                        {
                            _suggestedName = _gameNames.Contains(demo.Name, StringComparer.OrdinalIgnoreCase)
                                ? ProjectNamePolicy.SuggestCopyName(demo.Name, _gameNames)
                                : demo.Name;

                            _name.Text = _suggestedName;
                        }
                        Choose(4, "Starting from demo " + demo.Name + ".");
                        SetStep(true);
                    };

                    rows.Children.Add(row);
                }
                if (rows.Children.Count == 0)
                    rows.Children.Add(Copy("No matching demos.", 12));
            }
        }

        private Grid WithSourceSelector(Control content, bool demo)
        {
            var body = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 10 };
            var choices = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 4 };
            var games = SegmentedChoiceStyle.Create("Games");
            var demos = SegmentedChoiceStyle.Create("Demos");
            SegmentedChoiceStyle.Select(games, demo == false);
            SegmentedChoiceStyle.Select(demos, demo);
            games.Click += (_, _) => SwitchSource(false);
            demos.Click += (_, _) => SwitchSource(true);
            choices.Children.Add(games);
            Grid.SetColumn(demos, 1);
            choices.Children.Add(demos);

            body.Children.Add(new Border
            {
                Child = choices, Padding = new Thickness(3), CornerRadius = new CornerRadius(8),
                Background = StudioTheme.Brush("#07101E"),
                BorderBrush = StudioTheme.Brush("#33465F"), BorderThickness = new Thickness(1)
            });

            Grid.SetRow(content, 1);
            body.Children.Add(content);

            return body;
        }

        private void SwitchSource(bool demo)
        {
            if (_busy || _showSourceSelector == false || _panels[4].IsVisible == demo)
                return;

            Choose(-1, "Choose a starting point for your new game.");
            ShowError("");
            _panels[1].IsVisible = demo == false;
            _panels[4].IsVisible = demo;
            _columns = 0;
            Reflow();
        }

        private void Reflow()
        {
            var panels = new[] { 0, 1, 4, 2, 3 }
                .Select(index => _panels[index]).Where(panel => panel != null && panel.IsVisible).ToList();

            var columns = base.Bounds.Width >= 1040
                ? Math.Min(4, panels.Count)
                : base.Bounds.Width >= 620
                    ? Math.Min(2, panels.Count)
                    : 1;

            if (columns == _columns)
                return;

            _columns = Math.Max(1, columns);
            _choices.ColumnDefinitions = new ColumnDefinitions(string.Join(",", Enumerable.Repeat("*", _columns)));
            _choices.RowDefinitions = new RowDefinitions(string.Join(",", Enumerable.Repeat("*", (panels.Count + _columns - 1) / _columns)));
            for (var index = 0; index < panels.Count; index++)
            {
                Grid.SetColumn(panels[index], index % _columns);
                Grid.SetRow(panels[index], index / _columns);
                Grid.SetColumnSpan(panels[index], _columns == 2 && panels.Count == 3 && index == 2
                    ? 2
                    : 1);
            }
        }

        private static TextBlock Copy(string text, double size)
            => new() { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, Foreground = StudioTheme.Brush("#9AB1CC") };

        private static TextBox Search(string watermark)
            => new() { Watermark = watermark, MinHeight = 40, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8), Background = StudioTheme.Brush("#0B1625") };

        private static ThinScrollView Scroll(Control content, string id)
        {
            var scroll = new ThinScrollView(content, Orientation.Vertical);
            AutomationProperties.SetAutomationId(scroll.Viewer, id);
            AutomationProperties.SetAutomationId(scroll.Rail, id + "Rail");

            return scroll;
        }

        private static Border Artwork(string icon)
            => new() { Width = 92, Height = 92, HorizontalAlignment = HorizontalAlignment.Center, CornerRadius = new CornerRadius(24), Background = StudioTheme.Brush("#183447"), BorderBrush = StudioTheme.Brush("#334C65"), BorderThickness = new Thickness(1), Child = StudioIcons.Create(icon, StudioTheme.Brush("#9AC8DF"), 48) };
    }
}
