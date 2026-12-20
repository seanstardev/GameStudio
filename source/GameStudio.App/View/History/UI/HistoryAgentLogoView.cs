using System;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GameStudio.Engine;

namespace GameStudio.App
{
    internal sealed class HistoryAgentLogoView : Grid
    {
        private readonly HistoryAgentDto _agent;
        private readonly Control _fallback;
        private readonly Image _image = new() { Width = 16, Height = 16, Stretch = Stretch.Uniform, IsVisible = false };
        private Bitmap? _bitmap;

        public HistoryAgentLogoView(HistoryAgentDto agent, Control fallback)
        {
            _agent = agent
                ?? throw new ArgumentNullException(nameof(agent));

            _fallback = fallback
                ?? throw new ArgumentNullException(nameof(fallback));

            base.Width = base.Height = 16;
            base.VerticalAlignment = VerticalAlignment.Center;
            base.Children.Add(fallback);
            base.Children.Add(_image);
            AutomationProperties.SetAutomationId(this, "HistoryAgentLogo");
            AutomationProperties.SetName(this, agent.Name + " logo");
            ToolTip.SetTip(this, agent.Name);
            base.AttachedToVisualTree += (_, _) => Load();
            base.DetachedFromVisualTree += (_, _) => Release();
        }

        public static Border Pill(HistoryAgentDto agent)
        {
            ArgumentNullException.ThrowIfNull(agent);
            var identity = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            identity.Children.Add(new HistoryAgentLogoView(agent, StudioIcons.Create("M21 12 A9 9 0 1 1 3 12 A9 9 0 1 1 21 12 M3 12 L21 12 M12 3 L12 21", Brushes.LightSlateGray, 16)));
            identity.Children.Add(new StudioCaptionView
            {
                Text = agent.Name, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = 320, TextTrimming = TextTrimming.CharacterEllipsis
            });

            var pill = StudioIcons.Pill(identity);

            AutomationProperties.SetAutomationId(pill, "HistoryAgentIdentity");
            AutomationProperties.SetName(pill, agent.Name);
            ToolTip.SetTip(pill, agent.Name);

            return pill;
        }

        private void Load()
        {
            Release();
            if (Uri.TryCreate(_agent.Url, UriKind.Absolute, out var provider) == false || provider.Scheme != "https")
                return;

            Uri? custom = null;
            if (_agent.IconSource is not (null or "favicon")
                && (Uri.TryCreate(_agent.IconSource, UriKind.Absolute, out custom) == false || custom.Scheme != "https"))
                return;

            _bitmap = ProviderFaviconCache.Create(provider, custom);
            _image.Source = _bitmap;
            _image.IsVisible = _bitmap != null;
            _fallback.IsVisible = _bitmap == null;
        }

        private void Release()
        {
            _image.Source = null;
            _image.IsVisible = false;
            _fallback.IsVisible = true;
            _bitmap?.Dispose();
            _bitmap = null;
        }
    }
}
