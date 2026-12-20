using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace GameStudio.App
{
    // Full message ownership stays with the snapshot; layout limits only the preview.
    internal sealed class ActivityMessageView : TextBlock
    {
        private double _width = 204;

        public bool FitRemainingHeight { get; init; }
        public string PreviewText { get; private set; } = "";

        public ActivityMessageView(string text, IBrush foreground)
        {
            ArgumentNullException.ThrowIfNull(text);
            ArgumentNullException.ThrowIfNull(foreground);
            base.Text = text;
            base.Foreground = foreground;
            base.FontSize = 11;
            base.LineHeight = 16;
            base.TextWrapping = TextWrapping.Wrap;
            base.TextTrimming = TextTrimming.CharacterEllipsis;
            base.VerticalAlignment = VerticalAlignment.Stretch;
            base.ClipToBounds = true;
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            _width = double.IsFinite(availableSize.Width)
                ? Math.Max(1, availableSize.Width)
                : 204;

            if (base.MaxLines == 0)
                SetLines(double.IsFinite(availableSize.Height)
                    ? availableSize.Height
                    : 160);

            var measured = base.MeasureOverride(availableSize);

            // A stretched preview must not reserve its previous line count when the board shrinks.
            return FitRemainingHeight
                ? new Size(measured.Width, 0)
                : measured;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            _width = Math.Max(1, finalSize.Width);
            SetLines(finalSize.Height);

            // TextBlock rebuilds for the final bounds; invalidating measure here schedules another layout pass.
            return base.ArrangeOverride(finalSize);
        }

        protected override TextLayout CreateTextLayout(string? text)
        {
            var message = text
                ?? "";

            var visibleLines = Math.Max(1, base.MaxLines);

            using var measured = Layout(message, visibleLines + 1);
            if (measured.TextLines.Count <= visibleLines)
            {
                PreviewText = message;

                return Layout(message, visibleLines);
            }
            var last = measured.TextLines[visibleLines - 1];
            var start = last.FirstTextSourceIndex;
            var length = Math.Max(0, last.Length - last.NewLineLength);
            var tail = message.Substring(start, Math.Min(length, message.Length - start));
            var elements = StringInfo.ParseCombiningCharacters(tail);
            var low = 0;
            var high = elements.Length;

            // Fit the ellipsis on the final visible line, without shaping the hidden
            // remainder or cutting a surrogate pair/combining-character sequence.
            while (low < high)
            {
                var middle = (low + high + 1) / 2;

                var end = middle == elements.Length
                    ? tail.Length
                    : elements[middle];

                using var candidate = Layout(tail[..end].TrimEnd() + "…", 1, TextWrapping.NoWrap);
                if (candidate.WidthIncludingTrailingWhitespace <= _width)
                    low = middle;
                else
                    high = middle - 1;
            }

            var finalEnd = low == elements.Length
                ? tail.Length
                : elements[low];

            PreviewText = message[..(start + finalEnd)].TrimEnd() + "…";

            return Layout(PreviewText, visibleLines);
        }

        private TextLayout Layout(string text, int lines, TextWrapping wrapping = TextWrapping.Wrap)
            => new(text, new Typeface(base.FontFamily, base.FontStyle, base.FontWeight, base.FontStretch),
                base.FontSize, base.Foreground, textWrapping: wrapping,
                maxWidth: _width, lineHeight: base.LineHeight, maxLines: lines);

        private void SetLines(double height)
        {
            // One additional line is enough to establish that the preview is truncated.
            base.MaxLines = Math.Max(1, (int)Math.Min(10000, Math.Floor(height / base.LineHeight)));
        }
    }
}

