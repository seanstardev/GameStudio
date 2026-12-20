using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace GameStudio.App
{
    /// <summary>Selects the labels, icons and colours that distinguish request modes and upload actions.</summary>
    internal static class PromptRequestStyle
    {
        public static IBrush ResourceBrush { get; } = new SolidColorBrush(Accent(PromptRequestModeEnum.Resource));
        public const double UploadIconSize = 18;
        public const double ProjectHeight = 68;
        public const double PlainHeight = 46;

        public static IBrush DisabledUploadForeground
            => StudioTheme.Brush("#B1C6DC");

        public static string Title(PromptRequestModeEnum mode)
            => mode switch
            {
                PromptRequestModeEnum.Project => "Request changes",
                PromptRequestModeEnum.PromptOnly => "Ask agent",
                PromptRequestModeEnum.Resource => "Resource request",
                PromptRequestModeEnum.Plan => "Plan request",
                _ => throw new ArgumentOutOfRangeException(nameof(mode))
            };

        public static string UploadTitle(PromptRequestModeEnum mode)
            => mode == PromptRequestModeEnum.PromptOnly
                ? "Prompt"
                : Title(mode);

        public static string Icon(PromptRequestModeEnum mode, bool creating = false)
            => mode switch
            {
                PromptRequestModeEnum.Project => creating
                    ? StudioIcons.CreateGame
                    : StudioIcons.Joystick,
                PromptRequestModeEnum.PromptOnly => StudioIcons.SpeechBubble,
                PromptRequestModeEnum.Resource => StudioIcons.ResourceTiles,
                PromptRequestModeEnum.Plan => StudioIcons.Checklist,
                _ => throw new ArgumentOutOfRangeException(nameof(mode))
            };

        public static Color Accent(PromptRequestModeEnum mode)
            => Color.Parse(mode switch
            {
                PromptRequestModeEnum.Project => StudioColours.ChangeAccent,
                PromptRequestModeEnum.PromptOnly => StudioColours.QuestionAccent,
                PromptRequestModeEnum.Resource => StudioColours.Resource,
                PromptRequestModeEnum.Plan => "#C18A5A",
                _ => throw new ArgumentOutOfRangeException(nameof(mode))
            });

        public static Color Darken(Color colour, double factor)
            => Color.FromRgb((byte)Math.Round(colour.R * factor), (byte)Math.Round(colour.G * factor), (byte)Math.Round(colour.B * factor));

        public static void ApplyUpload(Button button, PromptRequestModeEnum mode)
        {
            ArgumentNullException.ThrowIfNull(button);
            if (mode is not (PromptRequestModeEnum.Project or PromptRequestModeEnum.PromptOnly))
                throw new ArgumentOutOfRangeException(nameof(mode));

            var project = mode == PromptRequestModeEnum.Project;
            button.FontWeight = FontWeight.SemiBold;
            button.Foreground = Brushes.White;

            button.Background = project
                ? UploadFill(project, "#22744E", "#185539")
                : UploadFill(project, "#136687", "#104D69");

            button.BorderBrush = new SolidColorBrush(Color.Parse(project
                ? "#54A879"
                : "#4BA4B8"));

            button.Resources["ButtonBackgroundPointerOver"] = project
                ? UploadFill(project, "#298458", "#1B6342")
                : UploadFill(project, "#17799B", "#125C79");

            button.Resources["ButtonBorderBrushPointerOver"] = new SolidColorBrush(Accent(mode));
            button.Resources["ButtonForegroundPointerOver"] = Brushes.White;

            button.Resources["ButtonBackgroundPressed"] = project
                ? UploadFill(project, "#154C34", "#1B603F")
                : UploadFill(project, "#0C415A", "#105471");

            button.Resources["ButtonBorderBrushPressed"] = button.BorderBrush;
            button.Resources["ButtonForegroundPressed"] = Brushes.White;
            button.Resources["ButtonBackgroundDisabled"] = StudioTheme.Brush("#192A3B");
            button.Resources["ButtonBorderBrushDisabled"] = StudioTheme.Brush("#405870");
            button.Resources["ButtonForegroundDisabled"] = DisabledUploadForeground;
        }

        private static DrawingBrush UploadFill(bool project, string top, string bottom)
        {
            var height = project
                ? ProjectHeight
                : PlainHeight;

            var face = new Rect(0, 0, 180, height);
            var origin = new RelativePoint(0.5, -0.06, RelativeUnit.Relative);

            var light = Color.Parse(project
                ? "#A1FFD1"
                : "#92F0FF");

            var drawing = new DrawingGroup();
            using (var context = drawing.Open())
            {
                context.DrawRectangle(VerticalFill(top, bottom), null, face);
                context.DrawRectangle(new RadialGradientBrush
                {
                    Center = origin, GradientOrigin = origin,
                    RadiusX = new RelativeScalar(0.67, RelativeUnit.Relative),
                    RadiusY = new RelativeScalar(0.38, RelativeUnit.Relative),
                    GradientStops = new GradientStops { new(Color.FromArgb(138, light.R, light.G, light.B), 0), new(Color.FromArgb(0, light.R, light.G, light.B), 1) }
                }, null, face);
                context.DrawRectangle(VerticalFill("#22FFFFFF", "#00FFFFFF"), null, new Rect(0, 0, face.Width, height * 0.15));
                context.DrawRectangle(VerticalFill("#00001724", "#42001724"), null, new Rect(0, height - 7, face.Width, 7));
                context.DrawRectangle(new LinearGradientBrush
                {
                    StartPoint = RelativePoint.TopLeft, EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                    GradientStops = new GradientStops
                    {
                        new(Color.Parse("#45FFFFFF"), 0), new(Color.Parse("#B5FFFFFF"), 0.5), new(Color.Parse("#45FFFFFF"), 1)
                    }
                }, null, new Rect(0, 0, face.Width, 1));
            }

            return new DrawingBrush(drawing) { Stretch = Stretch.Fill };
        }

        private static LinearGradientBrush VerticalFill(string top, string bottom)
            => new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = new GradientStops
                {
                    new(Color.Parse(top), 0),
                    new(Color.Parse(bottom), 1)
                }
            };

        public static void ApplyCamera(ToggleButton camera)
        {
            ArgumentNullException.ThrowIfNull(camera);
            camera.Background = StudioTheme.Brush("#1A293B");
            camera.BorderBrush = StudioTheme.Brush("#4488A3");
            foreach (var state in new[] { "", "PointerOver", "Pressed", "Disabled", "Checked", "CheckedPointerOver", "CheckedPressed", "CheckedDisabled" })
            {
                var fill = state switch
                {
                    "PointerOver" => "#264253",
                    "Pressed" => "#122A38",
                    "Disabled" => "#132732",
                    "Checked" => "#145B73",
                    "CheckedPointerOver" => "#1B718A",
                    "CheckedPressed" => "#104657",
                    "CheckedDisabled" => "#17333D",
                    _ => "#1A293B"
                };

                camera.Resources["ToggleButtonBackground" + state] = StudioTheme.Brush(fill);

                camera.Resources["ToggleButtonBorderBrush" + state] = StudioTheme.Brush(state.Contains("Disabled", StringComparison.Ordinal)
                    ? "#34505D"
                    : "#4488A3");

                camera.Resources["ToggleButtonForeground" + state] = StudioTheme.Brush(state.Contains("Disabled", StringComparison.Ordinal)
                    ? "#91A9B3"
                    : "#F0F7FA");
            }
        }

        public static StackPanel Header(PromptRequestModeEnum mode, bool active, bool creating = false)
        {
            var colour = Accent(mode);

            var brush = new SolidColorBrush(active
                ? colour
                : Darken(colour, 0.68));

            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
            row.Children.Add(StudioIcons.Create(Icon(mode, creating), brush, 20));
            row.Children.Add(new StudioCaptionView { Text = mode == PromptRequestModeEnum.Project && creating
                ? "Create game"
                : Title(mode), VerticalAlignment = VerticalAlignment.Center });

            return row;
        }

        public static StackPanel UploadLabel(PromptRequestModeEnum mode, bool creating = false)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(StudioIcons.Create(mode == PromptRequestModeEnum.Project && creating
                ? StudioIcons.CreateGame
                : StudioIcons.Upload, Brushes.LightSteelBlue, UploadIconSize));
            row.Children.Add(new StudioCaptionView { Text = mode == PromptRequestModeEnum.Project && creating
                ? "Create game"
                : UploadTitle(mode), VerticalAlignment = VerticalAlignment.Center });

            return row;
        }
    }
}
