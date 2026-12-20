using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Rendering.Composition;
using Avalonia.Styling;
using Avalonia.Threading;

namespace GameStudio.App
{
    // The captured frame lives in the existing overlay. No popup or additional window is created.
    internal sealed class CheckpointTransitionView : Border, IDisposable
    {
        private readonly ScaleTransform _scale = new(1, 1);

        internal CheckpointTransitionView(Bitmap image)
        {
            ArgumentNullException.ThrowIfNull(image);
            base.Child = new Image { Source = image, Stretch = Stretch.Fill };
            base.Background = StudioTheme.Brush("#07111E");
            base.RenderTransform = _scale;
            base.RenderTransformOrigin = RelativePoint.Center;
            base.ClipToBounds = true;
            base.IsHitTestVisible = false;
            AutomationProperties.SetAutomationId(this, "CheckpointTransitionFrame");
        }

        internal static Border Screen(Bitmap image)
        {
            ArgumentNullException.ThrowIfNull(image);

            return new Border
            {
                Child = new Image { Source = image, Stretch = Stretch.Uniform },
                Background = StudioTheme.Brush("#07111E"), CornerRadius = new CornerRadius(30), ClipToBounds = true,
                BorderThickness = new Thickness(1), BorderBrush = StudioTheme.Brush("#334C65")
            };
        }

        internal async Task PrepareAsync(bool opaque, CancellationToken cancellation)
        {
            base.Opacity = opaque
                ? 1
                : 0;

            _scale.ScaleX = _scale.ScaleY = opaque
                ? 1
                : 1.015;

            await Dispatcher.UIThread.InvokeAsync(base.UpdateLayout, DispatcherPriority.Loaded);
            cancellation.ThrowIfCancellationRequested();
            var visual = ElementComposition.GetElementVisual(this);
            if (visual != null)
                await visual.Compositor.RequestCommitAsync();
        }

        internal async Task FadeAsync(bool show, CancellationToken cancellation)
        {
            var animation = new Animation { Duration = TimeSpan.FromMilliseconds(280), FillMode = FillMode.Forward };
            animation.Children.Add(new KeyFrame
            {
                Cue = new Cue(0), Setters =
                {
                    new Setter(OpacityProperty, show
                        ? 0.0
                        : 1.0),
                    new Setter(ScaleTransform.ScaleXProperty, show
                        ? 1.015
                        : 1.0),
                    new Setter(ScaleTransform.ScaleYProperty, show
                        ? 1.015
                        : 1.0)
                }
            });
            animation.Children.Add(new KeyFrame
            {
                Cue = new Cue(1), Setters =
                {
                    new Setter(OpacityProperty, show
                        ? 1.0
                        : 0.0),
                    new Setter(ScaleTransform.ScaleXProperty, show
                        ? 1.0
                        : 1.015),
                    new Setter(ScaleTransform.ScaleYProperty, show
                        ? 1.0
                        : 1.015)
                }
            });

            await animation.RunAsync(this, cancellation);
        }

        public void Dispose()
        {
            base.Child = null;
        }
    }
}
