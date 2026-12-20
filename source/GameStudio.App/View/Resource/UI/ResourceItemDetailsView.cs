using System.Linq;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using GameStudio.Engine;

namespace GameStudio.App
{
    internal sealed class ResourceItemDetailsView : StackPanel
    {
        public ResourceItemDetailsView(ResourceBundleDto bundle)
        {
            Spacing = 4;
            VerticalAlignment = VerticalAlignment.Center;
            var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };

            var name = new StudioCaptionView
            {
                Text = bundle.Name, FontSize = 13, FontWeight = FontWeight.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
            };

            if (!string.IsNullOrWhiteSpace(bundle.Name))
                ToolTip.SetTip(name, bundle.Name);
            heading.Children.Add(name);
            if (bundle.IsStartingPoint)
            {
                var badge = new StartingPointBadgeView();
                Grid.SetColumn(badge, 1);
                heading.Children.Add(badge);
            }
            Children.Add(heading);

            var bytes = bundle.Files.Sum(file => file.Bytes);

            var details = new TextBlock
            {
                Text = Created(bundle) + "  ·  " + CountText.Size(bytes),
                FontSize = 11, Foreground = StudioTheme.Brush("#9EB5CF"), TextWrapping = TextWrapping.Wrap
            };

            ToolTip.SetTip(details, "Created " + Created(bundle) + " · " + bytes.ToString("N0") + " bytes in resource files");
            Children.Add(details);
        }

        internal static string Created(ResourceBundleDto bundle)
            => bundle.CreatedAt.ToLocalTime().ToString("g");
    }
}
