using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace GameStudio.App
{
    internal sealed class StudioSplitterView : GridSplitter
    {
        public StudioSplitterView(GridResizeDirection direction)
        {
            var columns = direction == GridResizeDirection.Columns;
            base.ResizeDirection = direction;
            base.ResizeBehavior = GridResizeBehavior.PreviousAndNext;
            base.HorizontalAlignment = HorizontalAlignment.Stretch;
            base.VerticalAlignment = VerticalAlignment.Stretch;
            base.ShowsPreview = false;
            base.Padding = new Thickness(0);
            base.BorderThickness = new Thickness(0);

            base.Cursor = new Cursor(columns
                ? StandardCursorType.SizeWestEast
                : StandardCursorType.SizeNorthSouth);

            var line = new Border
            {
                UseLayoutRounding = false, CornerRadius = new CornerRadius(1),
                Background = StudioTheme.Brush("#283B52"),
                HorizontalAlignment = columns
                    ? HorizontalAlignment.Center
                    : HorizontalAlignment.Stretch,

                VerticalAlignment = columns
                    ? VerticalAlignment.Stretch
                    : VerticalAlignment.Center,

                Width = columns
                    ? 1
                    : double.NaN,

                Height = columns
                    ? double.NaN
                    : 1,

                Margin = columns
                    ? new Thickness(0, 12)
                    : new Thickness(16, 0)
            };

            var hitArea = new Border { Background = Brushes.Transparent, Child = line };
            base.Template = new FuncControlTemplate<GridSplitter>((_, _) => hitArea);
            base.PointerEntered += (_, _) => line.Background = StudioTheme.Brush("#62B6F7");
            base.PointerExited += (_, _) => line.Background = StudioTheme.Brush("#283B52");
        }
    }
}
