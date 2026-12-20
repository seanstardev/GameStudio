using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace GameStudio.App
{
    /// <summary>Presents a single activity and tracks elapsed time while the card is active.</summary>
    internal sealed class ActivityCardView : Border, IDisposable
    {
        internal const double BoardWidth = 224;
        internal const double CardPadding = 9;
        private readonly DiffActivityDto _activity;
        private readonly CardArrivalAnimation _arrival;
        public DiffActivityDto Snapshot
            => _activity;
        private readonly Avalonia.Threading.DispatcherTimer _attention = StudioAttentionStyle.CreateTimer();
        private bool _bright;
        private bool _active;
        private bool _reviewed;
        private readonly BusyIndicatorView _spinner = new();
        private readonly Control _logo;
        private readonly List<ActivityFailureView> _failures = new();
        private readonly StudioCaptionView _clock = new() { FontSize = 11, Foreground = Brushes.LightSteelBlue, VerticalAlignment = VerticalAlignment.Center };
        public event Func<ActivityActionRequestDto, Task>? ActionRequestedEvt;
        public IReadOnlyList<ActivityFailureView> FailureViews
            => _failures.AsReadOnly();

        public ActivityCardView(string projectId, DiffActivityDto activity, ActivityPresentationEnum presentation)
            : this(projectId, activity, presentation, null)
        {
        }

        public ActivityCardView(string projectId, DiffActivityDto activity, ActivityPresentationEnum presentation, Control? logo)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(projectId);

            _activity = activity
                ?? throw new ArgumentNullException(nameof(activity));

            var ready = activity.IsResource == false && activity.Phase is "ready" or "blocked";

            _attention.Tick += (_, _) =>
            {
                _bright = _bright == false;

                base.Background = StudioTheme.Brush(_bright
                    ? StudioAttentionStyle.BrightBackground
                    : StudioAttentionStyle.DimBackground);
            };

            base.DetachedFromVisualTree += (_, _) => _attention.Stop();
            base.AttachedToVisualTree += (_, _) => SetActive(_active);

            _logo = logo
                ?? StudioIcons.Create("M21 12 A9 9 0 1 1 3 12 A9 9 0 1 1 21 12 M3 12 L21 12 M12 3 L12 21", Brushes.LightSteelBlue, 16);

            _logo.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetAutomationId(_logo, "ActivityAgentLogo");
            AutomationProperties.SetName(_logo, activity.Provider + " logo");

            var stack = new StackPanel { Spacing = 7 };
            var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = 6 };
            var indicators = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
            indicators.Children.Add(_spinner);
            if (activity.Phase is "succeeded" or "canceled")
            {
                var succeeded = activity.Phase == "succeeded";

                var symbol = succeeded
                    ? StudioIcons.Check
                    : "M21 12 A9 9 0 1 1 3 12 A9 9 0 1 1 21 12 M6 18 L18 6";

                var color = succeeded
                    ? Brushes.LightGreen
                    : Brushes.LightSlateGray;

                var name = succeeded
                    ? "Applied"
                    : "Cancelled";

                var statusIcon = StudioIcons.Create(symbol, color, 16);
                AutomationProperties.SetName(statusIcon, name);
                indicators.Children.Add(statusIcon);
            }
            if ((activity.Failures.Count > 0 || activity.Phase == "resource-error") && activity.Phase is not ("succeeded" or "canceled"))
                indicators.Children.Add(StudioIcons.Create("M12 3 L22 21 L2 21 Z M12 9 L12 14 M12 17 L12 18", Brushes.LightSalmon, 16));
            if (activity.IsResource)
                indicators.Children.Add(StudioIcons.Create(StudioIcons.ResourceTiles, PromptRequestStyle.ResourceBrush, 16));
            indicators.Children.Add(_logo);
            heading.Children.Add(indicators);

            var agent = new Button
            {
                Content = activity.Provider, FontWeight = FontWeight.SemiBold, Padding = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = Brushes.Transparent, BorderThickness = new Thickness(0)
            };

            agent.Resources["ButtonBackgroundPointerOver"] = Brushes.Transparent;
            agent.Resources["ButtonBackgroundPressed"] = Brushes.Transparent;
            AutomationProperties.SetName(agent, "Open " + activity.Provider + " for " + activity.Task);
            agent.Click += async (_, _) => await RequestAsync(ActivityActionEnum.SelectAgent);
            Grid.SetColumn(agent, 1);
            heading.Children.Add(agent);
            Grid.SetColumn(_clock, 2);
            heading.Children.Add(_clock);
            heading.RowDefinitions = new RowDefinitions("Auto,Auto");
            heading.RowSpacing = 3;
            Grid.SetColumnSpan(agent, 2);
            Grid.SetRow(_clock, 1);
            Grid.SetColumn(_clock, 0);
            Grid.SetColumnSpan(_clock, 4);
            _clock.HorizontalAlignment = HorizontalAlignment.Left;
            AutomationProperties.SetAutomationId(_clock, "ActivityStatusTime");
            var topDivider = Divider("ActivityHeadingDivider");
            stack.Children.Add(heading);
            stack.Children.Add(topDivider);

            var message = activity.IsResource
                ? activity.Notice
                    ?? activity.Task
                : ready && activity.Preview != null
                    ? activity.Preview.Description
                    : activity.Task;

            var taskText = new ActivityMessageView(message, Brushes.White);

            var task = activity.IsResource
                ? ActivityDetailsView.MessageButton(this, activity, taskText, open: () => RequestAsync(ActivityActionEnum.PreviewResource))
                : ActivityDetailsView.MessageButton(this, activity, taskText);

            stack.Children.Add(task);

            var errors = new StackPanel
            {
                Orientation = presentation == ActivityPresentationEnum.Board
                    ? Orientation.Horizontal
                    : Orientation.Vertical,
                Spacing = 8
            };

            foreach (var failure in activity.Failures)
            {
                var view = new ActivityFailureView(projectId, activity, failure, presentation);

                view.ActionRequestedEvt += async request =>
                {
                    if (ActionRequestedEvt != null)
                        await ActionRequestedEvt(request);
                };

                errors.Children.Add(view);
                _failures.Add(view);
            }
            if (errors.Children.Count > 0)
                stack.Children.Insert(0, errors);

            var close = StudioIcons.CloseButton(Brushes.LightSteelBlue, 24, 12);
            close.CornerRadius = new CornerRadius(8);
            close.Margin = new Thickness(0);
            close.HorizontalAlignment = HorizontalAlignment.Right;
            close.VerticalAlignment = VerticalAlignment.Top;
            close.IsEnabled = activity.Phase != "applying";

            AutomationProperties.SetAutomationId(close, "ActivityClose");

            var listening = activity.Phase is "waiting" or "processing" or "rejected" or "ready" or "blocked" or "resource-error";

            var caption = ready
                ? "Discard pending update"
                : listening
                ? "Cancel activity"
                : "Close activity";

            if (listening)
                close.Content = StudioIcons.Create(ready
                    ? StudioIcons.Bin
                    : StudioIcons.Stop, Brushes.LightSteelBlue, 15);
            AutomationProperties.SetName(close, caption + ": " + activity.Provider + " — " + activity.Task);
            ToolTip.SetTip(close, caption);

            close.Click += async (_, _) => await RequestAsync(listening
                ? ActivityActionEnum.Cancel
                : ActivityActionEnum.Dismiss);

            Grid.SetColumn(close, 3);
            heading.Children.Add(close);
            base.Child = stack;
            if (presentation == ActivityPresentationEnum.Board)
            {
                stack.Children.Clear();
                var main = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), RowSpacing = 5, Width = BoardWidth - 2 * (CardPadding + 1) };
                main.Children.Add(heading);
                Grid.SetRow(topDivider, 1);
                main.Children.Add(topDivider);
                Grid.SetRow(task, 2);
                task.VerticalAlignment = VerticalAlignment.Stretch;
                main.Children.Add(task);

                if (ready)
                {
                    main.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                    var footer = ReadyFooter();
                    Grid.SetRow(footer, 3);
                    main.Children.Add(footer);
                }

                var columnLayout = errors.Children.Count > 0
                    ? "Auto,Auto"
                    : "Auto";

                var columns = new Grid { ColumnDefinitions = new ColumnDefinitions(columnLayout), ColumnSpacing = 10 };
                if (errors.Children.Count > 0)
                {
                    Grid.SetColumn(main, 1);
                    columns.Children.Add(errors);
                }
                columns.Children.Add(main);
                base.Child = columns;
            }
            base.Padding = new Thickness(CardPadding);
            base.CornerRadius = new CornerRadius(7);
            base.Background = StudioTheme.Brush("#192B40");

            base.BorderBrush = activity.Error != null || activity.Phase == "resource-error"
                ? Brushes.IndianRed
                : StudioTheme.Brush("#36526A");

            base.BorderThickness = new Thickness(1);
            if (ready)
            {
                base.Background = StudioTheme.Brush(activity.Phase == "blocked"
                    ? "#392A18"
                    : StudioAttentionStyle.DimBackground);

                base.BorderBrush = StudioTheme.Brush(activity.Phase == "blocked"
                    ? "#AD7D3F"
                    : StudioAttentionStyle.Outline);

                if (presentation != ActivityPresentationEnum.Board)
                    stack.Children.Add(ReadyFooter());
            }

            base.VerticalAlignment = presentation == ActivityPresentationEnum.Board
                ? VerticalAlignment.Stretch
                : VerticalAlignment.Top;

            if (presentation == ActivityPresentationEnum.Board)
                base.MinWidth = BoardWidth;
            AutomationProperties.SetAutomationId(this, activity.DiffId);
            _arrival = new CardArrivalAnimation(this);
            UpdateClock();

            Control ReadyFooter()
            {
                var footer = new StackPanel { Spacing = 8, Margin = new Thickness(0, 7, 0, 0) };
                var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                if (activity.Phase == "ready")
                {
                    var badge = StudioAttentionStyle.NewBadge(11);
                    label.Children.Add(badge);

                    task.Click += (_, _) =>
                    {
                        _reviewed = true;
                        badge.IsVisible = false;
                        _attention.Stop();
                        base.Background = StudioTheme.Brush(StudioAttentionStyle.DimBackground);
                    };
                }

                var caption = activity.Phase == "blocked"
                    ? "Update needs attention"
                    : activity.Preview is { } preview
                        ? CountText.Format(preview.FileCount, "file", "files") + " · " + CountText.Format(preview.ChangeCount, "change", "changes")
                        : "";

                var action = activity.Phase == "blocked"
                    ? "Try applying again"
                    : "Apply update";

                label.Children.Add(new StudioCaptionView { Text = caption, FontSize = 11, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center });
                footer.Children.Add(label);
                if (activity.Preview?.ChangesData == true)
                {
                    var note = new TextBlock { Text = "Game data changes", FontSize = 11, Foreground = Brushes.Wheat };
                    ToolTip.SetTip(note, "Changes authored game data. Check compatibility with saved progress before applying.");
                    footer.Children.Add(note);
                }
                var apply = new Button { Content = StudioIcons.Label(action, StudioIcons.Check, 14, 6), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
                if (activity.Phase == "blocked")
                    ActionButtonStyle.Amber(apply);
                else
                    ActionButtonStyle.Green(apply);
                apply.IsEnabled = activity.CanApply;
                AutomationProperties.SetAutomationId(apply, "ActivityApplyUpdate");
                AutomationProperties.SetName(apply, action);
                ToolTip.SetShowOnDisabled(apply, true);
                ToolTip.SetTip(apply, activity.CanApply
                    ? "Recheck and apply this update, then reload the game. Save editor work first."
                    : "Application was not confirmed. Check the game's history before creating another request.");
                apply.Click += async (_, _) => await RequestAsync(ActivityActionEnum.ApplyUpdate);
                footer.Children.Add(apply);

                return footer;
            }

            static Border Divider(string id)
            {
                var line = new Border { Height = 1, Background = StudioTheme.Brush("#365069"), Margin = new Thickness(0, 2) };
                AutomationProperties.SetAutomationId(line, id);

                return line;
            }

            async Task RequestAsync(ActivityActionEnum action)
            {
                if (ActionRequestedEvt != null)
                    await ActionRequestedEvt(new ActivityActionRequestDto(projectId, activity.DiffId, action));
            }
        }

        public void SetActive(bool active)
        {
            _active = active;
            _arrival.SetActive(active);
            if (active && !_reviewed && _activity.IsResource == false && _activity.Phase == "ready" && this.GetVisualRoot() != null)
                _attention.Start();
            else
                _attention.Stop();
            _spinner.SetActive(active && _activity.Phase is "waiting" or "processing" or "applying" or "rejected");
            foreach (var failure in _failures)
                failure.SetActive(active);
        }

        public void PopIn()
            => _arrival.Play();

        public void UpdateClock()
        {
            var finished = _activity.FinishedAt
                ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            var elapsed = TimeSpan.FromMilliseconds(Math.Max(0, finished - _activity.StartedAt));

            var phase = _activity.IsResource
                ? _activity.Phase switch { "ready" => "Ready to save", "processing" => "Downloading resource", "applying" => "Saving resource", "resource-error" => "Resource needs attention", _ => "Resource · " + _activity.Phase }
                : _activity.Phase == "ready"
                    ? "Ready to apply"
                : _activity.Phase == "processing"
                    ? "Checking update"
                    : _activity.Phase == "rejected"
                ? _activity.PendingBody == null
                    ? "Waiting for correction"
                    : "Update needs attention"
                : _activity.Phase == "succeeded"
                    ? "Applied"
                    : char.ToUpperInvariant(_activity.Phase[0]) + _activity.Phase[1..];

            _clock.Text = phase + " · " + (int)elapsed.TotalMinutes + ":" + elapsed.Seconds.ToString("00");
        }

        public void Dispose()
        {
            _active = false;
            _arrival.Dispose();
            _attention.Stop();
            _spinner.SetActive(false);
            if (_logo is IDisposable disposable)
                disposable.Dispose();
            foreach (var failure in _failures)
                failure.Dispose();
        }
    }
}
