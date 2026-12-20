using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace GameStudio.App
{
    internal static class SegmentedChoiceStyle
    {
        public static Button Create(string title)
        {
            ArgumentNullException.ThrowIfNull(title);

            return new Button
            {
                Content = title, Height = 34, MinHeight = 34, Padding = new Thickness(10, 4), CornerRadius = new CornerRadius(6),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                FontSize = 12, FontWeight = FontWeight.SemiBold, BorderThickness = new Thickness(1)
            };
        }

        public static void Select(Button button, bool selected)
        {
            ArgumentNullException.ThrowIfNull(button);

            button.Background = selected
                ? StudioTheme.Brush("#163B50")
                : Brushes.Transparent;

            button.BorderBrush = selected
                ? StudioTheme.Brush("#28718B")
                : Brushes.Transparent;

            button.Foreground = selected
                ? StudioTheme.Brush("#B8F4FF")
                : Brushes.LightSteelBlue;

            AutomationProperties.SetName(button, button.Content + (selected
                ? ", selected"
                : ", not selected"));
        }
    }
}
