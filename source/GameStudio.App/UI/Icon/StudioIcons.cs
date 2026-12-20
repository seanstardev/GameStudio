using System;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace GameStudio.App
{
    /// <summary>Combines generated artwork with the rendering helpers used by Studio controls.</summary>
    internal static partial class StudioIcons
    {
        public static Control CreateAwake()
        {
            return Create(ThumbsUp, Brushes.LightSlateGray);
        }

        public static Grid Title(string title, string? icon, double fontSize = 22)
            => CreateTitle(title, icon, fontSize, Brushes.LightSteelBlue);

        public static Grid OverlayTitle(string title, string? icon, IBrush? brush = null)
            => CreateTitle(title, icon, 22, brush
                ?? Brushes.LightSteelBlue);

        private static Grid CreateTitle(string title, string? icon, double fontSize, IBrush brush)
        {
            ArgumentNullException.ThrowIfNull(title);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };

            row.ColumnSpacing = icon == null
                ? 0
                : 12;

            var iconSize = Math.Ceiling(fontSize + 2);
            if (iconSize % 2 == 0)
                iconSize++;
            if (icon != null)
                row.Children.Add(Create(icon, brush, iconSize));

            var text = new StudioCaptionView
            {
                Text = title, FontSize = fontSize, FontWeight = FontWeight.SemiBold, IsHeading = true,
                VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap
            };

            Grid.SetColumn(text, 1);
            row.Children.Add(text);

            return row;
        }

        public static Button RoundButton(string icon, string title)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(title);

            var button = new Button
            {
                Content = Create(icon, StudioTheme.Brush("#BED3EC"), 16),
                Width = 32, Height = 32, CornerRadius = new Avalonia.CornerRadius(16), Padding = new Avalonia.Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                Background = StudioTheme.Brush("#1E293B"),
                BorderBrush = StudioTheme.Brush("#475569"), BorderThickness = new Avalonia.Thickness(1)
            };

            ToolTip.SetTip(button, title);
            Avalonia.Automation.AutomationProperties.SetName(button, title);

            return button;
        }

        public static Control Create(string data, IBrush brush, double size = 16)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(data);
            ArgumentNullException.ThrowIfNull(brush);

            var geometry = StreamGeometry.Parse(data);

            var stroke = data == Camera
                ? 2.08
                : 1.8;

            var pen = new Pen(brush, stroke, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);

            var boundsCentre = data == Agent
                ? geometry.Bounds.Center
                : geometry.GetWidenedGeometry(pen).Bounds.Center;

            // Remove float noise before centring: nominal zero/half-unit offsets must stay exact.
            var centre = new Avalonia.Point(Math.Round(boundsCentre.X, 5), Math.Round(boundsCentre.Y, 5));
            var canvas = new Canvas { Width = 25, Height = 25 };
            var artwork = new Canvas { Width = 24, Height = 24, UseLayoutRounding = false };
            Canvas.SetLeft(artwork, 0.5);
            Canvas.SetTop(artwork, 0.5);
            canvas.Children.Add(artwork);
            artwork.Children.Add(new Path
            {
                Width = 24, Height = 24, Stretch = Stretch.None,
                Data = geometry,
                RenderTransform = new TranslateTransform(12 - centre.X, 12 - centre.Y),
                Fill = data == Agent
                    ? brush
                    : null,
                Stroke = data == Agent
                    ? null
                    : brush,
                StrokeThickness = stroke,
                StrokeLineCap = PenLineCap.Round,
                StrokeJoin = PenLineJoin.Round
            });

            if (data == HtmlFile)
            {
                var badge = new Border { Width = 22, Height = 10, CornerRadius = new Avalonia.CornerRadius(2), Background = brush };
                Canvas.SetLeft(badge, 1);
                Canvas.SetTop(badge, 10);
                artwork.Children.Add(badge);

                artwork.Children.Add(new Path
                {
                    Data = StreamGeometry.Parse("M6 12 L3.5 15 L6 18 M18 12 L20.5 15 L18 18 M14 11.5 L10.5 18.5"),
                    Stroke = StudioTheme.Brush("#0B1625"), StrokeThickness = 1.6,
                    StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round
                });
            }

            if (data == Checkpoint)
            {
                artwork.Children.Add(new Path
                {
                    Data = StreamGeometry.Parse(
                        "M3 5 C4.5 3 6 2 7.5625 1.875 V5.875 C6 6 4.5 7 3 9 Z "
                        + "M12.5 4 C14.25 5.5 15.875 6.25 17.4375 6.125 V10.125 C15.875 10.25 14.25 9.5 12.5 8 Z "
                        + "M7.5625 5.875 C9.125 5.75 10.75 6.5 12.5 8 V12 C10.75 10.5 9.125 9.75 7.5625 9.875 Z "
                        + "M17.4375 10.125 C19 10 20.5 9 22 7 V11 C20.5 13 19 14 17.4375 14.125 Z "
                        + "M3 13 C4.5 11 6 10 7.5625 9.875 V13.875 C6 14 4.5 15 3 17 Z "
                        + "M12.5 12 C14.25 13.5 15.875 14.25 17.4375 14.125 V18.125 C15.875 18.25 14.25 17.5 12.5 16 Z"),
                    Fill = brush, RenderTransform = new TranslateTransform(12 - centre.X, 12 - centre.Y)
                });
            }

            return new Viewbox
            {
                UseLayoutRounding = false,
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                Child = canvas,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
        }

        public static Button CloseButton(IBrush brush, double size = 30, double iconSize = 14)
        {
            ArgumentNullException.ThrowIfNull(brush);

            return new Button
            {
                Content = Create(Clear, brush, iconSize), Width = size, Height = size, MinWidth = 0, MinHeight = 0,
                UseLayoutRounding = false,
                Padding = new Avalonia.Thickness(0), CornerRadius = new Avalonia.CornerRadius(size / 2),
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
            };
        }

        public static Control CreateFilled(string data, IBrush brush, double size = 16)
        {
            var icon = (Viewbox)Create(data, brush, size);
            var artwork = (Canvas)((Canvas)icon.Child!).Children[0];
            var path = (Path)artwork.Children[0];
            path.Fill = brush;
            path.StrokeThickness = 0;

            return icon;
        }

        public static StackPanel Label(string text, string data, double iconSize = 16, double spacing = 8)
            => LabelWithColour(text, data, iconSize, spacing, StudioTheme.Brush("#B7C8DF"));

        public static StackPanel LabelWithColour(string text, string data, double iconSize, double spacing, IBrush colour)
        {
            ArgumentNullException.ThrowIfNull(text);
            var row = new StudioIconCaptionView { Spacing = spacing };
            var icon = Create(data, colour, iconSize);
            row.Children.Add(icon);
            row.Children.Add(new StudioCaptionView { Text = text, VerticalAlignment = VerticalAlignment.Center });

            return row;
        }

        public static Border Pill(Control content)
        {
            ArgumentNullException.ThrowIfNull(content);

            return new Border
            {
                Child = content, Padding = new Avalonia.Thickness(10, 5, 12, 5), CornerRadius = new Avalonia.CornerRadius(14),
                BorderThickness = new Avalonia.Thickness(1), BorderBrush = StudioTheme.Brush("#405A73"), HorizontalAlignment = HorizontalAlignment.Left
            };
        }

        public static Grid Dropdown(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8, UseLayoutRounding = false };
            row.Children.Add(new StudioCaptionView { Text = text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var arrow = Create(Chevron, StudioTheme.Brush("#AFC3DA"), 14);
            Grid.SetColumn(arrow, 1);
            row.Children.Add(arrow);

            return row;
        }
    }
}
