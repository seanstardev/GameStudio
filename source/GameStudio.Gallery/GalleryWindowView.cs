using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using GameStudio.App;

namespace GameStudio.Gallery
{
    /// <summary>Coordinates filtering, theme selection and preview rendering for the Gallery.</summary>
    internal sealed class GalleryWindowView : Window
    {
        private readonly IReadOnlyList<GalleryScene> _all = SceneCatalogue.Build();
        private readonly WrapPanel _tiles = new();
        private readonly TextBox _search = new() { Watermark = "Find a view or class", Width = 205 };
        private readonly ComboBox _theme = new() { ItemsSource = StudioTheme.Names, SelectedIndex = 0, Width = 116 };
        private readonly TextBlock _status = Label("Preparing samples…");
        private readonly ListBox _groups = new() { Width = 153, Background = Brushes.Transparent };
        private readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        private readonly GalleryPreviewsUI _previews;
        private readonly CancellationTokenSource _closing = new();
        private static readonly string Pins = Path.Combine(Program.Home, "Favourites.txt");

        private readonly HashSet<string> _pins = new(File.Exists(Pins)
            ? File.ReadAllLines(Pins)
            : Array.Empty<string>());

        private GalleryScene[] _visible = Array.Empty<GalleryScene>();
        private bool _ready;

        public GalleryWindowView()
        {
            _previews = new GalleryPreviewsUI(_all);
            _previews.StatusEvt += text => _status.Text = text;

            Title = "Game Studio   /   UI Gallery";
            Width = 1010;
            Height = 660;
            MinWidth = 740;
            MinHeight = 450;
            FitScreen(this, this);
            Background = StudioTheme.Brush("#0B121D");
            Foreground = Brushes.White;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            var frame = new DockPanel();
            var top = new DockPanel { Margin = new Thickness(16, 14) };
            var actions = ControlExamples.Row(_search, _theme, Action("Refresh", _previews.RequestRefresh), Action("Coverage", () => GalleryCoverageView.Show(this, _all)));
            DockPanel.SetDock(actions, Dock.Right);
            top.Children.Add(actions);
            var title = ControlExamples.Row(StudioBranding.CreateLogo(30), Label("UI Gallery", 19));
            title.HorizontalAlignment = HorizontalAlignment.Left;
            top.Children.Add(title);
            DockPanel.SetDock(top, Dock.Top);
            frame.Children.Add(top);
            _status.Margin = new Thickness(18, 9);
            DockPanel.SetDock(_status, Dock.Bottom);
            frame.Children.Add(_status);
            _groups.ItemsSource = new[] { "All views", "Favourites", "Card overlays", "All overlays" }.Concat(_all.Select(x => x.Group).Distinct()).ToArray();
            _groups.SelectedIndex = 0;
            if (Environment.GetCommandLineArgs().Contains("--checkpoints"))
                _groups.SelectedItem = "Checkpoints";
            if (Environment.GetCommandLineArgs().Contains("--cards"))
                _groups.SelectedItem = "Card overlays";
            DockPanel.SetDock(_groups, Dock.Left);
            frame.Children.Add(_groups);
            _scroll.Content = _tiles;
            frame.Children.Add(_scroll);
            Content = frame;
            _groups.SelectionChanged += (_, _) => Filter();
            _search.TextChanged += (_, _) => Filter();
            ToolTip.SetTip(actions.Children[2], "Regenerate this theme from the current build. Relaunch after source changes.");

            _theme.SelectionChanged += (_, _) =>
            {
                StudioTheme.Select((string)_theme.SelectedItem!);
                _previews.Clear();
                Filter();
            };

            Opened += async (_, _) =>
            {
                try
                {
                    await ControlExamples.PrepareAsync();
                    _ready = true;
                    Filter();
                    if (!Program.Headless)
                        await PopulateAsync();
                }
                catch (OperationCanceledException) when (_closing.IsCancellationRequested) { }
                catch (Exception error)
                {
                    _status.Text = error.Message;
                    File.WriteAllText(Path.Combine(Program.Home, "gallery.log"), error.ToString());
                }
            };

            Closed += (_, _) =>
            {
                _closing.Cancel();
                _previews.Clear();
            };
        }

        internal bool IsPrepared
            => _ready;

        internal int CachedCount
            => _previews.Count;

        internal int SceneCount
            => _all.Count;

