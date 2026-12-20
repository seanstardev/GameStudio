using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace GameStudio.App
{
    /// <summary>Displays a game preview, save details and recovery status in the game chooser.</summary>
    internal sealed class OpenGameItemView : Button
    {
        private readonly TextBlock _unavailable = new() { FontSize = 11, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Foreground = StudioTheme.Brush("#F6C97D"), IsVisible = false };
        protected override Type StyleKeyOverride
            => typeof(Button);

        public OpenGameItemView(ProjectInfoDto project, Bitmap? preview, bool alreadyOpen)
            : this(project, preview, alreadyOpen, false)
        {
        }

        public OpenGameItemView(ProjectInfoDto project, Bitmap? preview, bool alreadyOpen, bool compact)
        {
            ArgumentNullException.ThrowIfNull(project);

            var image = new Border
            {
                Width = compact
                    ? 72
                    : 176,
                Height = compact
                    ? 62
                    : 102, CornerRadius = new CornerRadius(8), ClipToBounds = true,
                Background = StudioTheme.Brush("#0B1625"), BorderBrush = StudioTheme.Brush("#334C65"), BorderThickness = new Thickness(1)
            };

            image.Child = preview == null
                ? StudioIcons.Create(StudioIcons.Joystick, StudioTheme.Brush("#7895B4"), 48)
                : new Image { Source = preview, Stretch = Stretch.UniformToFill };

            AutomationProperties.SetAutomationId(image, preview == null
                ? "GamePreviewPlaceholder"
                : "GamePreviewImage");

            if (preview != null && project.PreviewModifiedAt is DateTime saved)
            {
                var note = saved < project.ModifiedAt
                    ? "\nThe game has changed since this preview was saved."
                    : "";

                ToolTip.SetTip(image, "Preview saved " + Date(saved) + note);
            }

            var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
            heading.Children.Add(new StudioCaptionView
            {
                Text = project.Name, FontSize = compact
                    ? 13
                    : 16, FontWeight = FontWeight.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
            });

            if (alreadyOpen || project.NeedsRecovery)
            {
                var status = new Border
                {
                    Child = new TextBlock { Text = project.NeedsRecovery
                        ? "Game recovery"
                        : "Already open", FontSize = 11, Foreground = StudioTheme.Brush(project.NeedsRecovery
                            ? "#FFB4B4"
                            : "#9AC8DF") },
                    Background = StudioTheme.Brush(project.NeedsRecovery
                        ? "#601F28"
                        : "#183447"), CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(8, 4), VerticalAlignment = VerticalAlignment.Center
                };

                Grid.SetColumn(status, 1);
                heading.Children.Add(status);
            }

            var metadata = new WrapPanel { Orientation = Orientation.Horizontal };
            var now = DateTimeOffset.UtcNow;
            if (compact)
                metadata.Children.Add(new TextBlock
                {
                    Text = Size(project.Size) + "  ·  " + (Relative(project.ModifiedAt, now)
                        ?? Date(project.ModifiedAt)),
                    FontSize = 11, Foreground = StudioTheme.Brush("#7895B4"), TextWrapping = TextWrapping.Wrap
                });
            else
            {
                metadata.Children.Add(Detail("Last modified", Date(project.ModifiedAt), Relative(project.ModifiedAt, now)));
                metadata.Children.Add(Detail("Created", Date(project.CreatedAt), Relative(project.CreatedAt, now)));
                var size = Detail("Game size", Size(project.Size));
                ToolTip.SetTip(size, project.Size.ToString("N0") + " bytes (game.html)");
                metadata.Children.Add(size);
            }

            var details = new StackPanel { Spacing = compact
                ? 5
                : 14, VerticalAlignment = VerticalAlignment.Center };

            details.Children.Add(heading);
            details.Children.Add(metadata);
            details.Children.Add(_unavailable);

            var body = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = compact
                ? 10
                : 18 };

            body.Children.Add(image);
            Grid.SetColumn(details, 1);
            body.Children.Add(details);

            body.SizeChanged += (_, _) => image.Width = compact
                ? 72
                : Math.Clamp(body.Bounds.Width * 0.24, 96, 176);

            base.Content = body;

            base.MinHeight = compact
                ? 86
                : 130;

            base.Padding = new Thickness(compact
                ? 10
                : 14);

            base.CornerRadius = new CornerRadius(10);
            base.HorizontalAlignment = HorizontalAlignment.Stretch;
            base.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            base.VerticalContentAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(this, project.Name + (alreadyOpen
                ? ", already open"
                : ""));

            AutomationProperties.SetAutomationId(this, "OpenGameItem-" + project.Name);
        }

        public void SetCopyAvailability(bool available)
        {
            _unavailable.Text = "Close this game first to use it as a starting point.";
            _unavailable.IsVisible = available == false;
            base.IsEnabled = available;
            ToolTip.SetTip(this, available
                ? null
                : _unavailable.Text);
        }

        private static StackPanel Detail(string label, string value, string? relative = null)
        {
            var detail = new StackPanel { Spacing = 5, MinWidth = 140, Margin = new Thickness(0, 0, 16, 6) };
            detail.Children.Add(new TextBlock { Text = label, FontSize = 11, Foreground = StudioTheme.Brush("#7895B4") });
            detail.Children.Add(new TextBlock { Text = value, FontSize = 12, Foreground = StudioTheme.Brush("#C6D8EA") });
            if (relative != null)
                detail.Children.Add(new TextBlock { Text = relative, FontSize = 11, Foreground = StudioTheme.Brush("#7895B4") });

            return detail;
        }

        private static string Date(DateTime value)
            => value == DateTime.MinValue
                ? "Unknown"
                : value.ToLocalTime().ToString("dd MMM yyyy, HH:mm");

        private static string? Relative(DateTime value, DateTimeOffset now)
            => value == DateTime.MinValue
                ? null
                : PromptTimestampFormatter.Relative(new DateTimeOffset(value), now);

        private static string Size(long bytes)
        {
            var units = new[] { "B", "KB", "MB", "GB", "TB", "PB", "EB" };
            var value = (double)bytes;
            var unit = 0;
            while (value >= 1024 && unit < units.Length - 1)
            {
                value /= 1024;
                unit++;
            }

            return value.ToString("0.#") + " " + units[unit];
        }
    }
}
