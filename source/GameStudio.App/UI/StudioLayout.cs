using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace GameStudio.App
{
    /// <summary>Centralises layout measurements shared across Studio controls.</summary>
    internal static class StudioLayout
    {
        public static Grid ApplicationToolbar()
            => new()
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"),
                Margin = new Thickness(12, 9),
                ColumnSpacing = 10
            };

        public static TextBlock Heading(string title)
            => new() { Text = title, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };

        public static TextBlock EmptyState(string message)
            => new()
            {
                Text = message, Foreground = Brushes.LightSlateGray, Margin = new Thickness(4, 10),
                TextWrapping = TextWrapping.Wrap, MaxWidth = 300, HorizontalAlignment = HorizontalAlignment.Left
            };

        public static Grid ManagementRow(Button primary, Button action)
        {
            ArgumentNullException.ThrowIfNull(primary);
            ArgumentNullException.ThrowIfNull(action);

            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
            AutomationProperties.SetAutomationId(row, "StudioManagementRow");
            row.Children.Add(primary);
            Grid.SetColumn(action, 1);
            row.Children.Add(action);

            return row;
        }
    }
}
