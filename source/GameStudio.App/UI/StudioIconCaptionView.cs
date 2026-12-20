using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace GameStudio.App
{
    internal sealed class StudioIconCaptionView : StackPanel
    {
        protected override Type StyleKeyOverride
            => typeof(StackPanel);

        public StudioIconCaptionView()
        {
            base.Orientation = Orientation.Horizontal;
            base.UseLayoutRounding = false;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var result = base.ArrangeOverride(finalSize);
            if (base.Orientation != Orientation.Horizontal)
                return result;

            StudioCaptionView? caption = null;
            foreach (var child in base.Children)
            {
                if (child is StudioCaptionView text && text.IsVisible && string.IsNullOrWhiteSpace(text.Text) == false)
                    caption = text;
            }
            if (caption == null || caption.IsHeading && caption.SharedBaseline)
                return result;

            var centre = caption.Bounds.Y + caption.AlignmentCentre;
            var scale = LayoutHelper.GetLayoutScale(this);
            var root = TopLevel.GetTopLevel(this);

            var origin = root == null
                ? 0
                : this.TranslatePoint(default, root)?.Y
                    ?? 0;

            centre = Math.Floor((origin + centre) * scale) / scale - origin;
            foreach (var child in base.Children)
            {
                if (child is Viewbox icon && icon.IsVisible)
                    icon.Arrange(new Rect(icon.Bounds.X, centre - icon.Bounds.Height / 2, icon.Bounds.Width, icon.Bounds.Height));
            }

            return result;
        }
    }
}
