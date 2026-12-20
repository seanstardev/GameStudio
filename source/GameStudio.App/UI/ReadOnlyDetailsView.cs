using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace GameStudio.App
{
    /// <summary>Hosts a read-only details surface and coordinates loading, placement and dismissal with the owner window.</summary>
    internal sealed class ReadOnlyDetailsView : IDisposable
    {
        private readonly Window _owner;
        private readonly Window _window;
        private readonly Border _card;
        private readonly StackPanel _loading;
        private readonly string _title;
        private readonly string _identity;
        private Grid? _panes;
        private Control? _code;
        private Control? _index;
        private bool _ready;
        private bool _allowClose;
        private bool _closed;

        public static event Action<Window, bool>? VisibilityChangedEvt;

        public Task Completion { get; }
        public Control? CaptionContent { get; set; }
        public Control? InformationHeader { get; set; }
        public Control? FooterContent { get; set; }
        public Control? TitleContent { get; set; }
        public string? TitleIcon { get; set; }
        public bool UseAvailableHeight { get; set; }
        private readonly bool _fullPage;
        public double StackingWidth { get; set; } = 850;
        public string StackedRows { get; set; } = "*,*";
        public bool IsClosed
            => _closed;

        private ReadOnlyDetailsView(Window owner, string title, string identity, bool fullPage, string logoKey)
        {
            _owner = owner
                ?? throw new ArgumentNullException(nameof(owner));

            _title = title
                ?? throw new ArgumentNullException(nameof(title));

            ArgumentException.ThrowIfNullOrWhiteSpace(identity);
            _identity = identity;
            _fullPage = fullPage;
            _card = OverlayChrome.Surface(new Grid());
            _card.Opacity = 0;
            _card.IsHitTestVisible = false;
            AutomationProperties.SetAutomationId(_card, identity + "Surface");

            _loading = new StackPanel
            {
                Spacing = 16, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            _loading.Children.Add(new OverlaySpinnerView { HorizontalAlignment = HorizontalAlignment.Center });
            _loading.Children.Add(new TextBlock { Text = "Loading details…", Foreground = Brushes.LightSteelBlue, FontSize = 14 });
            AutomationProperties.SetAutomationId(_loading, identity + "Loading");
            var backdrop = OverlayChrome.Backdrop(_card);
            backdrop.Children.Add(_loading);

            _window = new Window
            {
                Title = title, SystemDecorations = SystemDecorations.None, CanResize = false,
                ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual,
                TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent },
                Background = Brushes.Transparent, Foreground = Brushes.White,
                FontFamily = new FontFamily("Segoe UI"), Content = backdrop
            };

            _window.SetValue(StudioWindowIcons.LogoKeyProperty, logoKey);

            if (fullPage)
            {
                _window.SystemDecorations = SystemDecorations.Full;
                _window.CanResize = true;
                _window.Icon = owner.Icon;
                _window.MinWidth = 640;
                _window.MinHeight = 480;
                _window.Background = StudioTheme.Brush("#101825");
                _window.TransparencyLevelHint = new[] { WindowTransparencyLevel.None };
                _window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }

            AutomationProperties.SetAutomationId(_window, identity + "Dialog");
            _window.Closing += (_, args) => args.Cancel = _ready == false && _allowClose == false;
            _window.Closed += (_, _) => Cleanup();

            backdrop.PointerPressed += (_, args) =>
            {
                if (_ready && ReferenceEquals(args.Source, backdrop) && args.GetCurrentPoint(backdrop).Properties.IsLeftButtonPressed)
                    _window.Close();
            };

            _window.KeyDown += (_, args) =>
            {
                if (args.Key != Key.Escape)
                    return;
                args.Handled = true;
                if (_ready)
                    _window.Close();
            };

            if (!fullPage)
            {
                _owner.PositionChanged += PositionChanged;
                _owner.PropertyChanged += OwnerChanged;
            }
            SetBounds();

            try
            {
                VisibilityChangedEvt?.Invoke(_owner, true);
                Completion = _window.ShowDialog(_owner);
            }
            catch
            {
                Cleanup();
                throw;
            }
        }

        public static ReadOnlyDetailsView? Begin(Control source, string title, string identity, bool fullPage = false, string logoKey = StudioBranding.LogoKey)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(title);
            ArgumentException.ThrowIfNullOrWhiteSpace(identity);
            if (TopLevel.GetTopLevel(source) is not Window owner || source.IsEffectivelyVisible == false)
                return null;
            while (owner.Owner is Window parent)
                owner = parent;

            return new ReadOnlyDetailsView(owner, title, identity, fullPage, logoKey);
        }

        public static async Task ShowAsync(Control source, string title, string note, Control content, string identity, Control? code = null, Control? index = null, string? titleIcon = null)
        {
            ArgumentNullException.ThrowIfNull(content);
            using var view = Begin(source, title, identity);
            if (view == null)
                return;

            view.TitleIcon = titleIcon;

            await view.WaitForLoadingAsync();

            view.FooterContent = DialogLayout.Information(view.Dispose);
            await view.PresentAsync(note, content, code, index);

            await view.Completion;
        }

        public Task WaitForLoadingAsync()
            => _closed
                ? Task.CompletedTask
                : OverlayChrome.FlushAsync(_window);

        public void SetTitleBadge(Control badge)
        {
            ArgumentNullException.ThrowIfNull(badge);

            var row = new WrapPanel
            {
                Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
                ItemSpacing = 14, LineSpacing = 6
            };

            row.Children.Add(StudioIcons.OverlayTitle(_title, TitleIcon));
            row.Children.Add(badge);
            TitleContent = row;
        }

        public async Task PresentAsync(string note, Control content, Control? code = null, Control? index = null, bool scrollInformation = true)
        {
            ArgumentNullException.ThrowIfNull(note);
            ArgumentNullException.ThrowIfNull(content);
            if (_closed)
                return;

            if (_fullPage)
            {
                _window.Content = content;
                _loading.Children.Clear();
                SetDismissalEnabled(true);

                return;
            }

            var close = StudioIcons.CloseButton(Brushes.LightSteelBlue);
            close.IsCancel = true;
            if (TitleContent is WrapPanel)
                close.VerticalAlignment = VerticalAlignment.Top;

            AutomationProperties.SetName(close, "Close " + _title);
            AutomationProperties.SetAutomationId(close, _identity + "Close");
            close.Click += (_, _) => _window.Close();

            var header = DialogLayout.Header(TitleContent
                ?? StudioIcons.OverlayTitle(_title, TitleIcon), close);

            var hasCaption = CaptionContent != null || note.Length > 0;

            var paneRow = hasCaption
                ? 2
                : 1;

            var rows = hasCaption
                ? "Auto,Auto,*"
                : "Auto,*";

            if (FooterContent != null)
                rows += ",Auto";

            var layout = new Grid { RowDefinitions = new RowDefinitions(rows), RowSpacing = DialogLayout.SectionGap };
            layout.Children.Add(header);
            if (hasCaption)
            {
                var caption = CaptionContent
                    ?? new TextBlock { Text = note, Foreground = Brushes.LightSlateGray, FontSize = 12, TextWrapping = TextWrapping.Wrap };

                Grid.SetRow(caption, 1);
                layout.Children.Add(caption);
            }

            var scroll = new ScrollViewer
            {
                Content = scrollInformation
                    ? content
                    : null,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0)
            };

            _panes = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 24 };
            var information = new Grid();
            if (index != null)
            {
                information.RowDefinitions = new RowDefinitions("*,Auto");
                information.RowSpacing = DialogLayout.SectionGap;
            }

            information.Children.Add(scrollInformation
                ? scroll
                : content);
            if (index != null)
            {
                Grid.SetRow(index, 1);
                information.Children.Add(index);
            }
            if (InformationHeader is Control headerContent)
            {
                var column = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = DialogLayout.SectionGap };
                column.Children.Add(headerContent);
                Grid.SetRow(information, 1);
                column.Children.Add(information);
                _panes.Children.Add(column);
            }
            else
                _panes.Children.Add(information);
            if (code != null)
                _panes.Children.Add(code);
            else
                _panes.ColumnDefinitions = new ColumnDefinitions("*");
            Grid.SetRow(_panes, paneRow);
            layout.Children.Add(_panes);
            if (FooterContent != null)
            {
                Grid.SetRow(FooterContent, paneRow + 1);
                layout.Children.Add(FooterContent);
            }
            _code = code;
            _index = index;
            _card.Child = layout;
            SetBounds();
            await OverlayChrome.FlushAsync(_window);

            if (_closed)
                return;
            _card.Opacity = 1;
            _loading.IsVisible = false;
            _loading.Children.Clear();

            await OverlayChrome.FlushAsync(_window);

            // Drain input queued during layout before admitting dismissal of the revealed view.
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (_closed)
                    return;
                _card.IsHitTestVisible = true;
                SetDismissalEnabled(true);
            }, DispatcherPriority.Background);
        }

        public void SetDismissalEnabled(bool enabled)
        {
            if (_closed == false)
                _ready = enabled;
        }

        public void Dispose()
        {
            if (_closed)
                return;
            _allowClose = true;
            _window.Close();
        }

        private void Cleanup()
        {
            if (_closed)
                return;
            _closed = true;
            _loading.Children.Clear();
            _owner.PositionChanged -= PositionChanged;
            _owner.PropertyChanged -= OwnerChanged;
            VisibilityChangedEvt?.Invoke(_owner, false);
        }

        private void SetBounds()
        {
            if (_fullPage)
            {
                const double inset = 40;
                _window.Width = Math.Max(_window.MinWidth, _owner.ClientSize.Width - 2 * inset);
                _window.Height = Math.Max(_window.MinHeight, _owner.ClientSize.Height - 2 * inset);

                return;
            }

            _window.Position = _owner.PointToScreen(default);
            _window.Width = Math.Max(1, _owner.ClientSize.Width);
            _window.Height = Math.Max(1, _owner.ClientSize.Height);
            _card.MaxHeight = Math.Max(1, _owner.ClientSize.Height - 48);

            _card.Width = _code == null
                ? DialogLayout.DecisionWidth
                : 1440;

            _card.MaxWidth = Math.Min(_card.Width, Math.Max(1, _owner.ClientSize.Width - 48));
            if (_code == null || _panes == null)
                return;

            _card.Height = UseAvailableHeight
                ? Math.Max(1, _owner.ClientSize.Height - 48)
                : Math.Min(850, Math.Max(1, _owner.ClientSize.Height - 48));

            if (_index != null)
                _index.MaxHeight = Math.Max(70, Math.Min(230, _owner.ClientSize.Height * 0.2));
            var stacked = _owner.ClientSize.Width < StackingWidth;

            _panes.ColumnDefinitions = new ColumnDefinitions(stacked
                ? "*"
                : "0.7*,1.3*");

            _panes.RowDefinitions = new RowDefinitions(stacked
                ? StackedRows
                : "*");

            _panes.RowSpacing = DialogLayout.SectionGap;
            Grid.SetColumn(_code, stacked
                ? 0
                : 1);

            Grid.SetRow(_code, stacked
                ? 1
                : 0);
        }

        private void PositionChanged(object? sender, PixelPointEventArgs args)
            => SetBounds();

        private void OwnerChanged(object? sender, AvaloniaPropertyChangedEventArgs args)
        {
            if (args.Property.Name is "ClientSize" or "WindowState")
                SetBounds();
        }
    }
}
