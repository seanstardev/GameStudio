using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace GameStudio.App
{
    /// <summary>Presents source files for selection and reports the selected context after changes.</summary>
    internal sealed class SourceContextView : StackPanel
    {
        private readonly StudioDropdownView _open;
        private readonly ListBox _list = new() { Height = 300, Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
        private readonly StudioCaptionView _empty = new() { Text = "No matching documents.", Foreground = Brushes.LightSlateGray, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, IsVisible = false };
        private int _version;
        private int _renderedVersion = -1;
        private string _renderedQuery = "";
        private int _renderedSort = -1;
        private readonly TextBox _filter = new() { Watermark = "Find a document path…" };

        private readonly ComboBox _sort = new()
        {
            ItemsSource = new[]
            {
                "File size",
                "Alphabetically"
            },
            SelectedIndex = 0,
            MinWidth = 160
        };

        private IReadOnlyList<SourceResourceDto> _resources = Array.Empty<SourceResourceDto>();

        public event Action? OpenRequestedEvt;
        public event Action<string>? SourceSelectedEvt;
        public event Action<string>? SourceViewRequestedEvt;

        public SourceContextView()
        {
            base.Spacing = 5;
            base.Margin = new Thickness(0);

            var menu = new StackPanel { Spacing = 10 };
            menu.Children.Add(new StudioDropdownHeadingView("Source", StudioIcons.Code));
            menu.Children.Add(_filter);
            var sorting = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
            sorting.Children.Add(new StudioCaptionView { Text = "Sort by", VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(_sort, 1);
            sorting.Children.Add(_sort);
            AutomationProperties.SetName(_sort, "Sort source documents by");
            menu.Children.Add(sorting);
            _list.ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel());
            _list.ItemTemplate = new FuncDataTemplate<SourceResourceDto>((resource, _) => BuildRow(resource));
            _list.Styles.Add(new Style(selector => selector.OfType<ListBoxItem>())
            {
                Setters =
                {
                    new Setter(ListBoxItem.PaddingProperty, new Thickness(8, 6)),
                    new Setter(ListBoxItem.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch)
                }
            });

            _list.PointerReleased += (_, args) =>
            {
                if (args.Source is Control source && (source is Button || source.GetVisualAncestors().Any(parent => parent is Button)))
                    return;

                var row = args.Source is Control control && (control is ListBoxItem || control.GetVisualAncestors().Any(parent => parent is ListBoxItem));

                if (row && (args.InitialPressMouseButton == MouseButton.Left || args.Pointer.Type == PointerType.Touch))
                    PostSelection();
            };

            _list.KeyDown += (_, args) =>
            {
                if (args.Source is Control source && (source is Button || source.GetVisualAncestors().Any(parent => parent is Button)))
                    return;

                if (args.Key == Key.Enter)
                {
                    PostSelection();
                    args.Handled = true;
                }
            };

            var items = new Grid();
            items.Children.Add(_list);
            items.Children.Add(_empty);
            menu.Children.Add(new Border { Height = 1, Background = StudioTheme.Brush("#3A506A") });
            menu.Children.Add(items);
            menu.Children.Add(new Border { Height = 1, Background = StudioTheme.Brush("#3A506A") });
            _open = new StudioDropdownView("Source", menu, 520, StudioIcons.Code) { FontSize = 12, MinHeight = 32, VerticalAlignment = VerticalAlignment.Center };

            ToolTip.SetTip(_open, "Upload or view a source document.");

            _open.Click += (_, _) =>
            {
                if (_open.IsMenuOpen)
                    _open.CloseMenu();
                else
                    OpenRequestedEvt?.Invoke();
            };

            base.Children.Add(_open);
            _filter.TextChanged += (_, _) => RenderRows();
            _sort.SelectionChanged += (_, _) => RenderRows();
        }

        public void SetLoading(bool loading)
        {
            _open.IsEnabled = loading == false;
            _open.SetPending(loading);
        }

        public void ShowResources(IReadOnlyList<SourceResourceDto> resources)
        {
            ArgumentNullException.ThrowIfNull(resources);

            if (resources.Any(resource => resource == null))
                throw new ArgumentException(
                    "Source context rows must not contain null resources.");

            if (_resources.SequenceEqual(resources) == false)
            {
                _resources = Array.AsReadOnly(resources.ToArray());
                _version++;
            }
            _filter.Text = "";
            RenderRows();
            SetLoading(false);
            _open.OpenMenu();
        }

        public void Reset()
        {
            SetLoading(false);
            _open.CloseMenu();
            _resources = Array.Empty<SourceResourceDto>();
            _list.ItemsSource = null;
            _empty.IsVisible = false;
            _version++;
            _renderedVersion = -1;
        }

        private void RenderRows()
        {
            var query = _filter.Text?.Trim()
                ?? "";

            if (_renderedVersion == _version && _renderedQuery == query && _renderedSort == _sort.SelectedIndex)
                return;

            _renderedVersion = _version;
            _renderedQuery = query;
            _renderedSort = _sort.SelectedIndex;
            _list.SelectedItem = null;

            var filtered = _resources.Where(resource => resource.Path.Contains(query, StringComparison.OrdinalIgnoreCase));

            var matches = _sort.SelectedIndex == 1
                ? filtered.OrderBy(resource => resource.Path, StringComparer.OrdinalIgnoreCase).ThenBy(resource => resource.Path, StringComparer.Ordinal).ToArray()
                : filtered.OrderByDescending(resource => resource.Bytes).ThenBy(resource => resource.Path, StringComparer.Ordinal).ToArray();

            _list.ItemsSource = matches;
            _empty.IsVisible = matches.Length == 0;
        }

        private Control BuildRow(SourceResourceDto? resource)
        {
            if (resource == null)
                return new TextBlock();

            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 10 };
            var labels = new StackPanel { Spacing = 3 };
            labels.Children.Add(new TextBlock { Text = resource.Path, FontSize = 12, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            row.Children.Add(labels);
            var size = new TextBlock { Text = $"{resource.Bytes / 1024.0:0.0} KiB", FontSize = 11, Foreground = Brushes.LightCyan, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(size, 1);
            row.Children.Add(size);
            var view = ActionButtonStyle.Preview("View " + resource.Path + " in a temporary text copy", 24);

            view.Click += (_, args) =>
            {
                args.Handled = true;
                SourceViewRequestedEvt?.Invoke(resource.Uid);
            };

            Grid.SetColumn(view, 2);
            row.Children.Add(view);
            ToolTip.SetTip(row, $"{resource.Path}\n{resource.Bytes:N0} {CountText.Noun(resource.Bytes, "byte", "bytes")} / {resource.Lines:N0} {CountText.Noun(resource.Lines, "line", "lines")}");
            AutomationProperties.SetName(row, $"Post {resource.Path}, {CountText.Format(resource.Bytes, "byte", "bytes")}");

            return row;
        }

        private void PostSelection()
        {
            if (_list.SelectedItem is not SourceResourceDto resource)
                return;

            _open.CloseMenu();
            _list.SelectedItem = null;
            SourceSelectedEvt?.Invoke(resource.Uid);
        }
    }
}
