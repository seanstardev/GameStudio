using Avalonia;
using Avalonia.Controls;

namespace GameStudio.App
{
    internal static class ComposerLayoutStyle
    {
        public const double DefaultLowerShare = 0.28;
        public const double LowerMinimumHeight = 268;
        public const double BrowserMinimumHeight = 220;
        public const double DividerHeight = 10;
        public const int PromptControlsWidth = 211;
        public const int AttachmentInset = 12;
        public const int AttachmentIconWidth = 32;
        public const int SnapMenuWidth = 30;
        public const int ResourceIconWidth = 48;
        public const int AttachmentGap = 6;
        public const int DirectAttachmentGap = 3;
        public const int DirectAttachmentWidth = 16 + DirectAttachmentGap + 19 + AttachmentGap;
        public const int IconStripWidth = DirectAttachmentWidth + AttachmentIconWidth * 2 + SnapMenuWidth + ResourceIconWidth + AttachmentGap * 2;
        public const int LabelledStripWidth = 332 + DirectAttachmentWidth;
        public const int CompactUploadWidth = 288;
        public const int IconUploadThreshold = 248;
        public const double PromptMinimumHeight = 252;
        public const double HeadingMinimumHeight = 152;
        public const double HeadingMaximumHeight = 216;
        public static Thickness PromptMargin
            => new(10, 6, 10, 10);

        // Each pane owns its rows; only their dimensions are shared.
        public static RowDefinitions CreateRows(bool includeNavigation)
        {
            var rows = new RowDefinitions();
            if (includeNavigation)
                rows.Add(new RowDefinition(GridLength.Auto));
            rows.Add(new RowDefinition(new GridLength(1 - DefaultLowerShare, GridUnitType.Star)) { MinHeight = BrowserMinimumHeight });
            rows.Add(new RowDefinition(new GridLength(DividerHeight)));
            rows.Add(new RowDefinition(new GridLength(DefaultLowerShare, GridUnitType.Star)) { MinHeight = LowerMinimumHeight });

            return rows;
        }
    }
}
