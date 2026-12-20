using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace GameStudio.App
{
    internal sealed class AgentDiffFormatView : Border
    {
        private readonly Button[] _choices;
        public AgentDiffFormatEnum Selected { get; private set; }
        public event Action? SelectionChangedEvt;

        public AgentDiffFormatView()
        {
            var grid = new UniformGrid { Columns = 2, Rows = 2 };
            base.Margin = new Thickness(-3);

            base.SizeChanged += (_, _) =>
            {
                var wide = base.Bounds.Width >= 536;

                grid.Columns = wide
                    ? 4
                    : 2;

                grid.Rows = wide
                    ? 1
                    : 2;
            };

            _choices = new[]
            {
                SegmentedChoiceStyle.Create(AgentDiffFormats.DefaultCaption),
                SegmentedChoiceStyle.Create("Aider"),
                SegmentedChoiceStyle.Create("V4A"),
                SegmentedChoiceStyle.Create("Aider Explicit")
            };

            for (var index = 0; index < _choices.Length; index++)
            {
                var value = index switch
                {
                    0 => AgentDiffFormatEnum.Default,
                    1 => AgentDiffFormatEnum.Aider,
                    2 => AgentDiffFormatEnum.V4A,
                    _ => AgentDiffFormatEnum.AiderExplicit
                };

                var button = _choices[index];
                button.Tag = value;
                button.MinWidth = 0;
                button.Padding = new Thickness(4, 4);
                button.Margin = new Thickness(3);
                button.Height = 36;
                button.CornerRadius = new CornerRadius(7);
                ToolTip.SetTip(button, value == AgentDiffFormatEnum.Default
                    ? "Follow Studio's default patch format as it changes."
                    : "Always request " + button.Content + " patches from this agent.");
                AutomationProperties.SetAutomationId(button, "AgentDiffFormat-" + value);
                button.Click += (_, _) => Select(value);
                grid.Children.Add(button);
            }
            base.Child = grid;
            Select(AgentDiffFormatEnum.Default);
        }

        public void Select(AgentDiffFormatEnum value)
        {
            if (Enum.IsDefined(value) == false)
                throw new ArgumentOutOfRangeException(nameof(value));
            Selected = value;
            _choices[0].Content = AgentDiffFormats.DefaultCaption;
            foreach (var button in _choices)
            {
                var selected = Equals(button.Tag, value);
                SegmentedChoiceStyle.Select(button, selected);

                button.Background = StudioTheme.Brush(selected
                    ? "#163B50"
                    : "#0D1725");

                button.BorderBrush = StudioTheme.Brush(selected
                    ? "#42ACDB"
                    : "#33465F");

                button.FontWeight = selected
                    ? FontWeight.SemiBold
                    : FontWeight.Normal;
            }
            SelectionChangedEvt?.Invoke();
        }
    }
}
