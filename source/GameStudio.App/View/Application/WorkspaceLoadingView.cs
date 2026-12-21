using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;

namespace GameStudio.App
{
    /// <summary>Shows completed startup milestones independently of the workspace being prepared.</summary>
    internal sealed class WorkspaceLoadingView : Border
    {
        private readonly BusyIndicatorView _activity = new();
        private readonly StudioCaptionView _percentage = new() { Foreground = StudioTheme.Brush(BusyIndicatorView.Accent), FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        private readonly StudioCaptionView _position = new() { Foreground = StudioTheme.Brush("#91A5BE"), VerticalAlignment = VerticalAlignment.Center };
        private readonly Border _blackout = new() { Background = Brushes.Black, Opacity = 0, IsHitTestVisible = false };
        private int _gameCount;
        private int _gameIndex;

        public StudioCaptionView Status { get; } = new()
        {
            Text = "Opening workspace…", TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, Foreground = StudioTheme.Brush("#DCE7F7")
        };

        public ProgressBar Progress { get; } = new()
        {
            Height = 8, Minimum = 0, Maximum = 100, CornerRadius = new CornerRadius(4),
            Background = StudioTheme.Brush("#25364D"),
            Foreground = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.Parse("#528DFF"), 0),
                    new GradientStop(Color.Parse(BusyIndicatorView.Accent), 1)
                }
            }
        };

        public WorkspaceLoadingView()
        {
            AutomationProperties.SetAutomationId(this, "WorkspaceLoading");
            AutomationProperties.SetAutomationId(Progress, "WorkspaceProgress");
            AutomationProperties.SetName(Progress, "Opening workspace");
            base.Background = StudioTheme.Brush("#0B121D");

            var brand = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 14,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 18)
            };

            brand.Children.Add(StudioBranding.CreateLogo(52));
            brand.Children.Add(new StudioCaptionView
            {
                Text = "Game Studio", IsHeading = true, FontSize = 30,
                FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center
            });

            var details = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = 10 };
            details.Children.Add(_activity);
            Grid.SetColumn(Status, 1);
            details.Children.Add(Status);
            Grid.SetColumn(_position, 2);
            details.Children.Add(_position);
            Grid.SetColumn(_percentage, 3);
            details.Children.Add(_percentage);

            var content = new StackPanel
            {
                Width = 440, Spacing = 14, VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 48),
                Children = { brand, Progress, details }
            };

            base.Child = new Grid { Children = { content, _blackout } };
            _percentage.Text = "0%";
        }

        public void Begin()
        {
            _blackout.Opacity = 0;
            _gameCount = 0;
            _gameIndex = 0;
            _position.Text = "";
            base.IsVisible = true;
            _activity.SetActive(true);
            Report(0, "Opening workspace…");
        }

        /// <summary>The bar tracks work stages. Only the activity indicator advances with time.</summary>
        public void Report(int percent, string status)
        {
            Status.Text = status;
            Progress.Value = percent;
            _percentage.Text = percent + "%";
            AutomationProperties.SetName(Progress, status);
        }

        public void BeginGame(int index, int count, string name, bool firstReady = false)
        {
            // The label counts all returning games. Only foreground work belongs on the full-window bar.
            _gameCount = firstReady
                ? 1
                : count;

            _gameIndex = firstReady
                ? 0
                : index;

            _position.Text = "Game " + (index + 1) + " of " + count;
            ReportGame(0, "Restoring " + name + "…");
        }

        // Reserve the middle 70% for the actual restore list. Empty workspaces skip this section.
        public void ReportGame(int completedSteps, string status)
        {
            if (_gameCount > 0)
                Report((int)Math.Max(Progress.Value, 25 + 70 * (_gameIndex * 4 + completedSteps) / (_gameCount * 4)), status);
        }

        public void Finish()
        {
            _position.Text = "";
            Report(95, "Preparing workspace views…");
        }

        /// <summary>Cover the last loader frame before native browser surfaces become visible.</summary>
        public async Task CompleteAsync(CancellationToken cancellation)
        {
            Report(100, "Workspace ready");
            if (IsEffectivelyVisible == false)
                return;

            // Keep the loader opaque beneath the fade. A transparent loader exposes intermediate layouts.
            var fade = new Animation
            {
                Duration = TimeSpan.FromMilliseconds(140),
                FillMode = FillMode.Forward,
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 0d) } },
                    new KeyFrame { Cue = new Cue(0.85), Setters = { new Setter(OpacityProperty, 1d) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 1d) } }
                }
            };

            // A minimised window can stop receiving frames. Never hold startup for the animation.
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromMilliseconds(350));

            try
            {
                await fade.RunAsync(_blackout, deadline.Token);
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested && cancellation.IsCancellationRequested == false)
            {
                // Finish immediately if the compositor has paused.
            }

            cancellation.ThrowIfCancellationRequested();
            _blackout.Opacity = 1;
        }

        /// <summary>Keep the final black frame over the first workspace layout, including native view placement.</summary>
        public async Task HideLoaderAsync()
        {
            if (IsVisible && _blackout.Opacity == 1 && IsEffectivelyVisible)
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Loaded);

            _activity.SetActive(false);
            base.IsVisible = false;
        }
    }
}
