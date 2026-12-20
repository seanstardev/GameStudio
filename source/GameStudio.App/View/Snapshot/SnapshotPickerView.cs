using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Presents saved snapshots and controls whether the current game can supply a new capture.</summary>
    internal sealed class SnapshotPickerView : StackPanel
    {
        private readonly StudioDropdownView _open;
        private readonly ListBox _list = new() { MaxHeight = 400, Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
        private readonly TextBlock _error = new() { Foreground = Brushes.LightSalmon, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        private IReadOnlyList<GameSnapshotDto> _snapshots = Array.Empty<GameSnapshotDto>();
        private ProjectSnapshotStore? _store;
        private string _projectId = "";
        private readonly Button _capture;
        private readonly TextBlock _hint = new() { FontSize = 11, Foreground = Brushes.LightSlateGray, TextWrapping = TextWrapping.Wrap };
        public event Action? OpenRequestedEvt;
        public event Action? CaptureRequestedEvt;
        public event Action<string, GameSnapshotDto>? PostRequestedEvt;
        public event Action<string, GameSnapshotDto>? ViewRequestedEvt;

        public SnapshotPickerView()
        {
            var menu = new StackPanel { Spacing = 10 };
            menu.Children.Add(new StudioDropdownHeadingView("Snapshots", StudioIcons.Camera));
            menu.Children.Add(_hint);
            _list.ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel());
            _list.ItemTemplate = new FuncDataTemplate<GameSnapshotDto>((snapshot, _) => Row(snapshot));
            _list.Styles.Add(new Style(selector => selector.OfType<ListBoxItem>())
            {
                Setters =
                {
                    new Setter(ListBoxItem.PaddingProperty, new Thickness(0)),
                    new Setter(ListBoxItem.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch),
                    // Rows already own normal buttons, just like Resources. Avoid a second hover/selection surface.
                    new Setter(ListBoxItem.TemplateProperty, new FuncControlTemplate<ListBoxItem>((item, _) => new ContentPresenter
                    {
                        Name = "SnapshotRowContent",
                        [!ContentPresenter.ContentProperty] = item[!ListBoxItem.ContentProperty],
                        [!ContentPresenter.ContentTemplateProperty] = item[!ListBoxItem.ContentTemplateProperty],
                        HorizontalContentAlignment = HorizontalAlignment.Stretch
                    }))
                }
            });

            ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
            menu.Children.Add(_list);
            menu.Children.Add(_error);
            base.Orientation = Orientation.Horizontal;
            base.VerticalAlignment = VerticalAlignment.Center;

            _capture = new Button
            {
                Content = StudioIcons.Label("Snap", StudioIcons.Camera, 18), Height = 32,
                CornerRadius = new CornerRadius(8, 0, 0, 8)
            };

            AutomationProperties.SetAutomationId(_capture, "SnapshotCapture");
            AutomationProperties.SetName(_capture, "Snap");
            ToolTip.SetTip(_capture, "Take and attach a snap.");

            _open = new StudioDropdownView("Snapshots", menu, 470, upward: true)
            {
                Width = ComposerLayoutStyle.SnapMenuWidth, Height = 32, Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                CornerRadius = new CornerRadius(0, 8, 8, 0), BorderThickness = new Thickness(0, 1, 1, 1)
            };

            AutomationProperties.SetName(_open, "Recent snapshots");
            ToolTip.SetTip(_open, "Browse this game's saved snapshots.");
            AutomationProperties.SetAutomationId(_open, "SnapshotDropdown");

            _capture.Click += (_, _) =>
            {
                _open.CloseMenu();
                CaptureRequestedEvt?.Invoke();
            };

            _open.Click += (_, _) =>
            {
                if (_open.IsMenuOpen)
                    _open.CloseMenu();
                else
                    OpenRequestedEvt?.Invoke();
            };

            base.Children.Add(_capture);
            base.Children.Add(_open);
        }

        public void SetCaptureAvailable(bool available)
            => _capture.IsEnabled = available;

        public void SetButtonLayout(double padding, bool iconsOnly)
        {
            _capture.Padding = new Thickness(padding, 7);

            _capture.Width = iconsOnly
                ? ComposerLayoutStyle.AttachmentIconWidth
                : double.NaN;

            var row = (StackPanel)_capture.Content!;
            row.Children[1].IsVisible = !iconsOnly;
        }

        public void SetLoading(bool loading)
        {
            _open.SetPending(loading);
            _open.IsEnabled = loading == false;
        }

        public void Reset()
        {
            _open.CloseMenu();
            _list.ItemsSource = null;
            _snapshots = Array.Empty<GameSnapshotDto>();
            _store = null;
            _projectId = "";
            _error.IsVisible = false;
            SetLoading(false);
        }

        public void Show(string projectId, IReadOnlyList<GameSnapshotDto> snapshots, ProjectSnapshotStore store)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(projectId);
            ArgumentNullException.ThrowIfNull(snapshots);
            ArgumentNullException.ThrowIfNull(store);
            _store = store;
            _projectId = projectId;
            _snapshots = Array.AsReadOnly(snapshots.ToArray());

            _hint.Text = _snapshots.Count == 0
                ? "No snapshots yet. Use Snap to take one."
                : "Current preview at the bottom · click a snap to attach it";

            _list.ItemsSource = _snapshots;
            _error.IsVisible = false;
            SetLoading(false);
            _open.OpenMenu();
            if (_snapshots.Count > 0)
            {
                var latest = _snapshots[^1];
                Dispatcher.UIThread.Post(() =>
                {
                    if (_projectId == projectId && _snapshots.Contains(latest))
                        _list.ScrollIntoView(latest);
                }, DispatcherPriority.Loaded);
            }
        }

        public void ShowError(string message)
        {
            SetLoading(false);
            _hint.Text = "";
            _list.ItemsSource = null;
            _error.Text = message;
            _error.IsVisible = true;
            _open.OpenMenu();
        }

        private Control Row(GameSnapshotDto? snapshot)
        {
            if (snapshot == null || _store == null)
                return new TextBlock();
            var projectId = _projectId;
            var container = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 6) };
            if (_snapshots.Count > 1 && ReferenceEquals(snapshot, _snapshots[^1]))
                container.Children.Add(new Border { Height = 1, Background = StudioTheme.Brush("#3A506A") });
            var body = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 12 };
            body.Children.Add(new SnapshotImageView(snapshot, _store, 160, true) { Width = 96, Height = 64 });
            var labels = new StackPanel { Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
            labels.Children.Add(new TextBlock { Text = snapshot.TakenAtUtc.ToLocalTime().ToString("dd MMM yyyy, HH:mm:ss"), FontSize = 12, FontWeight = FontWeight.SemiBold });
            labels.Children.Add(new TextBlock { Text = PromptTimestampFormatter.Relative(snapshot.TakenAtUtc, DateTimeOffset.UtcNow), FontSize = 11, Foreground = StudioTheme.Brush("#9AB1CC") });
            Grid.SetColumn(labels, 1);
            body.Children.Add(labels);
            var post = new Button { Content = body, Padding = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetAutomationId(post, "SnapshotPost-" + snapshot.Path);
            post.Click += (_, _) => { _open.CloseMenu(); PostRequestedEvt?.Invoke(projectId, snapshot); };
            var view = ActionButtonStyle.Preview("View snap from " + snapshot.TakenAtUtc.ToLocalTime().ToString("dd MMM yyyy, HH:mm:ss"));
            AutomationProperties.SetAutomationId(view, "SnapshotView-" + snapshot.Path);
            view.Click += (_, _) => { _open.CloseMenu(); ViewRequestedEvt?.Invoke(projectId, snapshot); };
            container.Children.Add(StudioLayout.ManagementRow(post, view));

            return container;
        }
    }
}
