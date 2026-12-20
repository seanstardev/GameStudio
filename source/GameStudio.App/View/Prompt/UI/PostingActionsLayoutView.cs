using System;
using Avalonia;
using Avalonia.Controls;

namespace GameStudio.App
{
    // Keep attachments, optional Activity and the paired Resource and Auto detect controls responsive.
    internal sealed class PostingActionsLayoutView : Panel
    {
        private const double Gap = 8;
        private readonly Control _uploads;
        private readonly Control _activity;
        private readonly Control _tools;
        private bool _compact;
        private bool _stacked;
        public bool Inline { get; set; }

        public PostingActionsLayoutView(Control uploads, Control activity, Control tools)
        {
            ArgumentNullException.ThrowIfNull(uploads);
            ArgumentNullException.ThrowIfNull(activity);
            ArgumentNullException.ThrowIfNull(tools);
            _uploads = uploads;
            _activity = activity;
            _tools = tools;
            base.Children.Add(uploads);
            base.Children.Add(activity);
            base.Children.Add(tools);
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var unbounded = new Size(double.PositiveInfinity, double.PositiveInfinity);
            foreach (var child in base.Children)
                child.Measure(unbounded);

            var primaryWidth = _tools.DesiredSize.Width;

            var toolsGap = primaryWidth > 0
                ? Gap
                : 0;

            var activityWidth = _activity.IsVisible
                ? _activity.DesiredSize.Width + Gap
                : 0;

            var normalWidth = _uploads.DesiredSize.Width + activityWidth + primaryWidth + toolsGap;

            var width = double.IsFinite(availableSize.Width)
                ? availableSize.Width
                : normalWidth;

            _compact = normalWidth > width;
            // At exceptionally narrow widths keep complete attachment buttons on their own row.
            _stacked = _compact && width < _uploads.DesiredSize.Width + primaryWidth + toolsGap;

            var uploadsWidth = _stacked
                ? width
                : width - primaryWidth - toolsGap - (_compact
                    ? 0
                    : activityWidth);

            _uploads.Measure(new Size(Math.Max(0, uploadsWidth), double.PositiveInfinity));
            var requestHeight = _tools.DesiredSize.Height;
            if (primaryWidth == 0 && _compact && _activity.IsVisible)
                return new Size(width, _uploads.DesiredSize.Height + Gap + _activity.DesiredSize.Height);


            var primaryHeight = _compact && _activity.IsVisible
                ? requestHeight + Gap + _activity.DesiredSize.Height
                : Math.Max(requestHeight, _activity.DesiredSize.Height);

            var height = _stacked
                ? _uploads.DesiredSize.Height + Gap + primaryHeight
                : Math.Max(_uploads.DesiredSize.Height, primaryHeight);

            return new Size(Math.Min(normalWidth, width), height);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var request = _tools.DesiredSize;
            var activity = _activity.DesiredSize;

            var requestX = _stacked
                ? 0
                : _uploads.DesiredSize.Width + (_tools.DesiredSize.Width > 0
                    ? Gap
                    : 0);

            var requestHeight = request.Height;

            var primaryY = _stacked
                ? _uploads.DesiredSize.Height + Gap
                : 0;

            var uploadsWidth = _uploads.DesiredSize.Width;

            var uploadsX = Inline || _activity.IsVisible
                ? 0
                : Math.Max(0, finalSize.Width - ComposerLayoutStyle.PromptControlsWidth
                    - ComposerLayoutStyle.AttachmentInset - uploadsWidth);

            _uploads.Arrange(new Rect(uploadsX, 0, Math.Max(0, uploadsWidth), _uploads.DesiredSize.Height));
            if (request.Width == 0 && _compact && _activity.IsVisible)
            {
                _tools.Arrange(default);
                _activity.Arrange(new Rect(Math.Max(0, uploadsWidth - activity.Width), _uploads.DesiredSize.Height + Gap, activity.Width, activity.Height));
                return finalSize;
            }

            _tools.Arrange(new Rect(_activity.IsVisible
                ? requestX
                : Math.Max(0, finalSize.Width - request.Width), primaryY, request.Width, requestHeight));
            if (_activity.IsVisible == false)
                _activity.Arrange(default);
            else if (_compact)
                _activity.Arrange(new Rect(Math.Max(0, requestX + request.Width - activity.Width), primaryY + requestHeight + Gap, activity.Width, activity.Height));
            else
                _activity.Arrange(new Rect(requestX + request.Width + Gap, (requestHeight - activity.Height) / 2, activity.Width, activity.Height));

            return finalSize;
        }
    }
}
