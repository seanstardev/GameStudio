using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace GameStudio.App
{
    // An owned modal window guards WebView2 HWNDs as well as Avalonia controls.
    internal sealed class ApplicationBusyView : IDisposable
    {
        private readonly Window _owner;
        private readonly Dictionary<string, string> _projects = new(StringComparer.Ordinal);
        private Window? _window;
        private OverlaySpinnerView? _spinner;
        private Border? _surface;
        private TextBlock? _caption;
        private bool _allowClose;
        public Task Completion { get; private set; } = Task.CompletedTask;

        public bool IsBusy
            => _projects.Count != 0;

        public ApplicationBusyView(Window owner)
        {
            _owner = owner
                ?? throw new ArgumentNullException(nameof(owner));

            _owner.PositionChanged += OnPositionChanged;
            _owner.PropertyChanged += OnOwnerChanged;
        }

        public async Task SetBusyAsync(string projectId, string projectName, bool busy)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(projectId);
            ArgumentNullException.ThrowIfNull(projectName);
            if (busy)
                _projects[projectId] = projectName;
            else
                _projects.Remove(projectId);

            Refresh();
            if (busy && _window != null)
                await OverlayChrome.FlushAsync(_window);
        }

        public void Dispose()
        {
            _owner.PositionChanged -= OnPositionChanged;
            _owner.PropertyChanged -= OnOwnerChanged;
            _projects.Clear();
            CloseCover();
        }

        private void OnPositionChanged(object? sender, PixelPointEventArgs args)
            => Refresh();

        private void OnOwnerChanged(object? sender, AvaloniaPropertyChangedEventArgs args)
        {
            if (args.Property.Name is "ClientSize" or "WindowState")
                Refresh();
        }

        private void Refresh()
        {
            if (_projects.Count == 0)
            {
                CloseCover();
                return;
            }
            if (_owner.WindowState == WindowState.Minimized || _owner.IsVisible == false)
                return;

            if (_window == null)
            {
                _spinner = new OverlaySpinnerView { HorizontalAlignment = HorizontalAlignment.Center };
                var row = new StackPanel { Spacing = 22, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(32), MaxWidth = 640 };
                row.Children.Add(_spinner);
                _caption = new TextBlock { FontSize = 23, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
                row.Children.Add(_caption);
                row.Children.Add(new TextBlock { Text = "Please wait while changes are applied and history is saved.", FontSize = 14, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Foreground = StudioTheme.Brush("#A9BED4") });

                _surface = OverlayChrome.Surface(row);

                _window = new Window
                {
                    Title = "Applying changes", SystemDecorations = SystemDecorations.None,
                    CanResize = false, ShowInTaskbar = false, ShowActivated = _owner.IsActive,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent },
                    Background = Brushes.Transparent, Foreground = Brushes.White,
                    FontFamily = new FontFamily("Segoe UI"), Content = OverlayChrome.Backdrop(_surface)
                };

                _window.Closing += (_, args) => args.Cancel = _allowClose == false;
                SetBounds();
                Completion = _window.ShowDialog(_owner);
            }

            if (_caption != null)
                _caption.Text = _projects.Count == 1
                    ? "Applying changes to " + System.Linq.Enumerable.First(_projects.Values)
                    : "Applying changes to " + _projects.Count + " projects";

            SetBounds();
        }

        private void SetBounds()
        {
            if (_window == null)
                return;

            _window.Position = _owner.PointToScreen(default);
            _window.Width = Math.Max(1, _owner.ClientSize.Width);
            _window.Height = Math.Max(1, _owner.ClientSize.Height);
            if (_surface != null)
            {
                _surface.MaxHeight = Math.Max(1, _owner.ClientSize.Height - 48);
                _surface.MaxWidth = Math.Min(680, Math.Max(1, _owner.ClientSize.Width - 48));
            }
        }

        private void CloseCover()
        {
            _allowClose = true;
            _window?.Close();
            _window = null;
            _spinner = null;
            _surface = null;
            _caption = null;
            _allowClose = false;
        }
    }
}
