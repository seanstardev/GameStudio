using System;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using GameStudio.Engine;

namespace GameStudio.App
{
    internal sealed class ResourceCardView : Border, IDisposable
    {
        private readonly CardArrivalAnimation _arrival;
        private readonly Grid _body;
        private bool _vertical;
        public ResourceBundleDto Bundle { get; }
        public event Action<ResourceBundleDto>? OpenRequestedEvt;

        public ResourceCardView(ResourceBundleDto bundle, bool loadPreview, HistoryAgentDto? agent)
        {
            Bundle = bundle
                ?? throw new ArgumentNullException(nameof(bundle));

            base.Tag = bundle.Directory;
            base.CornerRadius = new CornerRadius(7);
            base.BorderThickness = new Thickness(1);
            base.Background = StudioTheme.Brush("#192B40");
            base.BorderBrush = StudioTheme.Brush("#36526A");
            AutomationProperties.SetAutomationId(this, "ResourceCard-" + bundle.Id);
            _body = new Grid { RowDefinitions = new RowDefinitions("Auto,1,*,1,16"), RowSpacing = 5, Margin = new Thickness(9) };
            var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("24,Auto"), ColumnSpacing = 6, RowSpacing = 3 };
            var fallback = StudioIcons.Create(StudioIcons.ResourceTiles, Brushes.LightSteelBlue, 16);

            var logo = agent == null
                ? fallback
                : new HistoryAgentLogoView(agent, fallback);

            AutomationProperties.SetAutomationId(logo, "ResourceAgentLogo");
            AutomationProperties.SetName(logo, bundle.Agent + " logo");
            heading.Children.Add(logo);
            var title = new StudioCaptionView { Text = bundle.Name, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(title, 1);
            heading.Children.Add(title);
            var date = new TextBlock { Text = ResourceItemDetailsView.Created(bundle), FontSize = 11, Foreground = Brushes.LightSteelBlue };
            AutomationProperties.SetAutomationId(date, "ResourceDateTime");
            Grid.SetRow(date, 1);
            Grid.SetColumnSpan(date, 2);
            heading.Children.Add(date);
            _body.Children.Add(heading);
            var headerDivider = new Border { Height = 1, Background = StudioTheme.Brush("#365069") };
            Grid.SetRow(headerDivider, 1);
            _body.Children.Add(headerDivider);
            var footerDivider = new Border { Height = 1, Background = StudioTheme.Brush("#365069") };
            Grid.SetRow(footerDivider, 3);
            _body.Children.Add(footerDivider);

            var artwork = new ResourceThumbnailView(bundle, loadPreview);
            var preview = new Panel { ClipToBounds = true };
            preview.Children.Add(artwork);
            if (bundle.IsStartingPoint)
                preview.Children.Add(new StartingPointBadgeView { HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false });
            Grid.SetRow(preview, 2);
            _body.Children.Add(preview);

            var bytes = bundle.Files.Sum(file => file.Bytes);

            var metadata = new TextBlock
            {
                Text = CountText.Files(bundle.Files.Count, bytes),
                FontSize = 11, Foreground = Brushes.LightSlateGray, TextTrimming = TextTrimming.CharacterEllipsis
            };

            AutomationProperties.SetAutomationId(metadata, "ResourceFooter");
            ToolTip.SetTip(metadata, bytes.ToString("N0") + " bytes in resource files");
            Grid.SetRow(metadata, 4);
            _body.Children.Add(metadata);
            var open = CardDetailsButtonFactory.Create(new Border(), "ResourceOpen-" + bundle.Id, "Preview " + bundle.Name);
            ToolTip.SetTip(title, bundle.Name);
            ToolTip.SetTip(open, bundle.Name + (bundle.Description.Length > 0
                ? "\n" + bundle.Description
                : ""));

            open.Click += (_, _) => OpenRequestedEvt?.Invoke(Bundle);
            // Paint shared hover and press feedback above opaque thumbnails.
            Grid.SetRow(open, 2);
            _body.Children.Add(open);
            base.Child = _body;
            _arrival = new CardArrivalAnimation(this);
            SetVertical(false);
        }

        public void SetVertical(bool vertical)
        {
            _vertical = vertical;

            base.Width = vertical
                ? double.NaN
                : ActivityCardView.BoardWidth;
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            // The side dock supplies the width. Reserve the same frame before and after a photo loads.
            var width = availableSize.Deflate(base.BorderThickness).Deflate(_body.Margin).Width;

            _body.RowDefinitions[2].Height = _vertical && double.IsFinite(width)
                ? new GridLength(width * 9 / 16)
                : new GridLength(1, GridUnitType.Star);

            return base.MeasureOverride(availableSize);
        }

        public void SetActive(bool active)
            => _arrival.SetActive(active);

        public void PlayArrival()
            => _arrival.Play();

        public void Dispose()
            => _arrival.Dispose();
    }
}
