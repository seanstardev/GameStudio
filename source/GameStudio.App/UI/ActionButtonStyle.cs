using System;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace GameStudio.App
{
    internal static class ActionButtonStyle
    {
        public const double RegularHeight = 32;
        public const double CompactHeight = 26;

        public static Button Preview(string name, double size = RegularHeight)
        {
            var button = new Button
            {
                Content = StudioIcons.Create(StudioIcons.Eye, StudioTheme.Brush("#B6CCE2"), 16),
                Width = size, Height = size, MinWidth = size, MinHeight = size, Padding = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
            };

            AutomationProperties.SetName(button, name);
            ToolTip.SetTip(button, name);

            return button;
        }

        public static void Compact(Button button)
        {
            ArgumentNullException.ThrowIfNull(button);
            button.Height = CompactHeight;
            button.MinHeight = CompactHeight;
            button.MaxHeight = CompactHeight;
            button.FontSize = 11;
            button.Padding = new Thickness(7, 4);
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.VerticalContentAlignment = VerticalAlignment.Center;
        }

        public static void Regular(Button button)
        {
            ArgumentNullException.ThrowIfNull(button);
            button.Height = RegularHeight;
            button.MinHeight = RegularHeight;
            button.MaxHeight = RegularHeight;
            button.UseLayoutRounding = true;
            button.VerticalAlignment = VerticalAlignment.Center;
            button.Padding = new Thickness(12, 5);
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.VerticalContentAlignment = VerticalAlignment.Center;
            if (button.Content is Control content)
            {
                content.HorizontalAlignment = HorizontalAlignment.Center;
                content.VerticalAlignment = VerticalAlignment.Center;
            }
        }

        public static void Amber(Button button)
            => Apply(button, StudioColours.Attention, "#AD7D3F", "#805925", "#503619");

        public static void Danger(Button button)
            => Apply(button, StudioColours.Destructive, "#E96068", "#C0363F", "#842129", "#F5F5F5");

        public static void DestructiveEntry(Button button)
            => Apply(button, StudioColours.Neutral, "#33465F", StudioColours.Destructive, "#842129", "#F5F5F5");

        public static void DangerIcon(Button button, double size = RegularHeight)
        {
            DestructiveEntry(button);
            Compact(button);
            button.Height = size;
            button.MinHeight = size;
            button.MaxHeight = size;
            button.Width = size;
            button.MinWidth = size;
            button.Padding = new Thickness(0);
        }

        public static void Green(Button button)
            => Apply(button, StudioColours.Constructive, "#479D6B", "#2E714D", "#1B452F");

        public static void Blue(Button button)
            => Apply(button, StudioColours.Communication, "#448EB5", "#1C6387", "#103D54");

        public static void Neutral(Button button)
            => Apply(button, StudioColours.Neutral, "#33465F", "#24364A", "#101E30", "#DCE7F7");

        public static Button CreateBack(string identity)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(identity);

            var button = new Button
            {
                Content = StudioIcons.Label("Back", StudioIcons.LeftArrow), MinWidth = 92,
                HorizontalAlignment = HorizontalAlignment.Left
            };

            Avalonia.Automation.AutomationProperties.SetAutomationId(button, identity);
            Neutral(button);

            return button;
        }

        private static void Apply(Button button, string fill, string border, string hover, string pressed, string? foreground = null)
        {
            ArgumentNullException.ThrowIfNull(button);
            button.Background = StudioTheme.Brush(fill);
            button.BorderBrush = StudioTheme.Brush(border);

            IBrush ink = foreground == null
                ? Brushes.WhiteSmoke
                : StudioTheme.Brush(foreground);

            button.Foreground = ink;
            button.BorderThickness = new Thickness(1);
            button.CornerRadius = new CornerRadius(8);
            Regular(button);
            if (foreground != null && button.Content is Control artwork)
                foreach (var path in artwork.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>())
                    path.Stroke = ink;
            button.Resources["ButtonBackgroundPointerOver"] = StudioTheme.Brush(hover);
            button.Resources["ButtonBackgroundPressed"] = StudioTheme.Brush(pressed);
            foreach (var state in new[] { "PointerOver", "Pressed" })
            {
                button.Resources["ButtonBorderBrush" + state] = button.BorderBrush;
                button.Resources["ButtonForeground" + state] = ink;
            }
        }
    }
}
