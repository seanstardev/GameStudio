using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace GameStudio.App
{
    /// <summary>Shows the individual failure entry and lets the user expand its diagnostic details.</summary>
    internal sealed class ActivityFailureView : Border, IDisposable
    {
        private readonly ActivityFailureDto _failure;
        private readonly ActivityPresentationEnum _presentation;
        private readonly Control _full;
        private readonly Control _rail;
        private readonly CardArrivalAnimation _arrival;

        public string FailureId
            => _failure.Id;
        public bool IsExpanded { get; private set; } = true;
        public event Func<ActivityActionRequestDto, Task>? ActionRequestedEvt;
        public event Action<string, bool>? ExpansionChangedEvt;

        public ActivityFailureView(string projectId, DiffActivityDto activity, ActivityFailureDto failure, ActivityPresentationEnum presentation)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(projectId);
            ArgumentNullException.ThrowIfNull(activity);

            _failure = failure
                ?? throw new ArgumentNullException(nameof(failure));

            _presentation = presentation;
            var title = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 4, RowSpacing = 3 };
            var time = DateTimeOffset.FromUnixTimeMilliseconds(failure.OccurredAt).ToLocalTime();
            var receivedAt = time.ToString("dd MMM yyyy, HH:mm:ss");
            var faultNumber = new StudioCaptionView { Text = "#" + failure.Number, FontSize = 11, Foreground = Brushes.LightSalmon };
            var timestamp = new StudioCaptionView { Text = receivedAt, FontSize = 11, Foreground = Brushes.LightSalmon };
            AutomationProperties.SetAutomationId(faultNumber, "ActivityFailureNumber");
            AutomationProperties.SetAutomationId(timestamp, "ActivityFailureTimestamp");
            title.Children.Add(faultNumber);
            Grid.SetRow(timestamp, 1);
            Grid.SetColumnSpan(timestamp, 3);
            title.Children.Add(timestamp);

            var collapse = Toggle("Collapse #" + failure.Number, presentation == ActivityPresentationEnum.Board
                ? "M15 5 L8 12 L15 19"
                : "M6 15 L12 9 L18 15");

            Grid.SetColumn(collapse, 1);
            title.Children.Add(collapse);

            var text = ActivityDetailsView.MessageButton(this, activity, new ActivityMessageView(failure.Summary, Brushes.LightSalmon), failure);

            var label = new StudioIconCaptionView { Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            label.Children.Add(StudioIcons.Create(StudioIcons.SpeechBubble, Brushes.White, 16));
            label.Children.Add(new StudioCaptionView
            {
                Text = "Post correction", FontSize = 12, FontWeight = FontWeight.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });
            label.Children.Add(StudioIcons.Create(StudioIcons.Upload, Brushes.White, 16));

            var post = new Button
            {
                Content = label, Height = 30, Padding = new Thickness(7, 4),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center
            };

            PromptRequestStyle.ApplyUpload(post, PromptRequestModeEnum.PromptOnly);
            AutomationProperties.SetName(post, "Post correction: " + activity.Provider + " — #" + failure.Number);
            post.Click += async (_, _) => await RequestAsync(ActivityActionEnum.PostError);
            var close = CloseButton();
            Grid.SetColumn(close, 2);
            title.Children.Add(close);
            if (presentation == ActivityPresentationEnum.Board)
            {
                var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), RowSpacing = 4 };
                layout.Children.Add(title);
                Add(layout, Divider(), 1);
                Add(layout, text, 2);
                Add(layout, post, 3);
                _full = layout;
            }
            else
            {
                var stack = new StackPanel { Spacing = 7 };
                stack.Children.Add(title);
                stack.Children.Add(Divider());
                stack.Children.Add(text);
                stack.Children.Add(post);
                _full = stack;
            }

            var number = new CollapsedCardStatusView(StudioIcons.ActivityFault, "#" + failure.Number, Brushes.LightSalmon);
            var rail = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), RowSpacing = 5 };
            if (presentation == ActivityPresentationEnum.Board)
            {
                rail.Children.Add(CloseButton());
                Add(rail, Toggle("Expand #" + failure.Number, "M9 5 L16 12 L9 19"), 1);
                var body = CardDetailsButtonFactory.Create(number, "ActivityFailureCollapsedBody", "View #" + failure.Number + " details");
                body.Click += async (_, _) => await ActivityDetailsView.ShowAsync(this, activity, failure);
                Add(rail, body, 2);
            }
            else
            {
                rail.RowDefinitions = new RowDefinitions("Auto");
                rail.ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto");
                rail.ColumnSpacing = 8;
                number.Margin = new Thickness(0);
                var summary = new StudioCaptionView { Text = "Fault · " + receivedAt, FontSize = 11, Foreground = Brushes.LightSalmon, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                var compact = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
                compact.Children.Add(number);
                Grid.SetColumn(summary, 1);
                compact.Children.Add(summary);
                var body = CardDetailsButtonFactory.Create(compact, "ActivityFailureCollapsedBody", "View #" + failure.Number + " details");
                body.MinHeight = 40;
                body.Click += async (_, _) => await ActivityDetailsView.ShowAsync(this, activity, failure);
                Grid.SetColumnSpan(body, 2);
                rail.Children.Add(body);
                var expand = Toggle("Expand #" + failure.Number, StudioIcons.Chevron);
                Grid.SetColumn(expand, 2);
                rail.Children.Add(expand);
                var dismiss = CloseButton();
                Grid.SetColumn(dismiss, 3);
                rail.Children.Add(dismiss);
            }
            _rail = rail;
            ToolTip.SetTip(rail, "#" + failure.Number + " · " + receivedAt + " · Click for details, or expand to review");
            base.Padding = new Thickness(9);
            base.CornerRadius = new CornerRadius(8);
            base.Background = StudioTheme.Brush("#291F2A");
            base.BorderBrush = StudioTheme.Brush("#7C4758");
            base.BorderThickness = new Thickness(1);
            _arrival = new CardArrivalAnimation(this);

            base.VerticalAlignment = presentation == ActivityPresentationEnum.Board
                ? VerticalAlignment.Stretch
                : VerticalAlignment.Top;

            AutomationProperties.SetAutomationId(this, "ActivityFailure-" + failure.Id);
            SetExpanded(true);

            Button CloseButton()
            {
                var button = StudioIcons.CloseButton(Brushes.LightSalmon, 24, 12);
                button.CornerRadius = new CornerRadius(8);
                button.HorizontalAlignment = HorizontalAlignment.Right;
                button.VerticalAlignment = VerticalAlignment.Top;

                AutomationProperties.SetAutomationId(button, "ActivityFailureClose");
                AutomationProperties.SetName(button, "Remove #" + failure.Number);
                ToolTip.SetTip(button, "Remove this failure");
                button.Click += async (_, _) => await RequestAsync(ActivityActionEnum.RemoveFailure);

                return button;
            }

            Button Toggle(string caption, string icon)
            {
                var button = new Button { Content = StudioIcons.Create(icon, Brushes.LightSalmon, 12), Width = 24, Height = 24, Padding = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Right };
                AutomationProperties.SetName(button, caption);
                ToolTip.SetTip(button, caption);

                button.Click += (_, _) =>
                {
                    SetExpanded(IsExpanded == false);
                    ExpansionChangedEvt?.Invoke(failure.Id, IsExpanded);
                };

                return button;
            }

            async Task RequestAsync(ActivityActionEnum action)
            {
                if (ActionRequestedEvt != null)
                    await ActionRequestedEvt(new ActivityActionRequestDto(projectId, activity.DiffId, action, failure.Id));
            }
        }

        public void SetExpanded(bool expanded)
        {
            IsExpanded = expanded;

            base.Child = expanded
                ? _full
                : _rail;

            if (_presentation == ActivityPresentationEnum.Board)
            {
                var width = expanded
                    ? ActivityCardView.BoardWidth - ActivityCardView.CardPadding
                    : 44;

                base.Width = width;
                base.MinWidth = width;
                base.MaxWidth = width;
            }
        }

        public void SetActive(bool active)
            => _arrival.SetActive(active);

        public void PopIn()
            => _arrival.Play();

        public void Dispose()
            => _arrival.Dispose();

        private static Border Divider()
            => new() { Height = 1, Background = StudioTheme.Brush("#654453") };

        private static void Add(Grid grid, Control control, int row)
        {
            Grid.SetRow(control, row);
            grid.Children.Add(control);
        }
    }
}
