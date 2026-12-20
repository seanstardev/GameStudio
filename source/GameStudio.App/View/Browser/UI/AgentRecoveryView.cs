using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace GameStudio.App
{
    internal sealed class AgentRecoveryView : StackPanel
    {
        private readonly TextBlock _heading = StudioLayout.Heading("");
        private readonly Button _reload = new() { Content = StudioIcons.Label("Reload page", StudioIcons.Refresh) };
        private string _diagnostic = "";

        public AgentRecoveryView(Action reload)
        {
            ArgumentNullException.ThrowIfNull(reload);
            base.IsVisible = false;
            base.Spacing = 10;
            base.Margin = new Thickness(20);
            base.MaxWidth = 420;
            base.HorizontalAlignment = HorizontalAlignment.Center;
            base.VerticalAlignment = VerticalAlignment.Center;
            base.ZIndex = 1;
            base.Children.Add(_heading);
            base.Children.Add(new TextBlock
            {
                Text = "Studio couldn't connect to this agent page. Reloading the page won't resend your request or change the game.",
                TextWrapping = TextWrapping.Wrap
            });

            var details = new Button { Content = "Details" };
            ActionButtonStyle.Neutral(details);
            ActionButtonStyle.Blue(_reload);
            AutomationProperties.SetAutomationId(_reload, "AgentRecoveryReload");
            _reload.Click += (_, _) => reload();

            details.Click += async (_, _) => await ReadOnlyDetailsView.ShowAsync(this, "Agent connection",
                "Technical details", new SelectableTextBlock { Text = _diagnostic, TextWrapping = TextWrapping.Wrap }, "AgentConnection");

            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(_reload);
            row.Children.Add(details);
            base.Children.Add(row);
        }

        public void Present(string agent, string? diagnostic, bool enabled)
        {
            _diagnostic = diagnostic
                ?? "";

            _heading.Text = agent + " disconnected";
            _reload.IsEnabled = enabled;
            base.IsVisible = diagnostic != null;
        }
    }
}
