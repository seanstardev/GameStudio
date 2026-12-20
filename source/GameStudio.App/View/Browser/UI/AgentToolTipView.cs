using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace GameStudio.App
{
    /// <summary>Builds rating and availability content inside the standard tooltip so its theme stays intact.</summary>
    internal sealed class AgentToolTipView : StackPanel
    {
        private readonly TextBlock _name = Text(19, FontWeight.SemiBold);
        private readonly TextBlock _host = Text(11);
        private readonly TextBlock _description = Text(12);
        private readonly TextBlock _status = Text(10, FontWeight.SemiBold);
        private readonly Border _badge;
        private readonly SleepIndicatorView _sleep = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 0, 0) };
        private bool _sleeping;
        private bool _presented;
        private readonly StackPanel _timing = new() { Spacing = 3 };
        private readonly TextBlock _availability = Text(12, FontWeight.Medium);
        private readonly TextBlock _wake = Text(11);
        private readonly TextBlock _usage = Text(13, FontWeight.Medium);
        private readonly Border _usageCard;
        private readonly StackPanel _ratings = new() { Spacing = 9 };
        private readonly TextBlock _notes = Text(13, FontWeight.Medium);
        private readonly Border _notesCard;
        private readonly WrapPanel _tags = new() { Orientation = Orientation.Horizontal, ItemSpacing = 5, LineSpacing = 5 };
        private readonly TextBlock _activity = Text(11, FontWeight.Medium);

        private readonly IBrush[] _colours =
        {
            AgentRatingPalette.Create(1),
            AgentRatingPalette.Create(2),
            AgentRatingPalette.Create(3),
            AgentRatingPalette.Create(4),
            AgentRatingPalette.Create(5)
        };

        private AgentDefinitionDto? _agent;

        // The icon remains owned by the main button. A visual brush mirrors it without IO.
        public AgentToolTipView(AgentDefinitionDto agent, Control icon)
        {
            ArgumentNullException.ThrowIfNull(agent);
            ArgumentNullException.ThrowIfNull(icon);
            base.Width = 304;
            base.MaxWidth = 304;
            base.Spacing = 12;
            base.Margin = new Thickness(4);
            base.IsHitTestVisible = false;
            AutomationProperties.SetAutomationId(this, "AgentProfile-" + agent.Id);
            var identity = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 10 };

            identity.Children.Add(new Border
            {
                Width = 38, Height = 38, CornerRadius = new CornerRadius(10),
                Background = Tint(18), VerticalAlignment = VerticalAlignment.Center,
                Child = new Rectangle { Width = 24, Height = 24, Fill = new VisualBrush(icon) { Stretch = Stretch.Uniform } }
            });

            var title = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            _name.TextWrapping = TextWrapping.NoWrap;
            _name.TextTrimming = TextTrimming.CharacterEllipsis;
            _host.Opacity = 0.65;
            title.Children.Add(_name);
            title.Children.Add(_host);
            Grid.SetColumn(title, 1);
            identity.Children.Add(title);

            _badge = new Border
            {
                Padding = new Thickness(9, 4), CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1), BorderBrush = Brush("#668A78"), Background = Brushes.Transparent,
                VerticalAlignment = VerticalAlignment.Center, Child = _status
            };

            _status.Foreground = Brush("#B2CFBF");
            Grid.SetColumn(_badge, 2);
            identity.Children.Add(_badge);
            Grid.SetColumn(_sleep, 2);
            identity.Children.Add(_sleep);
            base.Children.Add(identity);

            base.AttachedToVisualTree += (_, _) =>
            {
                _presented = true;
                _sleep.SetActive(_sleeping);
            };

            base.DetachedFromVisualTree += (_, _) =>
            {
                _presented = false;
                _sleep.SetActive(false);
            };

            _description.Opacity = 0.8;
            _description.MaxLines = 2;
            base.Children.Add(_description);

            _timing.Children.Add(_availability);
            _wake.Opacity = 0.65;
            _timing.Children.Add(_wake);
            base.Children.Add(_timing);
            _usageCard = GuidanceCard("BEFORE YOU START", _usage, Brush("#D6A34D"), new SolidColorBrush(Color.FromArgb(25, 232, 178, 72)));

            base.Children.Add(_usageCard);
            base.Children.Add(Divider());
            var ratingHeading = Text(12, FontWeight.SemiBold, "Ratings");
            ratingHeading.Margin = new Thickness(0, 0, 0, -3);
            base.Children.Add(ratingHeading);
            base.Children.Add(_ratings);
            _notes.Foreground = Brush("#ADB4BD");
            _notesCard = GuidanceCard("NOTES", _notes, Brush("#66717E"), Tint(18));
            base.Children.Add(_notesCard);
            base.Children.Add(_tags);
            base.Children.Add(Divider());
            var footer = new StackPanel { Spacing = 4 };
            _activity.IsVisible = false;
            footer.Children.Add(_activity);
            var hint = Text(10, FontWeight.Normal, "Right-click for page and availability options");
            hint.Opacity = 0.6;
            footer.Children.Add(hint);
            base.Children.Add(footer);
            Update(agent, null, 0, DateTimeOffset.UtcNow);
        }

        public void Update(AgentDefinitionDto agent, DateTimeOffset? wakeAt, int activityCount, DateTimeOffset now)
        {
            ArgumentNullException.ThrowIfNull(agent);
            if (ReferenceEquals(_agent, agent) == false)
            {
                _agent = agent;
                _name.Text = agent.Name;
                _host.Text = new Uri(agent.Url).IdnHost;
                SetOptional(_description, agent.Description);
                SetOptional(_usageCard, agent.UsageInstruction);
                _usage.Text = agent.UsageInstruction;
                SetOptional(_notesCard, agent.Notes);
                _notes.Text = agent.Notes;
                RenderRatings(agent.Ratings);
                _tags.Children.Clear();
                foreach (var tag in agent.Tags.Take(4))
                {
                    var tagLabel = Text(10, FontWeight.Medium, tag);
                    tagLabel.MaxLines = 1;
                    tagLabel.MaxWidth = 130;
                    _tags.Children.Add(new Border
                    {
                        Padding = new Thickness(7, 3), CornerRadius = new CornerRadius(5),
                        Background = Tint(18), Child = tagLabel
                    });
                }
                if (agent.Tags.Count > 4)
                    _tags.Children.Add(Text(10, FontWeight.Normal, "+" + (agent.Tags.Count - 4) + " more"));
                _tags.IsVisible = DevelopmentSwitches.GlobalAgentTagsEnabled && agent.Tags.Count > 0;
            }

            var sleeping = !agent.Disabled && wakeAt is { } until && until > now;

            _status.Text = agent.Disabled
                ? "Disabled"
                : sleeping
                    ? "Sleeping"
                    : activityCount > 0
                        ? "Working"
                        : "";

            _badge.IsVisible = !sleeping && (agent.Disabled || activityCount > 0);

            _badge.BorderBrush = Brush(agent.Disabled
                ? "#826C54"
                : "#668A78");

            _status.Foreground = Brush(agent.Disabled
                ? "#D6A34D"
                : "#B2CFBF");

            _sleeping = sleeping;
            _sleep.SetActive(sleeping && _presented);

            _timing.IsVisible = sleeping || agent.Disabled && !string.IsNullOrWhiteSpace(agent.DisabledReason);

            _availability.Text = sleeping
                ? "Sleeping · " + Duration(wakeAt.GetValueOrDefault() - now) + " remaining"
                : agent.Disabled
                    ? agent.DisabledReason
                    : "";

            _wake.IsVisible = sleeping;

            _wake.Text = sleeping
                ? "Returns " + wakeAt.GetValueOrDefault().ToLocalTime().ToString("ddd d MMM yyyy, HH:mm", CultureInfo.CurrentCulture) + " (local time)"
                : "";

            _activity.IsVisible = activityCount > 0;

            _activity.Text = activityCount == 1
                ? "1 activity running across open games"
                : activityCount + " activities running across open games";
        }

        private void RenderRatings(AgentRatingsDto ratings)
        {
            _ratings.Children.Clear();
            foreach (var category in Enum.GetValues<AgentRatingEnum>())
            {
                var score = ratings.Get(category);
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
                var label = new StackPanel { Spacing = 1 };
                label.Children.Add(Text(12, FontWeight.Medium, category.ToString()));
                var explanation = Text(10, FontWeight.Normal, Meaning(category));
                explanation.Opacity = 0.6;
                label.Children.Add(explanation);
                row.Children.Add(label);
                var scale = new UniformGrid { Rows = 1, Columns = 5, Width = 122, ColumnSpacing = 3, UseLayoutRounding = false, VerticalAlignment = VerticalAlignment.Center };
                for (var rank = 1; rank <= 5; rank++)
                {
                    var segment = new Border
                    {
                        Height = 13, CornerRadius = new CornerRadius(3), Tag = rank, UseLayoutRounding = false,
                        Background = rank <= score
                            ? _colours[rank - 1]
                            : Tint(35)
                    };

                    AutomationProperties.SetAutomationId(segment, "AgentProfileRating-" + category + "-" + rank);
                    scale.Children.Add(segment);
                }
                Grid.SetColumn(scale, 1);
                row.Children.Add(scale);

                AutomationProperties.SetName(row, score == 0
                    ? category + ": not rated"
                    : category + ": " + score + " of 5");

                _ratings.Children.Add(row);
            }
        }

        private static string Meaning(AgentRatingEnum category)
            => category switch
            {
                AgentRatingEnum.Availability => "Access & limits",
                AgentRatingEnum.Intelligence => "Reasoning & quality",
                AgentRatingEnum.Speed => "Response pace",
                AgentRatingEnum.Integration => "Works with Studio",
                _ => throw new ArgumentOutOfRangeException(nameof(category))
            };

        private static string Duration(TimeSpan remaining)
        {
            if (remaining.TotalMinutes < 1)
                return "less than a minute";

            var rounded = TimeSpan.FromMinutes(Math.Ceiling(remaining.TotalMinutes));
            var parts = new List<string>();
            if (rounded.Days > 0)
                parts.Add(rounded.Days + "d");
            if (rounded.Hours > 0)
                parts.Add(rounded.Hours + "hr");
            if (rounded.Minutes > 0)
                parts.Add(rounded.Minutes + "m");

            return string.Join(" ", parts);
        }

        private static Border GuidanceCard(string heading, TextBlock text, IBrush accent, IBrush background)
        {
            text.MaxLines = 3;
            var content = new StackPanel { Spacing = 5 };
            content.Children.Add(Text(10, FontWeight.Bold, heading));
            content.Children.Add(text);

            return new Border
            {
                Padding = new Thickness(12, 10), CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(3, 0, 0, 0), BorderBrush = accent,
                Background = background, Child = content
            };
        }

        private static TextBlock Text(double size)
            => Text(size, FontWeight.Normal);

        private static TextBlock Text(double size, FontWeight weight, string? text = null)
            => new()
            {
                Text = text, FontSize = size, FontWeight = weight, TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis
            };

        private static Border Divider()
            => new() { Height = 1, Background = Tint(38) };

        private static SolidColorBrush Tint(byte alpha)
            => new(Color.FromArgb(alpha, 160, 160, 160));

        private static SolidColorBrush Brush(string colour)
            => new(Color.Parse(colour));

        private static void SetOptional(Control control, string text)
        {
            control.IsVisible = string.IsNullOrWhiteSpace(text) == false;
            if (control is TextBlock block)
                block.Text = text;
        }
    }
}
