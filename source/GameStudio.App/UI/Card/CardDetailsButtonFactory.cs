using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

namespace GameStudio.App
{
    /// <summary>Builds the button that opens details for a particular card.</summary>
    internal static class CardDetailsButtonFactory
    {
        public static Button Create(Control content, string identity, string caption)
        {
            ArgumentNullException.ThrowIfNull(content);
            ArgumentException.ThrowIfNullOrWhiteSpace(identity);
            ArgumentException.ThrowIfNullOrWhiteSpace(caption);
            var button = StudioTabHeaderView.SelectButton(content);
            button.Padding = new Thickness(0);
            button.CornerRadius = new CornerRadius(5);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.VerticalAlignment = VerticalAlignment.Stretch;
            button.VerticalContentAlignment = VerticalAlignment.Stretch;
            button.Cursor = new Cursor(StandardCursorType.Hand);
            button.Resources["ButtonBackgroundPointerOver"] = StudioTheme.Brush("#1426B7DB");
            button.Resources["ButtonBackgroundPressed"] = StudioTheme.Brush("#244B9FB8");
            AutomationProperties.SetAutomationId(button, identity);
            AutomationProperties.SetName(button, caption);
            ToolTip.SetTip(button, caption);

            return button;
        }
    }
}
