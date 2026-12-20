using System;
using System.Linq;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;

namespace GameStudio.App
{
    // Application resources keep open and future windows in sync without retaining individual views.
    internal static class StudioBranding
    {
        internal const string LogoKey = "StudioLogo";
        internal const string ExplorerLogoKey = "StudioExplorerLogo";

        static StudioBranding()
        {
            Update();
            StudioTheme.ChangedEvt += Update;
        }

        public static void AddWindowStyle(Styles styles)
        {
            styles.Add(new Style(selector => selector.Is<Window>())
            {
                Setters = { new Setter(StudioWindowIcons.EnabledProperty, true) }
            });
        }

        public static Image CreateLogo(double size)
        {
            var image = new Image
            {
                Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false, Focusable = false
            };

            image.Bind(Image.SourceProperty, image.GetResourceObservable(LogoKey));
            RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);

            return image;
        }

        private static void Update()
        {
            Application.Current!.Resources[LogoKey] = CreateArtwork("game-studio.svg");
            Application.Current.Resources[ExplorerLogoKey] = CreateArtwork("studio-explorer.svg");
        }

        // Default uses the SVG fills directly. Other palettes tint the same geometry.
        private static IBrush Fill(XElement element, bool neutral)
        {
            var attribute = neutral || StudioTheme.UsesDefaultPalette
                ? "fill"
                : "data-theme-fill";

            var colour = element.Attribute(attribute)!.Value;

            return neutral
                ? Brush.Parse(colour)
                : StudioTheme.Brush(colour);
        }

        public static Image ExplorerMenuLogo()
            => new() { Width = 18, Height = 18, Source = CreateArtwork("studio-explorer.svg", true) };

        private static DrawingImage CreateArtwork(string asset, bool neutral = false)
        {
            using var stream = AssetLoader.Open(new Uri("avares://GameStudio.App/Assets/" + asset));
            var svg = XElement.Load(stream);

            var parts = svg.Descendants().Where(element => element.Attribute("id") != null)
                .ToDictionary(element => (string)element.Attribute("id")!);

            var disc = parts["disc"];
            var letters = parts["monogram"];
            var lettering = Fill(letters, neutral);
            var group = new DrawingGroup();

            using (var context = group.Open())
            {
                context.DrawRectangle(Brushes.Transparent, null, Rect.Parse(svg.Attribute("viewBox")!.Value));
                context.DrawGeometry(Fill(disc, neutral), null, Circle(disc));

                foreach (var path in letters.Elements())
                {
                    var transform = Matrix.Parse(path.Attribute("transform")!.Value[7..^1]);

                    using (context.PushTransform(transform))
                        context.DrawGeometry(lettering, null, StreamGeometry.Parse(path.Attribute("d")!.Value));
                }
            }

            return new DrawingImage(group);
        }

        private static EllipseGeometry Circle(XElement circle)
        {
            var centre = new Point((double)circle.Attribute("cx")!, (double)circle.Attribute("cy")!);
            var radius = (double)circle.Attribute("r")!;

            return new EllipseGeometry(new Rect(centre.X - radius, centre.Y - radius, radius * 2, radius * 2));
        }
    }
}
