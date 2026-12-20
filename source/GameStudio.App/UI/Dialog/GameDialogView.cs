using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace GameStudio.App
{
    /// <summary>Owns the transparent dialog window so the backdrop can cover native WebView2 windows.</summary>
    internal sealed class GameDialogView : Window
    {
        private readonly Border _card;
        private readonly Grid _layout;
        private readonly Button _close;
        private readonly ScrollViewer _scroll;
        private readonly Func<bool> _hasChanges;
        private readonly TranslateTransform _motion = new();
        private readonly CancellationTokenSource _lifetime = new();
        private bool _shaking;
        private bool _explicitClose;

        public bool Busy { get; set; }
        public bool ScrollContent
        {
            set
                => _scroll.VerticalScrollBarVisibility = value
                    ? Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
                    : Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
        }
        public double CardWidth
        {
            get
                => _card.Width;
            set
                => _card.Width = value;
        }
        public bool ShowCloseButton
        {
            get
                => _close.IsVisible;
            set
                => _close.IsVisible = value;
        }

        public GameDialogView(string title, Control content, Func<bool> hasChanges)
            : this(title, content, hasChanges, null)
        {
        }

        public GameDialogView(string title, Control content, Func<bool> hasChanges, string? titleIcon)
            : this(title, content, hasChanges, titleIcon, null)
        {
        }

        public GameDialogView(string title, Control content, Func<bool> hasChanges, string? titleIcon, IBrush? titleIconBrush)
        {
            ArgumentNullException.ThrowIfNull(title);
            ArgumentNullException.ThrowIfNull(content);

            _hasChanges = hasChanges
                ?? throw new ArgumentNullException(nameof(hasChanges));

            var close = StudioIcons.CloseButton(Brushes.LightSteelBlue, 30, 15);

            _close = close;
            AutomationProperties.SetName(close, "Close " + title);
            var header = DialogLayout.Header(StudioIcons.OverlayTitle(title, titleIcon, titleIconBrush), close);
            var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), RowSpacing = DialogLayout.SectionGap };
            _layout = layout;
            layout.Children.Add(header);
            var divider = DialogLayout.Divider();
            Grid.SetRow(divider, 1);
            layout.Children.Add(divider);

            var scroll = new ScrollViewer
            {
                Content = content, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Padding = new Thickness(0)
            };

            _scroll = scroll;
            Grid.SetRow(scroll, 2);
            layout.Children.Add(scroll);

            _card = OverlayChrome.Surface(layout, 620);
            _card.RenderTransform = _motion;

            AutomationProperties.SetAutomationId(_card, "GameDialogSurface");
            var backdrop = new Grid { Background = StudioTheme.Brush("#A6000000") };
            backdrop.Children.Add(_card);
            base.Title = title;
            base.SystemDecorations = SystemDecorations.None;
            base.CanResize = false;
            base.ShowInTaskbar = false;
            base.WindowStartupLocation = WindowStartupLocation.Manual;
            base.TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
            base.Background = Brushes.Transparent;
            base.Foreground = Brushes.White;
            base.FontFamily = new FontFamily("Segoe UI");
            base.Content = backdrop;
            AutomationProperties.SetAutomationId(this, "NativeGameDialog");
            close.Click += (_, _) => RequestClose();

            backdrop.PointerPressed += (_, args) =>
            {
                if (ReferenceEquals(args.Source, backdrop) && args.GetCurrentPoint(backdrop).Properties.IsLeftButtonPressed)
                    RequestClose();
            };

            base.KeyDown += (_, args) =>
            {
                if (args.Key == Key.Escape)
                {
                    RequestClose();
                    args.Handled = true;
                }
            };

            base.Closing += (_, args) =>
            {
                if (_explicitClose == false && (Busy || _hasChanges()))
                {
                    args.Cancel = true;
                    _ = ShakeAsync();
                }
            };

            base.Closed += (_, _) => _lifetime.Cancel();
        }

        public void Complete()
        {
            if (Busy)
                return;

            _explicitClose = true;
            base.Close();
        }

        public async Task ShowOwnedAsync(Window owner)
        {
            ArgumentNullException.ThrowIfNull(owner);
            owner.PositionChanged += PositionChanged;
            owner.PropertyChanged += OwnerChanged;
            owner.Closed += OwnerClosed;
            SetBounds();

            try
            {
                await base.ShowDialog(owner);
            }
            finally
            {
                owner.PositionChanged -= PositionChanged;
                owner.PropertyChanged -= OwnerChanged;
                owner.Closed -= OwnerClosed;
                _lifetime.Cancel();
            }

            void SetBounds()
            {
                base.Position = owner.PointToScreen(default);
                base.Width = Math.Max(1, owner.ClientSize.Width);
                base.Height = Math.Max(1, owner.ClientSize.Height);
                _card.MaxWidth = Math.Max(1, owner.ClientSize.Width - 48);
                _card.MaxHeight = Math.Max(1, owner.ClientSize.Height - 48);
            }

            void PositionChanged(object? sender, PixelPointEventArgs args)
                => SetBounds();

            void OwnerChanged(object? sender, AvaloniaPropertyChangedEventArgs args)
            {
                if (args.Property.Name is "ClientSize" or "WindowState")
                    SetBounds();
            }

            void OwnerClosed(object? sender, EventArgs args)
            {
                _explicitClose = true;
                base.Close();
            }
        }

        // Content such as agent settings already owns its header, footer and bounded scroll area.
        public void UseContentLayout()
        {
            if (_layout.RowDefinitions.Count != 3)
                throw new InvalidOperationException(
                    "Content layout must be selected before adding a dialog footer.");

            _layout.Children.RemoveAt(1);
            _layout.Children.RemoveAt(0);
            _layout.RowDefinitions = new RowDefinitions("*");
            _layout.RowSpacing = 0;
            Grid.SetRow(_scroll, 0);
            _scroll.Padding = new Thickness(0);
            ScrollContent = false;
            _card.Padding = new Thickness(8);
            _card.VerticalAlignment = VerticalAlignment.Stretch;
            _card.Margin = new Thickness(24);
        }

        public void SetFooter(Control footer)
        {
            ArgumentNullException.ThrowIfNull(footer);
            if (_layout.RowDefinitions.Count != 3)
                throw new InvalidOperationException(
                    "The dialog footer has already been assigned.");
            _layout.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(footer, 3);
            _layout.Children.Add(footer);
        }

        private void RequestClose()
        {
            if (Busy || _hasChanges())
                _ = ShakeAsync();
            else
                Complete();
        }

        private async Task ShakeAsync()
        {
            if (_shaking || _lifetime.IsCancellationRequested)
                return;

            _shaking = true;

            try
            {
                foreach (var offset in new[] { -7, 7, -5, 5, -2, 2, 0 })
                {
                    _motion.X = offset;
                    await Task.Delay(35, _lifetime.Token);
                }
            }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
            {
                // Closing the owner ends the short attention animation.
            }
            finally
            {
                _motion.X = 0;
                _shaking = false;
            }
        }
    }
}
