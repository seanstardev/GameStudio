using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using GameStudio.App;

namespace GameStudio.Gallery
{
    // Only the current option uses Studio's screenshot shader. All options share one source.
    /// <summary>Displays checkpoint transition alternatives for visual comparison in the Gallery.</summary>
    internal sealed class CheckpointReviewView : Grid
    {
        internal static readonly string[] Modes = { "Current · CRT", "A · Clean frame", "B · Inset print" };
        private readonly Border _stage = new();
        private readonly TextBlock _message = new() { Foreground = Brushes.LightSteelBlue, FontSize = 12 };
        private readonly ComboBox _mode = new() { ItemsSource = Modes, Width = 175 };
        private Bitmap? _original;
        private Bitmap? _crt;

        public CheckpointReviewView(string mode)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(mode);
            base.RowDefinitions = new RowDefinitions("Auto,*,Auto");
            base.RowSpacing = 12;
            base.Margin = new Thickness(18);
            var header = new DockPanel();
            var open = new Button { Content = "Try image…", Margin = new Thickness(8, 0, 0, 0) };

            open.Click += async (_, _) =>
            {
                var host = TopLevel.GetTopLevel(this);
                if (host == null)
                    return;

                var files = await host.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Compare a game screenshot",
                    FileTypeFilter = new[] { FilePickerFileTypes.ImageAll }
                });

                if (files.Count == 0)
                    return;

                try
                {
                    await using var stream = await files[0].OpenReadAsync();
                    if (TopLevel.GetTopLevel(this) != null)
                        Load(Bitmap.DecodeToWidth(stream, 1440));
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
                {
                    _message.Text = "Could not read this image. Try a PNG or JPEG.";
                }
            };

            DockPanel.SetDock(open, Dock.Right);
            header.Children.Add(open);
            DockPanel.SetDock(_mode, Dock.Right);
            header.Children.Add(_mode);
            header.Children.Add(new StudioCaptionView
            {
                Text = "Checkpoint #3", FontSize = 25, FontWeight = FontWeight.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });
            base.Children.Add(header);
            Grid.SetRow(_stage, 1);
            base.Children.Add(_stage);
            Grid.SetRow(_message, 2);
            base.Children.Add(_message);
            _mode.SelectedItem = mode;
            _mode.SelectionChanged += (_, _) => Refresh();
            base.AttachedToVisualTree += (_, _) => Load(Harbour());

            base.DetachedFromVisualTree += (_, _) =>
            {
                _stage.Child = null;
                _original?.Dispose();
                _crt?.Dispose();
                _original = null;
                _crt = null;
            };
        }

        private void Load(Bitmap image)
        {
            _original?.Dispose();
            _crt?.Dispose();
            _crt = null;
            _original = image;
            Refresh();
        }

        private void Refresh()
        {
            if (_original == null)
                return;

            if (_mode.SelectedIndex == 0)
            {
                if (_crt == null)
                {
                    using var raw = new MemoryStream();
                    _original.Save(raw);
                    using var rendered = new MemoryStream(CheckpointScreenshotShader.Render(raw.ToArray()));
                    _crt = new Bitmap(rendered);
                }
                _stage.Child = CheckpointTransitionView.Screen(_crt);
                _message.Text = "Current treatment   /   Curved glass, scan lines and shaded corners";
                return;
            }

            var inset = _mode.SelectedIndex == 2;

            _stage.Child = new Border
            {
                Child = new Image { Source = _original, Stretch = Stretch.Uniform },
                Background = inset
                    ? StudioTheme.Brush("#16283B")
                    : Brushes.Black,
                BorderBrush = StudioTheme.Brush("#334C65"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(inset
                    ? 12
                    : 6), ClipToBounds = true,
                Padding = new Thickness(inset
                    ? 18
                    : 0)
            };

            _message.Text = inset
                ? "Inset print   /   A themed surround keeps the entire game frame away from the rounded corners."
                : "Clean frame   /   Original colours and proportions, with a thin edge and no distortion.";
        }

        private static RenderTargetBitmap Harbour()
        {
            var frame = new RenderTargetBitmap(new PixelSize(960, 540));
            using var canvas = frame.CreateDrawingContext();
            void Box(string colour, double x, double y, double w, double h)
                => canvas.FillRectangle(Brush.Parse(colour), new Rect(x, y, w, h));

            void Label(string value, int x, int y)
            {
                var text = new FormattedText(value, System.Globalization.CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, new Typeface("Consolas"), 17, Brushes.White);

                canvas.DrawText(text, new Point(x, y));
            }

            Box("#172840", 0, 0, 960, 540);
            for (int i = 0; i < 110; i++)
                Box("#91AEC3", i * 431 % 960, i * 151 % 255, 2, 2);

            canvas.DrawEllipse(Brush.Parse("#FFE1A4"), null, new Point(665, 179), 69, 69);
            Box("#13354A", 0, 315, 960, 225);
            for (int i = 0; i < 90; i++)
                Box("#35607A", i * 167 % 960, 315 + i * 83 % 225, 20 + i % 62, 2);

            for (int i = 0; i < 42; i++)
            {
                int width = 8 + i * 31 % 64;
                Box("#DEAD71", 665 - width + i * 13 % 15, 317 + i * 5, width * 2, 2);
            }

            for (int i = 0; i < 24; i++)
            {
                if (i is >= 13 and <= 19)
                    continue;
                int height = 30 + i * 73 % 140;
                Box("#0B192C", i * 40, 315 - height, 41, height);
                for (int j = 0; j < height / 18; j++)
                    Box("#FFBC65", i * 40 + 7 + j % 2 * 12, 325 - height + j * 18, 9, 4);
            }

            Box("#080F1E", 0, 416, 550, 22);
            for (int i = 0; i < 6; i++)
                Box("#080F1E", 30 + i * 96, 438, 13, 102);

            Box("#EC7A49", 436, 363, 28, 37);
            Box("#FFDAA0", 440, 343, 24, 20);
            Box("#0D131F", 437, 335, 31, 12);
            Box("#080F1E", 436, 400, 10, 16);
            Box("#080F1E", 454, 400, 10, 16);
            Label("HP   80 / 100", 24, 20);
            Box("#60E4CB", 24, 48, 136, 6);
            Label("COINS   038", 824, 20);
            Label("03   /   OLD HARBOUR", 24, 498);
            Label("02:17", 875, 498);

            return frame;
        }
    }
}
