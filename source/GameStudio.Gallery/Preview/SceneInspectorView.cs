using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GameStudio.App;
using static GameStudio.Gallery.GalleryWindowView;

namespace GameStudio.Gallery
{
    /// <summary>Displays a selected sample and lets the developer navigate between scenes.</summary>
    internal sealed class SceneInspectorView : Window
    {
        private readonly GalleryScene[] _list;
        private readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        private readonly TextBlock _caption = Label("");
        private readonly ComboBox _size = new() { ItemsSource = new[] { "Original", "Narrow", "Medium", "Fill window", "Fit image", "200% image" }, SelectedIndex = 0, Width = 130 };
        private readonly Button _open;
        private int _index;
        private Bitmap? _bitmap;
        private bool _switching;

        public SceneInspectorView(GalleryScene[] list, GalleryScene scene)
        {
            _list = list
                ?? throw new ArgumentNullException(nameof(list));

            _index = Array.IndexOf(list, scene);
            Width = Math.Clamp(scene.Width + 60, 710, 1130);
            Height = Math.Clamp(scene.Height + 106, 360, 730);
            MinWidth = 585;
            MinHeight = 275;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = StudioTheme.Brush("#0B121D");
            _open = Action("Open live", async () => await OpenAsync());
            var actions = ControlExamples.Row(Action("Previous", () => Move(-1)), Action("Next", () => Move(1)), _size, _open);
            actions.Margin = new Thickness(10);
            _caption.Margin = new Thickness(16, 6);
            var page = new DockPanel();
            DockPanel.SetDock(actions, Dock.Top);
            page.Children.Add(actions);
            DockPanel.SetDock(_caption, Dock.Bottom);
            page.Children.Add(_caption);
            page.Children.Add(_scroll);
            Content = page;

            _size.SelectionChanged += (_, _) =>
            {
                if (!_switching)
                    Present();
            };

            KeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                    Close();
                if (e.KeyModifiers == KeyModifiers.Alt && e.Key is Key.Left or Key.Right)
                    Move(e.Key == Key.Right
                        ? 1
                        : -1);
            };

            Opened += (_, _) => Present();
            Closed += (_, _) => ClearPreview();
        }

        private void Move(int delta)
        {
            _index = (_index + delta + _list.Length) % _list.Length;
            _switching = true;
            _size.SelectedIndex = 0;
            _switching = false;
            Present();
        }

        private void ClearPreview()
        {
            _scroll.Content = null;
            _bitmap?.Dispose();
            _bitmap = null;
        }

        private void Present()
        {
            ClearPreview();
            var scene = _list[_index];
            Title = scene.Key + "    ·    " + (_index + 1) + " of " + _list.Length;
            _caption.Text = scene.Source + "    ·    " + scene.Width + " × " + scene.Height;
            _scroll.Offset = default;
            var mode = _size.SelectedIndex;
            var fit = mode == 4 || (mode == 3 && scene.Open != null);

            _scroll.HorizontalScrollBarVisibility = fit || mode == 3
                ? ScrollBarVisibility.Disabled
                : ScrollBarVisibility.Auto;

            _scroll.VerticalScrollBarVisibility = _scroll.HorizontalScrollBarVisibility;

            try
            {
                if (mode >= 4 || scene.Open != null)
                {
                    var file = PreviewCache.FileName(scene, StudioTheme.Name);
                    if (!File.Exists(file))
                    {
                        _caption.Text = "Preview is pending. Try Open live.";
                        return;
                    }
                    using var input = File.OpenRead(file);
                    _bitmap = new Bitmap(input);
                    var image = new Image { Source = _bitmap, Stretch = Stretch.Uniform };
                    if (!fit)
                    {
                        var scale = mode == 5
                            ? 2
                            : 1;

                        image.Width = _bitmap.PixelSize.Width * scale;
                        image.Height = _bitmap.PixelSize.Height * scale;
                    }
                    _scroll.Content = image;
                    _caption.Text += "    ·    Captured image";
                    if (scene.Open != null)
                        _caption.Text += "    ·    Open live to interact at the selected size.";

                    return;
                }
                var frame = new Border { Child = scene.Create(), Padding = new Thickness(10) };
                if (mode != 3)
                {
                    frame.Width = SelectedWidth(scene);
                    frame.Height = scene.Height;
                }
                frame.SizeChanged += (_, _) => _caption.Text = $"{scene.Source}    ·    {frame.Bounds.Width:0} × {frame.Bounds.Height:0}    ·    Live";
                _scroll.Content = frame;
            }
            catch (Exception error)
            {
                _caption.Text = error.Message;
            }
        }

        private int SelectedWidth(GalleryScene scene)
            => _size.SelectedIndex switch
        {
            1 => scene.Open == null
                ? 360
                : 720,
            2 => scene.Open == null
                ? 620
                : 900,
            _ => scene.Width
        };

        internal void CheckModes()
        {
            foreach (var mode in new[] { 1, 2, 3, 4, 5 })
            {
                _size.SelectedIndex = mode;
                UpdateLayout();
                if (_scroll.Content is not Control control || control.Bounds.Width < 1)
                    throw new InvalidOperationException("Empty inspector mode " + mode + " " + _caption.Text);
            }
            Move(1);
            Move(-1);
            if (_index != 0 || _scroll.Content is not Border)
                throw new InvalidOperationException("Inspector navigation failed.");
        }

        private async Task OpenAsync()
        {
            var scene = _list[_index];

            try
            {
                var owner = PreviewCache.CreateWindow(scene);
                if (_size.SelectedIndex == 3)
                    owner.Height = Height;

                owner.Width = _size.SelectedIndex == 3
                    ? Width
                    : SelectedWidth(scene);

                owner.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                FitScreen(owner, this);
                owner.Show(this);
                if (scene.Open != null)
                {
                    try { await scene.Open(owner); }
                    finally { owner.Close(); }
                }
            }
            catch (Exception error)
            {
                _caption.Text = error.Message;
            }
        }
    }
}