        internal string? Status
            => _status.Text;

        internal GalleryScene[] VisibleScenes
            => _visible.ToArray();

        internal Task PopulateAsync()
            => _previews.PopulateAsync(_closing.Token);

        internal void StopPreviewRendering()
            => _closing.Cancel();

        internal void SelectGroup(string group)
            => _groups.SelectedItem = group;

        internal void Search(string query)
            => _search.Text = query;

        internal void SelectTheme(string theme)
            => _theme.SelectedItem = theme;

        internal void ShowCacheSummary()
            => _status.Text = $"{CachedCount} previews    ·    Select a preview to inspect";

        internal static void FitScreen(Window target, Window owner)
        {
            ArgumentNullException.ThrowIfNull(target);
            ArgumentNullException.ThrowIfNull(owner);

            var screen = owner.Screens.ScreenFromWindow(owner)
                ?? owner.Screens.Primary;

            if (screen == null)
                return;
            target.Width = Math.Min(target.Width, screen.WorkingArea.Width / screen.Scaling - 20);
            target.Height = Math.Min(target.Height, screen.WorkingArea.Height / screen.Scaling - 52);
        }

        internal static Button Action(string title, Action click)
        {
            var button = new Button { Content = title, Height = 32, VerticalAlignment = VerticalAlignment.Center };
            button.Click += (_, _) => click();

            return button;
        }

        internal static TextBlock Label(string value, double size = 12)
            => new()
        {
            Text = value, FontSize = size, FontWeight = size >= 13
                ? FontWeight.SemiBold
                : FontWeight.Normal,
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
        };

        private void Filter()
        {
            if (!_ready)
                return;
            var group = _groups.SelectedItem as string;

            var query = _search.Text?.Trim()
                ?? "";

            _visible = _all.Where(x => (group == "All views" || (group == "All overlays" && x.Open != null) || (group == "Card overlays" && x.IsCardOverlay) || group == x.Group || (group == "Favourites" && _pins.Contains(x.Key)))
                && (x.Key + " " + x.Source).Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();

            _tiles.Children.Clear();
            _previews.BeginLayout(_visible);
            _scroll.Offset = default;
            foreach (var scene in _visible)
                _tiles.Children.Add(Tile(scene));
            if (_visible.Length == 0)
                _tiles.Children.Add(new TextBlock { Text = group == "Favourites"
                    ? "Use the star on a tile to keep it here."
                    : "No matching views.", Margin = new Thickness(20) });
        }

        private Control Tile(GalleryScene scene)
        {
            var image = new Image { Stretch = Stretch.Uniform };
            _previews.Attach(scene, image);
            var visual = new Grid { Background = StudioTheme.Brush("#0B121D"), Height = 120 };
            visual.Children.Add(image);
            var content = new StackPanel { Width = 240, Spacing = 7 };
            content.Children.Add(visual);
            content.Children.Add(Label(scene.Name, 13));
            var info = Label($"{scene.Group}    ·    {scene.Width} × {scene.Height}");
            info.Foreground = StudioTheme.Brush("#B7C8DF");
            content.Children.Add(info);

            var button = new Button
            {
                Content = content, Padding = new Thickness(9), HorizontalContentAlignment = HorizontalAlignment.Stretch
            };

            ToolTip.SetTip(button, scene.Source + "    ·    Open at actual size");

            button.Click += (_, _) =>
            {
                var window = new SceneInspectorView(_visible, scene);
                FitScreen(window, this);
                window.Show(this);
            };

            var pin = Action(_pins.Contains(scene.Key)
                 ? "★"
                 : "☆", () =>
            {
                if (!_pins.Add(scene.Key))
                    _pins.Remove(scene.Key);

                try { File.WriteAllLines(Pins, _pins); }
                catch (IOException error) { _status.Text = error.Message; }
                var offset = _scroll.Offset;
                Filter();
                _scroll.Offset = offset;
            });

            pin.HorizontalAlignment = HorizontalAlignment.Right;
            pin.VerticalAlignment = VerticalAlignment.Bottom;
            pin.Margin = new Thickness(0, 0, 8, 8);
            ToolTip.SetTip(pin, "Toggle favourite");
            var tile = new Grid { Margin = new Thickness(6) };
            tile.Children.Add(button);
            tile.Children.Add(pin);

            return tile;
        }

    }
}
