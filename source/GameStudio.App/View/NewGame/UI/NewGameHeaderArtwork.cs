using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace GameStudio.App
{
    /// <summary>Creates the decorative background for a new-game starting point.</summary>
    internal static class NewGameHeaderArtwork
    {
        public static Border Background(int index)
        {
            var art = new Grid { IsHitTestVisible = false };
            var ink = StudioTheme.Brush("#78D5FF");
            art.Children.Add(new Border
            {
                Background = ink, Opacity = 0.13,
                OpacityMask = Fade(0.15, 1)
            });

            var scene = new Canvas
            {
                Width = 220, Height = 108,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                OpacityMask = Fade(0, 1)
            };

            void Draw(string data, double opacity, bool outline = false)
            {
                scene.Children.Add(new Path
                {
                    Data = StreamGeometry.Parse(data),
                    Fill = outline
                        ? null
                        : ink,
                    Stroke = outline
                        ? ink
                        : null,
                    StrokeThickness = 1.5,
                    Opacity = opacity
                });
            }

            foreach (var layer in StudioIcons.HeaderLayers[index])
                Draw(layer.Path, layer.Opacity, layer.Outline);

            art.Children.Add(new Border
            {
                Child = scene,
                OpacityMask = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                    GradientStops = new GradientStops
                    {
                        new(Colors.White, 0.35),
                        new(Color.Parse("#62FFFFFF"), 0.59),
                        new(Color.Parse("#90FFFFFF"), 0.76),
                        new(Colors.White, 1)
                    }
                }
            });

            return new Border
            {
                Margin = new Thickness(-18, -18, -18, 0),
                CornerRadius = new CornerRadius(13, 13, 0, 0),
                ClipToBounds = true, Child = art, IsHitTestVisible = false
            };
        }

        private static LinearGradientBrush Fade(double start, double end)
            => new()
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops = new GradientStops
                {
                    new(Color.FromArgb((byte)(255 * start), 255, 255, 255), 0),
                    new(Color.FromArgb((byte)(255 * end), 255, 255, 255), 1)
                }
            };
    }
}