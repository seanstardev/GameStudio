using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;

namespace GameStudio.App
{
    internal sealed class SendReminderView : Popup
    {
        private readonly Canvas _visual = new() { Width = 252, Height = 220, IsHitTestVisible = false };
        private readonly ScaleTransform _scale = new(1, 1);
        private readonly TranslateTransform _jump = new();
        private CancellationTokenSource? _lifetime;
        public Task Completion { get; private set; } = Task.CompletedTask;
        public event Action<string>? FailedEvt;
        public event Action? FullyVisibleEvt;

        public SendReminderView()
        {
            base.Placement = PlacementMode.RightEdgeAlignedBottom;
            base.HorizontalOffset = -28;
            base.VerticalOffset = 76;
            base.IsLightDismissEnabled = false;
            base.IsHitTestVisible = false;
            var transforms = new TransformGroup();
            transforms.Children.Add(_scale);
            transforms.Children.Add(_jump);
            _visual.RenderTransform = transforms;
            _visual.RenderTransformOrigin = RelativePoint.Center;
            var words = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Spacing = 5 };
            words.Children.Add(new TextBlock { Text = "R E A D Y", FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.Brush("#77DAED"), HorizontalAlignment = HorizontalAlignment.Center });
            words.Children.Add(new TextBlock { Text = "Click Send", FontSize = 26, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center });
            words.Children.Add(new TextBlock { Text = "in your AI chat", FontSize = 14, Foreground = StudioTheme.Brush("#B7D1DF"), HorizontalAlignment = HorizontalAlignment.Center });

            var circle = new Border
            {
                Width = 176, Height = 176, CornerRadius = new CornerRadius(88),
                Background = StudioTheme.Brush("#113449"),
                BorderBrush = StudioTheme.Brush("#67DBF2"), BorderThickness = new Thickness(2),
                Child = words
            };

            Canvas.SetLeft(circle, 60);
            Canvas.SetTop(circle, 22);
            _visual.Children.Add(circle);

            // Filled vector silhouette: a clean arrowhead, short shaft and rounded corners.
            var arrow = new Viewbox
            {
                Width = 64, Height = 48,
                Child = new Path
                {
                    Width = 64, Height = 48,
                    Fill = StudioTheme.Brush("#85EDFF"),
                    Stroke = StudioTheme.Brush("#0B2238"),
                    StrokeThickness = 2.5,
                    StrokeJoin = PenLineJoin.Round,
                    Data = StreamGeometry.Parse("M2 22 L24 2 Q27 0 27 4 L27 14 L60 14 Q64 14 64 18 L64 30 Q64 34 60 34 L27 34 L27 44 Q27 48 24 46 L2 26 Q0 24 2 22 Z")
                }
            };

            Canvas.SetLeft(arrow, 16);
            Canvas.SetTop(arrow, 86);
            _visual.Children.Add(arrow);
            base.Child = _visual;
            Avalonia.Automation.AutomationProperties.SetName(_visual, "Click Send in the AI chat");
        }

        public void Show(Control browser)
        {
            ArgumentNullException.ThrowIfNull(browser);
            Hide();
            if (browser.IsVisible == false || TopLevel.GetTopLevel(browser) == null)
                return;
            base.PlacementTarget = browser;
            _scale.ScaleX = _scale.ScaleY = 0.18;
            _jump.Y = 18;
            var lifetime = new CancellationTokenSource();
            _lifetime = lifetime;
            base.IsOpen = true;
            Completion = AnimateAsync(lifetime);
        }

        public void Hide()
        {
            var lifetime = _lifetime;
            _lifetime = null;
            lifetime?.Cancel();
            lifetime?.Dispose();
            base.IsOpen = false;
            base.PlacementTarget = null;
        }

        private async Task AnimateAsync(CancellationTokenSource lifetime)
        {
            var token = lifetime.Token;

            try
            {
                // Initialize the popup's own surface before starting its animation clock.
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Loaded);
                token.ThrowIfCancellationRequested();
                await MotionAsync(320, new[] { 0.0, 0.58, 0.8, 1.0 }, new[] { 0.18, 1.12, 0.97, 1.0 }, new[] { 18.0, -5.0, 2.0, 0.0 }, token);
                FullyVisibleEvt?.Invoke();

                // This entire hold is additional to the entrance and exit durations.
                await Task.WhenAll(Task.Delay(2500, token), AttentionJumpAsync(token));

                await MotionAsync(220, new[] { 0.0, 0.3, 1.0 }, new[] { 1.0, 1.07, 0.12 }, new[] { 0.0, -4.0, 14.0 }, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            catch (Exception error)
            {
                FailedEvt?.Invoke("Click Send animation failed: " + error.Message);
            }
            finally
            {
                if (ReferenceEquals(_lifetime, lifetime))
                    Hide();
            }
        }

        private async Task AttentionJumpAsync(CancellationToken token)
        {
            await Task.Delay(900, token);

            await MotionAsync(280, new[] { 0.0, 0.45, 1.0 }, new[] { 1.0, 1.045, 1.0 }, new[] { 0.0, -7.0, 0.0 }, token);
        }

        private async Task MotionAsync(int duration, double[] cues, double[] scales, double[] jumps, CancellationToken token)
        {
            var animation = new Animation { Duration = TimeSpan.FromMilliseconds(duration), FillMode = FillMode.Forward };
            for (var index = 0; index < cues.Length; index++)
                animation.Children.Add(new KeyFrame { Cue = new Cue(cues[index]), Setters = { new Setter(ScaleTransform.ScaleXProperty, scales[index]), new Setter(ScaleTransform.ScaleYProperty, scales[index]), new Setter(TranslateTransform.YProperty, jumps[index]) } });
            await animation.RunAsync(_visual, token);
            _scale.ScaleX = _scale.ScaleY = scales[^1];
            _jump.Y = jumps[^1];
        }
    }
}
