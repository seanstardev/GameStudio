using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Presents global and game resources and positions the list after the new rows have been arranged.</summary>
    internal sealed class ResourcePickerView : StackPanel
    {
        private readonly StudioDropdownView _open;
        private readonly StackPanel _localRows = new() { Spacing = 8 };
        private readonly StackPanel _globalRows = new() { Spacing = 8 };
        private readonly ScrollViewer _localScroll;
        private readonly ScrollViewer _globalScroll;
        private readonly TextBox _filter = new() { Watermark = "Find a resource…" };
        private IReadOnlyList<ResourceBundleDto> _bundles = Array.Empty<ResourceBundleDto>();
        private HashSet<string>? _globalDirectories;
        public event Action? OpenRequestedEvt;
        public event Action<ResourceBundleDto>? PostRequestedEvt;
        public event Action<ResourceBundleDto>? PreviewRequestedEvt;

        public ResourcePickerView()
        {
            var content = new StackPanel { Spacing = 10 };
            content.Children.Add(new StudioDropdownHeadingView("Resources", StudioIcons.ResourceTiles));
            content.Children.Add(_filter);
            var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,*"), ColumnSpacing = 16 };
            columns.Children.Add(Column("Game", StudioIcons.Joystick, _localRows, out _localScroll));
            var divider = new Border { Width = 1, Background = StudioTheme.Brush("#3A506A"), VerticalAlignment = VerticalAlignment.Stretch };
            AutomationProperties.SetAutomationId(divider, "ResourceScopeDivider");
            Grid.SetColumn(divider, 1);
            columns.Children.Add(divider);
            var global = Column("Global", StudioIcons.Globe, _globalRows, out _globalScroll);
            Grid.SetColumn(global, 2);
            columns.Children.Add(global);
            content.Children.Add(columns);
            _open = new StudioDropdownView("Resources", content, 900, StudioIcons.ResourceTiles, upward: true) { MinHeight = 32, VerticalAlignment = VerticalAlignment.Center };

            AutomationProperties.SetName(_open, "Resources");
            ToolTip.SetTip(_open, "Choose a resource to attach.");

            _open.Click += (_, _) =>
            {
                if (_open.IsMenuOpen)
                    _open.CloseMenu();
                else
                    OpenRequestedEvt?.Invoke();
            };

            base.Children.Add(_open);
            _filter.TextChanged += (_, _) => RenderRows();
        }

        public void SetButtonLayout(double padding, bool iconsOnly)
        {
            _open.Padding = new Thickness(padding, 7);

            _open.Width = iconsOnly
                ? ComposerLayoutStyle.ResourceIconWidth
                : double.NaN;

            var row = (StackPanel)_open.Content!;
            row.Children[1].IsVisible = !iconsOnly;

            row.Spacing = iconsOnly
                ? 5
                : 8;

            _open.HorizontalContentAlignment = iconsOnly
                ? HorizontalAlignment.Center
                : HorizontalAlignment.Stretch;
        }

        public void SetLoading(bool value)
        {
            _open.SetPending(value);
            _open.IsEnabled = value == false;
        }

        public void Reset()
        {
            _open.CloseMenu();
            _bundles = Array.Empty<ResourceBundleDto>();
            ClearRows();
            SetLoading(false);
        }

        private void ClearRows()
        {
            _localRows.Children.Clear();
            _globalRows.Children.Clear();
        }

        public void ShowListing(ResourceLibraryListingDto listing)
        {
            ArgumentNullException.ThrowIfNull(listing);
            Show(listing.Bundles);
            _globalDirectories = new HashSet<string>(listing.GlobalBundles.Select(bundle => bundle.Directory), StringComparer.OrdinalIgnoreCase);
            RenderRows();
        }

        public void Show(IReadOnlyList<ResourceBundleDto> bundles)
        {
            ArgumentNullException.ThrowIfNull(bundles);
            Reset();
            _globalDirectories = null;
            _bundles = Array.AsReadOnly(bundles.OrderByDescending(bundle => bundle.CreatedAt).ToArray());
            _filter.Text = "";
            RenderRows();
            SetLoading(false);
            _open.OpenMenu();
        }

        private void RenderRows()
        {
            ClearRows();

            var query = _filter.Text
                ?? "";

            RenderColumn(_localRows, false, query);
            RenderColumn(_globalRows, true, query);
            ScrollAfterLayout(_localScroll);
            ScrollAfterLayout(_globalScroll);
        }

        private static void ScrollAfterLayout(ScrollViewer viewer)
        {
            viewer.LayoutUpdated -= ScrollToNewest;
            viewer.LayoutUpdated += ScrollToNewest;
        }

        private static void ScrollToNewest(object? sender, EventArgs args)
        {
            if (sender is not ScrollViewer viewer)
                return;

            viewer.LayoutUpdated -= ScrollToNewest;
            viewer.Offset = new Vector(0, Math.Max(0, viewer.Extent.Height - viewer.Viewport.Height));
        }

        private static Control Column(string title, string icon, StackPanel rows, out ScrollViewer viewer)
        {
            var column = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 10 };

            var label = StudioIcons.Label(title, icon, 17);
            var caption = label.Children.OfType<TextBlock>().Single();
            caption.FontSize = 15;
            caption.FontWeight = FontWeight.SemiBold;
            caption.Foreground = StudioTheme.Brush("#DCE7F7");

            var heading = new Border
            {
                Padding = new Thickness(0, 2, 0, 10), BorderThickness = new Thickness(0, 0, 0, 1),
                BorderBrush = StudioTheme.Brush("#3A506A"),
                Child = label
            };

            var scroll = new ThinScrollView(rows, Orientation.Vertical) { MaxHeight = 400 };
            viewer = scroll.Viewer;
            Grid.SetRow(scroll, 1);
            column.Children.Add(heading);
            column.Children.Add(scroll);

            return column;
        }

        private void RenderColumn(StackPanel rows, bool global, string query)
        {
            var library = _bundles.Where(bundle => (_globalDirectories?.Contains(bundle.Directory)
                ?? bundle.Scope == "Global") == global).ToArray();

            var bundles = library.Where(bundle => bundle.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || bundle.Description.Contains(query, StringComparison.OrdinalIgnoreCase)).Take(101).ToArray();

            if (bundles.Length > 100)
                rows.Children.Add(new TextBlock { Text = "Showing the latest 100 matches. Refine your search to find more.", TextWrapping = TextWrapping.Wrap, Foreground = StudioTheme.Brush("#9EB5CF") });

            // Keep the newest matches and their thumbnails nearest the upload controls.
            for (var index = Math.Min(bundles.Length, 100) - 1; index >= 0; index--)
            {
                var bundle = bundles[index];
                var artwork = new ResourceThumbnailView(bundle, index < 12, 64, 42) { VerticalAlignment = VerticalAlignment.Center };
                var label = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 10 };
                label.Children.Add(artwork);
                var title = new ResourceItemDetailsView(bundle);
                Grid.SetColumn(title, 1);
                label.Children.Add(title);
                var icon = StudioIcons.Create(StudioIcons.Upload, Brushes.LightCyan);
                Grid.SetColumn(icon, 2);
                label.Children.Add(icon);
                var upload = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };

                if (!string.IsNullOrWhiteSpace(bundle.Description))
                    StudioDropdownView.SetPreviewTip(upload, bundle.Description);
                upload.Click += (_, _) => { _open.CloseMenu(); PostRequestedEvt?.Invoke(bundle); };

                var preview = ActionButtonStyle.Preview("Preview " + bundle.Name);
                preview.Click += (_, _) => { _open.CloseMenu(); PreviewRequestedEvt?.Invoke(bundle); };
                rows.Children.Add(StudioLayout.ManagementRow(upload, preview));
            }
            if (bundles.Length == 0)
            {
                var message = library.Length > 0
                    ? "No matching resources."
                    : global
                        ? "No global resources."
                        : "No resources for this game.";

                rows.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = StudioTheme.Brush("#9EB5CF") });
            }
        }
    }
}
