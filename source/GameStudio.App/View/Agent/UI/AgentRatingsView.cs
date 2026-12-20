using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

namespace GameStudio.App
{
    /// <summary>Displays the selected agent's ratings and the guidance for interpreting them.</summary>
    internal sealed class AgentRatingsView : StackPanel
    {
        private readonly AgentRatingsModel _model;
        private readonly Dictionary<AgentRatingEnum, Button[]> _boxes = new();

        private readonly IBrush[] _colours =
        {
            AgentRatingPalette.Create(1),
            AgentRatingPalette.Create(2),
            AgentRatingPalette.Create(3),
            AgentRatingPalette.Create(4),
            AgentRatingPalette.Create(5)
        };

        private string? _agentId;

        public AgentRatingsView(AgentRatingsModel model)
        {
            _model = model
                ?? throw new ArgumentNullException(nameof(model));

            base.Spacing = 6;
            base.VerticalAlignment = VerticalAlignment.Top;
            base.Children.Add(new StudioCaptionView { IsHeading = true, Text = "Ratings", FontSize = 15, FontWeight = FontWeight.SemiBold });
            foreach (var category in Enum.GetValues<AgentRatingEnum>())
            {
                var content = new StackPanel { Spacing = 6 };
                content.Children.Add(new TextBlock { Text = category.ToString(), FontSize = 12, FontWeight = FontWeight.SemiBold });

                var scale = new Grid { ColumnDefinitions = new ColumnDefinitions("*,3,*,3,*,3,*,3,*,12,32"), ColumnSpacing = 0, Height = 32, HorizontalAlignment = HorizontalAlignment.Center, UseLayoutRounding = false };
                var boxes = new Button[6];
                for (var index = 0; index < boxes.Length; index++)
                {
                    var rank = index;

                    object caption = rank == 0
                        ? QuestionGlyph()
                        : "";

                    var box = new Button
                    {
                        Content = caption, Tag = rank, MinWidth = 0, MinHeight = 0, Height = 32,
                        Padding = new Thickness(0), CornerRadius = new CornerRadius(rank == 0
                            ? 16
                            : 3), FontSize = 14,
                        UseLayoutRounding = false,
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
                    };

                    box.Template = new FuncControlTemplate<Button>((control, _) =>
                    {
                        var face = new Border
                        {
                            CornerRadius = control.CornerRadius, BorderThickness = new Thickness(rank == 0
                                ? 1
                                : 0),
                            Child = new ContentPresenter { Content = control.Content, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center }
                        };

                        face.Bind(Border.BackgroundProperty, control.GetObservable(Button.BackgroundProperty));
                        face.Bind(Border.BorderBrushProperty, control.GetObservable(Button.BorderBrushProperty));

                        return face;
                    });

                    AutomationProperties.SetAutomationId(box, "AgentRating-" + category.ToString().ToLowerInvariant() + "-" + rank);

                    var description = rank == 0
                        ? category + ": unknown (clear rating)"
                        : category + ": " + rank + " of 5";

                    AutomationProperties.SetName(box, description);
                    ToolTip.SetTip(box, description);

                    box.Click += (_, _) =>
                    {
                        if (_agentId == null)
                            return;
                        _model.Set(_agentId, category, rank);
                        Refresh();
                    };

                    Grid.SetColumn(box, index == 0
                        ? 10
                        : (index - 1) * 2);
                    scale.Children.Add(box);
                    boxes[index] = box;
                }

                var lastWidth = -1.0;
                var lastScaling = -1.0;

                content.LayoutUpdated += (_, _) =>
                {
                    var width = content.Bounds.Width;

                    var scaling = TopLevel.GetTopLevel(content)?.RenderScaling
                        ?? 1;

                    if (width <= 0 || (Math.Abs(width - lastWidth) < 0.001 && scaling == lastScaling))
                        return;
                    lastWidth = width;
                    lastScaling = scaling;
                    var gap = Math.Round(3 * scaling);
                    var resetGap = Math.Round(12 * scaling);
                    var reset = Math.Round(32 * scaling);
                    var cell = Math.Max(0, Math.Floor((width * scaling - 4 * gap - resetGap - reset) / 5));
                    for (var index = 0; index < 5; index++)
                    {
                        scale.ColumnDefinitions[index * 2].Width = new GridLength(cell / scaling);
                        if (index < 4)
                            scale.ColumnDefinitions[index * 2 + 1].Width = new GridLength(gap / scaling);
                    }
                    scale.ColumnDefinitions[9].Width = new GridLength(resetGap / scaling);
                    scale.ColumnDefinitions[10].Width = new GridLength(reset / scaling);
                    scale.Width = (5 * cell + 4 * gap + resetGap + reset) / scaling;
                };

                content.Children.Add(scale);
                _boxes.Add(category, boxes);

                base.Children.Add(new Border
                {
                    Child = content, Padding = new Thickness(12, 7), CornerRadius = new CornerRadius(8),
                    Background = StudioTheme.Brush("#142235"),
                    BorderBrush = StudioTheme.Brush("#30445C"), BorderThickness = new Thickness(1)
                });
            }
            Refresh();
        }

        // Centre the outline, including the dot, instead of the font line box.
        private static Control QuestionGlyph()
        {
            var text = new FormattedText("?", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI", FontStyle.Normal, FontWeight.SemiBold), 20, Brushes.White);

            var geometry = text.BuildGeometry(default)
                ?? StreamGeometry.Parse("M8 7 C8 1 18 1 18 7 C18 10 13 11 13 14 H10 C10 9 15 9 15 7 C15 4 11 4 11 7 Z M10 17 H13 V20 H10 Z");

            var ink = geometry.Bounds;

            return new Path
            {
                Data = geometry, Fill = Brushes.White, Width = ink.Width, Height = ink.Height,
                Stretch = Stretch.None, UseLayoutRounding = false,
                RenderTransform = new TranslateTransform(-ink.X, -ink.Y),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
        }

        public void ShowAgent(string? agentId)
        {
            _agentId = agentId;
            Refresh();
        }

        private void Refresh()
        {
            foreach (var (category, boxes) in _boxes)
            {
                var rating = _agentId == null
                    ? 0
                    : _model.Get(_agentId, category);

                for (var index = 0; index < boxes.Length; index++)
                {
                    var selected = index > 0 && index <= rating;
                    boxes[index].IsEnabled = _agentId != null;

                    boxes[index].Background = selected
                        ? _colours[index - 1]
                        : StudioTheme.Brush(index == 0
                            ? "#596169"
                            : "#303030");

                    boxes[index].BorderBrush = selected
                        ? _colours[index - 1]
                        : index == 0 && rating == 0
                            ? StudioTheme.Brush("#C0C8CD")
                            : Brushes.Transparent;

                    boxes[index].Foreground = selected || index == 0
                        ? Brushes.White
                        : Brushes.LightSlateGray;
                }
            }
        }
    }
}
