using System;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace GameStudio.App
{
    // One title and rule treatment for every Studio dropdown display.
    internal sealed class StudioDropdownHeadingView : StackPanel
    {
        public StudioDropdownHeadingView(string title, string icon)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(title);
            base.Spacing = 8;
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
            row.Children.Add(StudioIcons.Create(icon, StudioTheme.Brush("#B7C8DF"), 16));

            var label = new StudioCaptionView
            {
                Text = title, IsHeading = true, FontSize = 15, FontWeight = FontWeight.SemiBold,
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
            };

            Grid.SetColumn(label, 1);
            row.Children.Add(label);
            base.Children.Add(row);
            base.Children.Add(new Border { Height = 1, Background = StudioTheme.Brush("#456079") });
        }
    }
}
