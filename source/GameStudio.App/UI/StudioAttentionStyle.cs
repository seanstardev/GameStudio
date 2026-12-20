using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace GameStudio.App
{
    internal static class StudioAttentionStyle
    {
        public const string BrightBackground = "#286A46";
        public const string DimBackground = "#163D2B";
        public const string Outline = "#70E59A";
        public const string FaultBrightBackground = StudioColours.Attention;
        public const string FaultDimBackground = "#3D2B18";
        public const string FaultOutline = "#F2C66D";

        public static DispatcherTimer CreateTimer()
            => new() { Interval = System.TimeSpan.FromMilliseconds(900) };

        public static Border NewBadge(double fontSize = 9)
            => Badge("NEW", Outline, fontSize);

        public static Border FaultBadge()
            => Badge("Fault", FaultOutline, 9);

        private static Border Badge(string title, string colour, double fontSize)
        {
            return new Border
            {
                Child = new TextBlock { Text = title, FontSize = fontSize, FontWeight = FontWeight.Bold, Foreground = Brushes.Black },
                Background = StudioTheme.Brush(colour), CornerRadius = new CornerRadius(3),
                Padding = new Thickness(3, 1), VerticalAlignment = VerticalAlignment.Center
            };
        }
    }
}
