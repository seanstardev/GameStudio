using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace GameStudio.App
{
    // The mandatory root is an ordinary main-window view; nested journeys may own dialogs.
    /// <summary>Offers starting points when the workspace has no open game tabs.</summary>
    internal sealed class LandingPageView : Border
    {
        private readonly Grid _layout = new() { RowDefinitions = new RowDefinitions("Auto,Auto,*"), RowSpacing = 20 };
        private readonly ContentControl _body = new();
        public bool IsNamingGame
            => _body.Content is NewGameCreationView { IsNaming: true };

        public event Action? RetryRequestedEvt;

        public LandingPageView()
        {
            base.CornerRadius = new CornerRadius(18);
            base.BorderThickness = new Thickness(1);
            base.BorderBrush = StudioTheme.Brush("#334C65");
            base.Background = StudioTheme.Brush("#112034");
            base.Padding = new Thickness(26);
            base.Margin = new Thickness(24);
            base.MaxWidth = 1520;
            base.HorizontalAlignment = HorizontalAlignment.Stretch;
            base.VerticalAlignment = VerticalAlignment.Stretch;
            AutomationProperties.SetAutomationId(this, "LandingPage");
            var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            heading.Children.Add(StudioBranding.CreateLogo(30));
            heading.Children.Add(new StudioCaptionView { Text = "Game Studio", FontSize = 24, FontWeight = FontWeight.SemiBold, IsHeading = true, VerticalAlignment = VerticalAlignment.Center });
            _layout.Children.Add(heading);
            var line = new Border { Height = 1, Background = StudioTheme.Brush("#334C65") };
            Grid.SetRow(line, 1);
            _layout.Children.Add(line);
            Grid.SetRow(_body, 2);
            _layout.Children.Add(_body);
            base.Child = _layout;
        }

        public void Present(Control content)
        {
            ArgumentNullException.ThrowIfNull(content);
            _body.Content = content;
        }

        public void Loading()
        {
            var body = new StackPanel { Spacing = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            body.Children.Add(new OverlaySpinnerView { Width = 28, Height = 28 });
            body.Children.Add(new TextBlock { Text = "Preparing your games…", Foreground = StudioTheme.Brush("#9AB1CC") });
            Present(body);
        }

        public void Failed(string message)
        {
            var body = new StackPanel { Spacing = 16, MaxWidth = 600, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            body.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSalmon });
            var retry = new Button { Content = StudioIcons.Label("Try again", StudioIcons.Refresh), HorizontalAlignment = HorizontalAlignment.Center };
            ActionButtonStyle.Regular(retry);
            retry.Click += (_, _) => RetryRequestedEvt?.Invoke();
            body.Children.Add(retry);
            Present(body);
        }

        public void Clear()
            => _body.Content = null;
    }
}
