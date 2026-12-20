using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace GameStudio.App
{
    // Aligns icon captions by font cap height; descenders do not move a label baseline.
    internal sealed class StudioCaptionView : TextBlock
    {
        private double _referenceCentre;
        private bool _sharedBaseline;
        private bool _heading;

        public bool IsHeading
        {
            get
                => _heading;
            set
            {
                if (_heading == value)
                    return;
                _heading = value;
                base.InvalidateMeasure();
            }
        }

        // Headings always share the cap baseline. Ordinary labels can also opt into a linked row.
        public bool SharedBaseline
        {
            get
                => _heading || _sharedBaseline;
            set
            {
                if (_sharedBaseline == value)
                    return;
                _sharedBaseline = value;
                base.InvalidateMeasure();
            }
        }

        public StudioCaptionView()
        {
            base.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
            base.UseLayoutRounding = false;
        }

        public double RenderedBaseline
            => base.TextLayout.Baseline + DrawingOffset;

        public double AlignmentCentre
        {
            get
            {
                if (base.TextLayout.TextLines.Count != 1)
                    return base.Bounds.Height / 2;

                var scale = LayoutHelper.GetLayoutScale(this);

                return RenderedBaseline + QuantisedReferenceCentre(scale) / scale;
            }
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var measured = base.MeasureOverride(availableSize);
            var scale = LayoutHelper.GetLayoutScale(this);
            var result = new Size(measured.Width, Math.Ceiling(measured.Height * scale) / scale);

            if (base.TextLayout.TextLines.Count != 1)
                return result;

            var reference = new FormattedText("H", CultureInfo.InvariantCulture, base.FlowDirection,
                new Typeface(base.FontFamily, base.FontStyle, _sharedBaseline && !_heading
                    ? FontWeight.Normal
                    : base.FontWeight, base.FontStretch), base.FontSize, Brushes.White);

            var ink = reference.BuildGeometry(default)?.Bounds;

            _referenceCentre = ink.HasValue
                ? ink.Value.Center.Y - reference.Baseline
                : reference.Height + reference.OverhangAfter - reference.Extent / 2 - reference.Baseline;

            return result;
        }

        private double QuantisedReferenceCentre(double scale)
            => Math.Floor(_referenceCentre * scale * 2) / 2;

        private double DrawingOffset
        {
            get
            {
                if (base.TextLayout.TextLines.Count != 1)
                    return 0;
                var scale = LayoutHelper.GetLayoutScale(this);
                var root = TopLevel.GetTopLevel(this);

                var origin = root == null
                    ? 0
                    : this.TranslatePoint(default, root)?.Y
                        ?? 0;

                // Quantise the font metric before choosing a device-pixel baseline.
                // Linked headings share a cap baseline. Round toward the top
                // to leave space for descenders without moving adjacent labels.
                var target = (origin + base.Bounds.Height / 2) * scale - QuantisedReferenceCentre(scale);

                var baseline = (_heading
                    ? Math.Floor(target)
                    : Math.Ceiling(target)) / scale;

                return baseline - origin - base.TextLayout.Baseline;
            }
        }

        protected override void RenderTextLayout(DrawingContext context, Point origin)
        {
            base.RenderTextLayout(context, base.TextLayout.TextLines.Count == 1
                ? new Point(origin.X, DrawingOffset)
                : origin);
        }
    }
}
