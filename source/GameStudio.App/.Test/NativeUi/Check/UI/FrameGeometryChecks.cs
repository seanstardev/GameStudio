using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class FrameGeometryChecks
    {
        public static void Run()
        {
            foreach (var direction in new[] { GridResizeDirection.Rows, GridResizeDirection.Columns })
            foreach (var thickness in new[] { 10, 14, 18, 19, 23, 28 })
            {
                var splitter = (Control)Program.Create("StudioSplitterView", direction);

                var grid = new Grid
                {
                    RowDefinitions = new RowDefinitions(direction == GridResizeDirection.Rows
                        ? "*," + thickness + ",*"
                        : "*"),
                    ColumnDefinitions = new ColumnDefinitions(direction == GridResizeDirection.Columns
                        ? "*," + thickness + ",*"
                        : "*"),
                    Background = new SolidColorBrush(Color.Parse("#0B121D"))
                };

                grid.Children.Add(new Border { Background = new SolidColorBrush(Color.Parse("#142235")) });
                Grid.SetRow(splitter, direction == GridResizeDirection.Rows
                    ? 1
                    : 0);

                Grid.SetColumn(splitter, direction == GridResizeDirection.Columns
                    ? 1
                    : 0);

                grid.Children.Add(splitter);
                var last = new Border { Background = new SolidColorBrush(Color.Parse("#142235")) };
                Grid.SetRow(last, direction == GridResizeDirection.Rows
                    ? 2
                    : 0);

                Grid.SetColumn(last, direction == GridResizeDirection.Columns
                    ? 2
                    : 0);

                grid.Children.Add(last);

                var window = new Window { Width = 600, Height = 400, Content = grid, ShowActivated = false, Position = new PixelPoint(-3000, 30) };
                window.Show();

                try
                {
                    Program.Pump(Task.Delay(40));
                    var line = splitter.GetVisualDescendants().OfType<Border>().Single(border => border.Background is ISolidColorBrush brush && brush.Color == Color.Parse("#283B52"));
                    var point = line.TranslatePoint(new Point(line.Bounds.Width / 2, line.Bounds.Height / 2), splitter)!.Value;

                    var axis = direction == GridResizeDirection.Rows
                        ? point.Y
                        : point.X;

                    var size = direction == GridResizeDirection.Rows
                        ? splitter.Bounds.Height
                        : splitter.Bounds.Width;

                    Check(Math.Abs(size - thickness) < 0.01 && Math.Abs(axis - size / 2) < 0.01,
                        "Divider line centred in its complete " + thickness + "-DIP " + direction + " hit area");
                    if (thickness == 18)
                    {
                        using var image = new RenderTargetBitmap(new PixelSize(600, 400));
                        image.Render(grid);
                        image.Save(Path.Combine(AppContext.BaseDirectory, "splitter-" + direction + ".png"));
                    }
                }
                finally
                {
                    window.Close();
                }
            }

            var input = new TextBox();
            var history = Program.Create("PromptHistoryView", input);
            var workspace = (Control)Program.Create("PromptWorkspaceView", input, history);
            var page = (Border)Program.Field(workspace, "_page");
            Check(page.CornerRadius.TopLeft == 0 && input.CornerRadius.TopLeft == 0
                && page.CornerRadius.BottomLeft == 8 && input.CornerRadius.BottomLeft == 8,
                "Prompt page and input have square top-left corners while keeping the rounded bottom-left");
        }

        public static bool HasBottomMask(Control browser)
        {
            var window = (IntPtr)Program.Field(browser, "_window");
            if (GetClientRect(window, out var bounds) == false)
                return false;
            var region = CreateRectRgn(0, 0, 0, 0);

            try
            {
                var kind = GetWindowRgn(window, region);

                return kind != 0 && PtInRegion(region, 0, 0)
                    && PtInRegion(region, bounds.Right / 2, bounds.Bottom - 1)
                    && PtInRegion(region, 0, bounds.Bottom - 1) == false
                    && PtInRegion(region, bounds.Right - 1, bounds.Bottom - 1) == false;
            }
            finally
            {
                DeleteObject(region);
            }
        }

        public static bool HasRightOcclusion(Control browser, bool holder = false)
        {
            var window = (IntPtr)Program.Field(browser, "_window");
            if (holder)
                window = GetParent(window);
            if (GetClientRect(window, out var bounds) == false)
                return false;
            var region = CreateRectRgn(0, 0, 0, 0);

            try
            {
                return GetWindowRgn(window, region) != 0 && PtInRegion(region, 1, bounds.Bottom / 2)
                    && PtInRegion(region, bounds.Right - 1, bounds.Bottom / 2) == false;
            }
            finally
            {
                DeleteObject(region);
            }
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRectDto
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetClientRect(IntPtr window, out NativeRectDto bounds);

        [DllImport("user32.dll")]
        private static extern IntPtr GetParent(IntPtr window);

        [DllImport("user32.dll")]
        private static extern int GetWindowRgn(IntPtr window, IntPtr region);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PtInRegion(IntPtr region, int x, int y);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteObject(IntPtr region);
    }
}
