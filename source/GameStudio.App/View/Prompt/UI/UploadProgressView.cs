using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;

namespace GameStudio.App
{
    // Receipt means Chromium acknowledged native drop/input delivery. Neither means Send.
    internal sealed class UploadProgressView : ProgressPopupBase
    {
        private readonly StudioCaptionView _status = new()
        {
            Text = "Passing content to chat…", FontSize = 12, Foreground = Brushes.WhiteSmoke,
            VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap
        };

        public UploadProgressView()
        {
            base.Placement = PlacementMode.Bottom;
            base.VerticalOffset = -54;

            var content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 9 };
            content.Children.Add(new OverlaySpinnerView { Width = 24, Height = 24, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(_status, 1);
            content.Children.Add(_status);

            base.Child = new Border
            {
                Width = 250, MinHeight = 42, MaxWidth = 280, CornerRadius = new CornerRadius(14),
                Padding = new Thickness(10, 7), IsHitTestVisible = false,
                Background = StudioTheme.Brush("#15283E"),
                BorderBrush = StudioTheme.Brush("#67DBF2"), BorderThickness = new Thickness(1),
                Child = content
            };

            AutomationProperties.SetName(this, "Passing content to chat");
        }

        public void SetStatus(string status)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(status);
            _status.Text = status;
            AutomationProperties.SetName(this, status);
        }

        public async Task ShowAsync(Control browser)
        {
            Show(browser);
            if (base.IsOpen == false)
                return;

            var content = base.Child;
            if (content == null)
                return;

            await Dispatcher.UIThread.InvokeAsync(content.UpdateLayout, DispatcherPriority.Loaded);
            var visual = ElementComposition.GetElementVisual(content);
            if (visual != null && base.IsOpen)
            {
                var batch = visual.Compositor.RequestCompositionBatchCommitAsync();

                await Dispatcher.UIThread.AwaitWithPriority(batch.Rendered, DispatcherPriority.Background);
            }
        }
    }
}
