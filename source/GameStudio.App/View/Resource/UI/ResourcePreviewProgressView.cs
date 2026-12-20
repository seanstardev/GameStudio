using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Diagnostics;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;

namespace GameStudio.App
{
    internal sealed class ResourcePreviewProgressView : ProgressPopupBase
    {
        private readonly StackPanel _content = new() { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center };

        public ResourcePreviewProgressView()
            : this("Loading preview\u2026", "ResourcePreviewLoading")
        {
        }

        public ResourcePreviewProgressView(string message, string identity)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(message);
            ArgumentException.ThrowIfNullOrWhiteSpace(identity);
            ((IPopupHostProvider)this).PopupHostChanged += ConfigureHost;
            base.Placement = PlacementMode.Center;
            _content.Children.Add(new OverlaySpinnerView { Width = 38, Height = 38, HorizontalAlignment = HorizontalAlignment.Center });
            _content.Children.Add(new TextBlock { Text = message, Foreground = Brushes.LightSteelBlue, HorizontalAlignment = HorizontalAlignment.Center });
            _content.Children.Add(new ProgressBar { IsIndeterminate = true, Width = 210, Height = 4 });

            base.Child = new Border
            {
                Child = _content, Padding = new Thickness(22), CornerRadius = new CornerRadius(12),
                Background = StudioTheme.Brush("#112034"),
                BorderBrush = StudioTheme.Brush("#45627F"), BorderThickness = new Thickness(1)
            };

            AutomationProperties.SetAutomationId(this, identity);
            AutomationProperties.SetName(this, message);
        }

        public async Task ShowAsync(Control target)
        {
            Show(target);
            if (base.IsOpen == false)
                return;

            await Dispatcher.UIThread.InvokeAsync(_content.UpdateLayout, DispatcherPriority.Loaded);
            var visual = ElementComposition.GetElementVisual(_content);
            if (visual != null && base.IsOpen)
                await visual.Compositor.RequestCommitAsync();
        }

        private static void ConfigureHost(IPopupHost? host)
        {
            if (host is TopLevel topLevel)
            {
                topLevel.Background = Brushes.Transparent;
                topLevel.TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
                topLevel.TransparencyBackgroundFallback = StudioTheme.Brush("#0B121D");
            }
        }
    }
}
