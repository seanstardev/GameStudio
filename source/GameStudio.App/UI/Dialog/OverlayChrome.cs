using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;

namespace GameStudio.App
{
    internal static class OverlayChrome
    {
        public static Border Surface(Control content, double width = DialogLayout.DecisionWidth)
        {
            ArgumentNullException.ThrowIfNull(content);

            return new Border
            {
                Child = content, Padding = new Thickness(26), Margin = new Thickness(24),
                CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1),
                BorderBrush = StudioTheme.Brush("#45627F"),
                Background = StudioTheme.Brush("#112034"), Width = width, MaxWidth = width,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                BoxShadow = BoxShadows.Parse("0 12 40 0 #80000000")
            };
        }

        public static Grid Backdrop(Control content)
        {
            ArgumentNullException.ThrowIfNull(content);
            var backdrop = new Grid { Background = StudioTheme.Brush("#A6000000") };
            backdrop.Children.Add(content);

            return backdrop;
        }

        public static async Task FlushAsync(Window window)
        {
            ArgumentNullException.ThrowIfNull(window);
            await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Loaded);

            var visual = ElementComposition.GetElementVisual(window);
            if (visual != null)
                await visual.Compositor.RequestCommitAsync();
        }
    }
}
