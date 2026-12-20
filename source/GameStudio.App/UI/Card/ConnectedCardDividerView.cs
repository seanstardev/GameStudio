using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace GameStudio.App
{
    // Both scope headings meet the divider; only the active heading opens into the page.
    internal sealed class ConnectedCardDividerView : Control
    {
        private Control? _selected;
        private IReadOnlyList<Control> _commands = Array.Empty<Control>();
        private bool _vertical;

        public ConnectedCardDividerView()
        {
            base.IsHitTestVisible = false;
        }

        public void SetSelection(Control selected, IReadOnlyList<Control> commands, bool vertical)
        {
            ArgumentNullException.ThrowIfNull(selected);
            ArgumentNullException.ThrowIfNull(commands);
            _selected = selected;
            _commands = commands;
            _vertical = vertical;
            base.InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            var divider = new Pen(StudioTheme.Brush("#2A4058"), 1);

            var edge = _vertical
                ? base.Bounds.Height - 0.5
                : base.Bounds.Width - 0.5;

            if (_vertical)
                context.DrawLine(divider, new Point(0, edge), new Point(base.Bounds.Width, edge));
            else
                context.DrawLine(divider, new Point(edge, 0), new Point(edge, base.Bounds.Height));

            foreach (var command in _commands)
            {
                var origin = command.TranslatePoint(default, this);
                if (origin == null)
                    continue;

                var selected = ReferenceEquals(command, _selected);
                var outline = new Pen(StudioTabHeaderView.Outline(selected), 1);

                var fill = StudioTheme.Brush(selected
                    ? "#0D1725"
                    : "#142235");

                var bounds = new Rect(origin.Value, command.Bounds.Size);
                if (_vertical)
                {
                    context.DrawRectangle(fill, null, new Rect(bounds.Left, bounds.Bottom, bounds.Width, Math.Max(0, edge - bounds.Bottom + 0.5)));
                    context.DrawLine(outline, new Point(bounds.Left + 0.5, bounds.Bottom), new Point(bounds.Left + 0.5, edge));
                    context.DrawLine(outline, new Point(bounds.Right - 0.5, bounds.Bottom), new Point(bounds.Right - 0.5, edge));
                    if (selected == false)
                        context.DrawLine(outline, new Point(bounds.Left, edge), new Point(bounds.Right, edge));
                }
                else
                {
                    context.DrawRectangle(fill, null, new Rect(bounds.Right, bounds.Top, Math.Max(0, edge - bounds.Right + 0.5), bounds.Height));
                    context.DrawLine(outline, new Point(bounds.Right, bounds.Top + 0.5), new Point(edge, bounds.Top + 0.5));
                    context.DrawLine(outline, new Point(bounds.Right, bounds.Bottom - 0.5), new Point(edge, bounds.Bottom - 0.5));
                    if (selected == false)
                        context.DrawLine(outline, new Point(edge, bounds.Top), new Point(edge, bounds.Bottom));
                }
            }
        }
    }
}
