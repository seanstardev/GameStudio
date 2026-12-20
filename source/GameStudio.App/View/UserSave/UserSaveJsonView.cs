using System;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace GameStudio.App
{
    internal static class UserSaveJsonView
    {
        public static Control Create(string payload)
        {
            ArgumentNullException.ThrowIfNull(payload);
            using var document = JsonDocument.Parse(payload);
            var json = JsonSerializer.Serialize(document.RootElement, new JsonSerializerOptions { WriteIndented = true });
            var font = new FontFamily("Consolas");
            if (json.Length > 32768)
                return new TextBox { Text = json, IsReadOnly = true, AcceptsReturn = true, FontFamily = font, TextWrapping = TextWrapping.NoWrap };

            var numbers = new TextBlock
            {
                Text = string.Join("\n", Enumerable.Range(1, 1 + json.Count(character => character == '\n'))),
                TextAlignment = TextAlignment.Right, FontFamily = font, FontSize = 14, LineHeight = 21, Foreground = Brushes.LightSlateGray
            };

            var code = new SelectableTextBlock { FontFamily = font, FontSize = 14, LineHeight = 21 };
            var index = 0;
            foreach (Match match in Regex.Matches(json, @"""(?:\\.|[^""\\])*""|-?[\d.eE+-]+|true|false|null"))
            {
                var end = match.Index + match.Length;

                var brush = end < json.Length && json[end] == ':'
                    ? Brushes.LightSkyBlue
                    : match.Value[0] == '"'
                        ? Brushes.LightGreen
                        : Brushes.PeachPuff;

                code.Inlines!.Add(new Run(json[index..match.Index]));
                code.Inlines.Add(new Run(match.Value) { Foreground = brush });
                index = end;
            }
            code.Inlines!.Add(new Run(json[index..]));
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 18, Children = { numbers, code } };

            return new ScrollViewer { Content = row, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        }
    }
}
