using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Arranges the request editor and its posting controls for the chosen prompt layout.</summary>
    internal sealed class PromptWorkspaceView : Grid
    {
        private readonly TextBox _input;

        private readonly PromptControlsView _controls;
        private readonly ContentControl _toolbar = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        private readonly PromptHistoryView _history;
        private readonly Border _page;
        private readonly Grid _pages = new();
        private readonly PromptAttachmentsView _strip;
        private readonly Border _footer = new();
        private readonly Border _sidebar = new();

        private readonly TextBlock _heading = new()
        {
            Text = "PROMPTS", FontSize = 11, FontWeight = FontWeight.SemiBold, LetterSpacing = 1.5,
            Foreground = StudioTheme.Brush("#B7C8DF"), Margin = new Thickness(14, 14, 0, 0)
        };

        private const int FooterInsetsAndGap = 28;
        private bool _small;
        private bool _stacked;
        public PromptLayoutEnum LayoutMode { get; private set; }
        private bool _busy;
        private readonly CreationComposerView _composer;
        private ResourceBundleDto? _startingPoint;
        public bool IsCreating { get; private set; }
        public bool HasStartingPoint { get; private set; }
        private string ProjectActionTitle
            => IsCreating
                ? HasStartingPoint
                    ? "Port game"
                    : "Create game"
                : PromptRequestStyle.Title(PromptRequestModeEnum.Project);

        public event Action<ResourceBundleDto>? StartingPointPreviewRequestedEvt;

        public GridLength PanelHeight { get; set; } = new(ComposerLayoutStyle.DefaultLowerShare, GridUnitType.Star);
        public PromptRequestModeEnum SelectedMode { get; private set; } = PromptRequestModeEnum.Project;
        public TextBox ActiveInput
            => _input;
        public bool HasDrafts
            => string.IsNullOrWhiteSpace(_input.Text) == false || _history.Draft.Items.Count > 0;
        public event Action? ChangedEvt;

        public PromptWorkspaceView(TextBox prompt, PromptHistoryView history)
        {
            ArgumentNullException.ThrowIfNull(prompt);
            _input = prompt;

            _history = history
                ?? throw new ArgumentNullException(nameof(history));

            _controls = new PromptControlsView(history);
            base.ColumnDefinitions = new ColumnDefinitions($"*,{ComposerLayoutStyle.PromptControlsWidth}");
            base.RowDefinitions = new RowDefinitions("Auto,*,Auto");
            base.Margin = ComposerLayoutStyle.PromptMargin;
            base.MinHeight = ComposerLayoutStyle.PromptMinimumHeight;
            history.Margin = new Thickness(0, 0, 9, 6);
            base.Children.Add(history);
            var pages = _pages;

            _page = new Border
            {
                Background = StudioTheme.Brush("#0D1725"), BorderBrush = StudioTabHeaderView.Outline(true),
                BorderThickness = new Thickness(1, 1, 0, 1), CornerRadius = new CornerRadius(8, 0, 0, 8), Child = pages,
                ClipToBounds = true
            };

            AutomationProperties.SetAutomationId(_page, "PromptPage");
            Grid.SetRow(_page, 1);
            base.Children.Add(_page);
            Grid.SetColumn(_controls, 1);
            Grid.SetRowSpan(_controls, 2);
            base.Children.Add(_controls);
            Grid.SetColumnSpan(_toolbar, 2);
            Grid.SetRow(_toolbar, 2);
            base.Children.Add(_toolbar);

            prompt.Padding = new Thickness(12, 6, 12, 1);
            prompt.BorderThickness = new Thickness(0);
            prompt.BorderBrush = Brushes.Transparent;
            prompt.Background = Brushes.Transparent;
            prompt.CornerRadius = new CornerRadius(8, 0, 0, 8);
            prompt.Resources["TextControlBorderBrushFocused"] = Brushes.Transparent;
            prompt.Resources["TextControlBorderBrushPointerOver"] = Brushes.Transparent;
            prompt.Resources["TextControlBackgroundFocused"] = Brushes.Transparent;
            prompt.Resources["TextControlBackgroundPointerOver"] = Brushes.Transparent;
            prompt.TextChanged += (_, _) => ChangedEvt?.Invoke();
            _composer = new CreationComposerView(prompt);
            _composer.PreviewRequestedEvt += resource => StartingPointPreviewRequestedEvt?.Invoke(resource);
            pages.RowDefinitions = new RowDefinitions("*,Auto");
            pages.Children.Add(_composer);
            _strip = new PromptAttachmentsView(history.Draft);
            var strip = _strip;
            Grid.SetRow(strip, 1);
            pages.Children.Add(strip);
            history.Draft.ChangedEvt += () => ChangedEvt?.Invoke();
            base.SizeChanged += (_, _) => SetLayout(LayoutMode);
            _sidebar.Background = _footer.Background = StudioTheme.Brush("#142235");
            _sidebar.BorderBrush = _footer.BorderBrush = StudioTheme.Brush("#334C65");
            _sidebar.BorderThickness = new Thickness(1);
            _sidebar.CornerRadius = new CornerRadius(9, 0, 0, 9);
            _footer.BorderThickness = new Thickness(1);
            _footer.CornerRadius = new CornerRadius(0, 0, 9, 9);
            ApplySelection(PromptRequestModeEnum.Project);
        }

        public void SetUploadButton(PromptRequestModeEnum mode, Button? button)
        {
            if (mode is not (PromptRequestModeEnum.Project or PromptRequestModeEnum.PromptOnly))
                throw new ArgumentOutOfRangeException(nameof(mode));
            _controls.SetPostButton(mode, button);
            if (mode == PromptRequestModeEnum.Project)
                _controls.SetProjectAction(ProjectActionTitle, IsCreating);
        }

        public void SetToolbar(Control? toolbar)
        {
            _toolbar.Content = toolbar;
            if (toolbar is PostingBarView bar)
                bar.SetInline(LayoutMode != PromptLayoutEnum.Classic);
        }

        public void SetLayout(PromptLayoutEnum mode)
        {
            var sidebar = mode == PromptLayoutEnum.Sidebar;
            var inline = mode != PromptLayoutEnum.Classic;
            const int sidebarWidth = 166;
            // Keep menu labels until the footer would lose its upload captions.
            const int minimumFooterWidth = ComposerLayoutStyle.IconStripWidth + FooterInsetsAndGap + ComposerLayoutStyle.IconUploadThreshold;
            var small = sidebar && base.Bounds.Width - sidebarWidth < minimumFooterWidth;

            var panelWidth = sidebar
                ? small
                    ? 54
                    : sidebarWidth
                : 0;

            var available = base.Bounds.Width - panelWidth;
            var stacked = inline && available < 300;
            if (mode == LayoutMode && _small == small && _stacked == stacked)
            {
                if (inline)
                    SizeFooter(available, stacked);
                return;
            }

            LayoutMode = mode;
            _small = small;
            _stacked = stacked;
            var save = _history.SaveButton;
            var clear = _history.ClearButton;
            base.Children.Remove(save);
            _pages.Children.Remove(clear);
            base.Children.Remove(_sidebar);
            base.Children.Remove(_heading);
            base.Children.Remove(_footer);
            _controls.SetInline(inline, _history);
            _history.SetLayout(sidebar, inline, small);
            _strip.SetDivider(mode != PromptLayoutEnum.Integrated);
            if (_toolbar.Content is PostingBarView bar)
                bar.SetInline(inline);

            _controls.Width = double.NaN;
            _controls.HorizontalAlignment = HorizontalAlignment.Stretch;
            _controls.VerticalAlignment = VerticalAlignment.Stretch;
            _controls.Margin = _toolbar.Margin = default;
            _toolbar.VerticalAlignment = VerticalAlignment.Stretch;
            _history.VerticalAlignment = VerticalAlignment.Stretch;
            if (!inline)
            {
                base.ColumnDefinitions = new ColumnDefinitions($"*,{ComposerLayoutStyle.PromptControlsWidth}");
                base.RowDefinitions = new RowDefinitions("Auto,*,Auto");
                _history.Margin = new Thickness(0, 0, 9, 6);
                _pages.ColumnDefinitions = new ColumnDefinitions("*");
                _page.BorderThickness = new Thickness(1, 1, 0, 1);
                _page.CornerRadius = new CornerRadius(8, 0, 0, 8);
                Place(_history, 0, 0);
                Place(_page, 0, 1);
                Place(_controls, 1, 0, 1, 2);
                Place(_toolbar, 0, 2, 2);
                save.Margin = default;
                save.Height = save.MinHeight = save.MaxHeight = 34;
                return;
            }

            var field = sidebar
                ? 1
                : 0;

            if (sidebar)
            {
                base.ColumnDefinitions = new ColumnDefinitions($"{panelWidth},*");
                base.Children.Insert(0, _sidebar);
                Place(_sidebar, 0, 0, 1, 4);
                if (!small)
                {
                    _heading.VerticalAlignment = VerticalAlignment.Top;
                    Place(_heading, 0, 0, 1, 4);
                    base.Children.Add(_heading);
                }
            }
            else
                base.ColumnDefinitions = new ColumnDefinitions("*,108");

            var first = sidebar
                ? 0
                : 37;

            var extra = stacked
                ? 38
                : 0;

            base.RowDefinitions = new RowDefinitions($"{first},*,{extra},56");
            var span = 2 - field;
            _page.BorderThickness = new Thickness(1, 1, 1, 0);

            _page.CornerRadius = new CornerRadius(sidebar
                ? 0
                : 9, 9, 0, 0);

            _pages.ColumnDefinitions = new ColumnDefinitions("*,30");
            Place(_page, field, 1, span);
            Place(clear, 1, 0, 1, 2);
            _pages.Children.Add(clear);
            _history.VerticalAlignment = VerticalAlignment.Top;

            _history.Margin = sidebar
                ? small
                    ? new Thickness(5, 12, 5, 0)
                    : new Thickness(10, 40, 10, 0)
                : new Thickness(0, 0, 14, 0);

            Place(_history, 0, 0, 1, sidebar
                ? 4
                : 1);

            save.Height = save.MinHeight = save.MaxHeight = 30;
            save.VerticalAlignment = VerticalAlignment.Top;

            save.Margin = sidebar
                ? new Thickness(7, 13, 7, 0)
                : default;

            Place(save, 1 - field, sidebar
                ? 3
                : 0);

            base.Children.Add(save);
            base.Children.Insert(0, _footer);
            Place(_footer, field, 2, span, 2);

            _footer.CornerRadius = new CornerRadius(0, 0, 9, sidebar
                ? 0
                : 9);

            _controls.HorizontalAlignment = HorizontalAlignment.Right;
            _controls.VerticalAlignment = VerticalAlignment.Center;

            _controls.Margin = new Thickness(0, 0, 9, 0);
            Place(_controls, field, 3, span);
            _toolbar.VerticalAlignment = VerticalAlignment.Center;
            SizeFooter(available, stacked);

            Place(_toolbar, field, stacked
                ? 2
                : 3, span);
        }

        private void SizeFooter(double available, bool stacked)
        {
            // Share the space before dropping any attachment labels.
            var room = available - FooterInsetsAndGap;
            var labelled = room >= ComposerLayoutStyle.LabelledStripWidth + ComposerLayoutStyle.CompactUploadWidth;

            var strip = labelled
                ? ComposerLayoutStyle.LabelledStripWidth
                : ComposerLayoutStyle.IconStripWidth;

            _controls.Width = Math.Clamp(stacked
                ? available - 18
                : room - strip, 0, 339);

            _toolbar.Margin = stacked
                ? new Thickness(9, 5, 9, 0)
                : new Thickness(10, 0, _controls.Width + 18, 0);
        }

        private static void Place(Control view, int column, int row, int columns = 1, int rows = 1)
        {
            Grid.SetColumn(view, column);
            Grid.SetRow(view, row);
            Grid.SetColumnSpan(view, columns);
            Grid.SetRowSpan(view, rows);
        }

        public TextBox InputFor(PromptRequestModeEnum mode)
        {
            if (Enum.IsDefined(mode) == false)
                throw new ArgumentOutOfRangeException(nameof(mode));

            return _input;
        }

        public void SelectMode(PromptRequestModeEnum mode)
        {
            if (Enum.IsDefined(mode) == false)
                throw new ArgumentOutOfRangeException(nameof(mode));
            if (_busy || mode == SelectedMode || mode is not (PromptRequestModeEnum.Project or PromptRequestModeEnum.PromptOnly))
                return;

            ApplySelection(mode);
            ChangedEvt?.Invoke();
        }

        public void SetPostingBusy(bool busy)
        {
            if (_busy == busy)
                return;

            _busy = busy;
            _controls.IsEnabled = busy == false;
            _history.SetPosting(busy);
        }

        public void SetCreation(bool creating, bool hasStartingPoint, ResourceBundleDto? resource)
        {
            if (IsCreating == creating && HasStartingPoint == hasStartingPoint && ReferenceEquals(_startingPoint, resource))
                return;
            IsCreating = creating;
            HasStartingPoint = hasStartingPoint;
            _startingPoint = resource;
            _controls.SetProjectAction(ProjectActionTitle, IsCreating);
            ApplySelection(SelectedMode);
            ChangedEvt?.Invoke();
        }

        private void ApplySelection(PromptRequestModeEnum mode)
        {
            SelectedMode = mode;
            AutomationProperties.SetName(_input, mode == PromptRequestModeEnum.Project
                ? ProjectActionTitle
                : PromptRequestStyle.Title(mode));
            AutomationProperties.SetAutomationId(_input, "PromptInput-" + mode);

            _input.Watermark = mode switch
            {
                PromptRequestModeEnum.PromptOnly => "Write a message for the agent…",
                PromptRequestModeEnum.Resource => "Describe the artwork or resources you need…",
                PromptRequestModeEnum.Plan => "Describe what you want to plan…",
                _ => IsCreating
                    ? HasStartingPoint
                    ? "Click Port game to upload your starting point and project to the agent. Optionally, describe any changes you’d like here first."
                    : "Describe the game you want to create…"
                    : "Describe the change you want the AI to make…"
            };

            _composer.SetResource(_startingPoint, mode == PromptRequestModeEnum.Project && IsCreating && HasStartingPoint);

            _history.SetRequestType(mode);
            _history.SetPrompt(ActiveInput);
        }

    }
}
