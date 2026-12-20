using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace GameStudio.App
{
    /// <summary>Renders patch lines for review without applying the proposed changes.</summary>
    internal sealed class PatchCodeView : Grid
    {
        public static readonly AttachedProperty<AppLog?> LogProperty =
            AvaloniaProperty.RegisterAttached<PatchCodeView, Control, AppLog?>("Log", inherits: true);

        private readonly ListBox _files;
        private readonly ListBox _code;
        private readonly TextBlock _path;

        public Control FileIndex { get; }

        public PatchCodeView(IReadOnlyList<PatchFileDto> files)
        {
            ArgumentNullException.ThrowIfNull(files);
            base.RowDefinitions = new RowDefinitions("Auto,Auto,*");
            base.RowSpacing = 8;
            var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
            heading.Children.Add(new TextBlock { Text = "Patch contents", VerticalAlignment = VerticalAlignment.Center, FontSize = 16, FontWeight = FontWeight.SemiBold });
            var copy = new Button { Content = StudioIcons.Label("Copy patch file", StudioIcons.Copy), Padding = new Thickness(8, 4), IsEnabled = files.Count > 0 };
            ActionButtonStyle.Regular(copy);
            Grid.SetColumn(copy, 1);
            heading.Children.Add(copy);
            base.Children.Add(heading);

            _files = new ListBox
            {
                ItemsSource = files, MinHeight = 28,
                Background = Brush("#0B1623"), BorderThickness = new Thickness(0),
                ItemTemplate = new FuncDataTemplate<PatchFileDto>((file, _) => new TextBlock
                {
                    Text = file?.Path, FontSize = 13, TextWrapping = TextWrapping.Wrap,
                    Foreground = StudioTheme.Brush("#87CEFA")
                })
            };

            _files.Styles.Add(new Style(selector => selector.OfType<ListBoxItem>())
            {
                Setters =
                {
                    new Setter(TemplatedControl.PaddingProperty, new Thickness(8, 5)),
                    new Setter(Control.MinHeightProperty, 36d),
                    new Setter(Control.CursorProperty, new Cursor(StandardCursorType.Hand)),
                    new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch)
                }
            });

            AutomationProperties.SetAutomationId(_files, "PatchFileIndex");

            ScrollViewer.SetVerticalScrollBarVisibility(_files, ScrollBarVisibility.Auto);
            ScrollViewer.SetHorizontalScrollBarVisibility(_files, ScrollBarVisibility.Disabled);
            FileIndex = _files;

            _path = new TextBlock { Foreground = Brushes.LightSteelBlue, FontSize = 11, TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(_path, 1);
            base.Children.Add(_path);

            _code = new ListBox
            {
                Background = Brush("#080F19"), BorderBrush = Brush("#2D4861"), BorderThickness = new Thickness(1),
                Padding = new Thickness(10), FontFamily = new FontFamily("Cascadia Mono,Consolas"), FontSize = 12,
                ItemTemplate = new FuncDataTemplate<PatchLineDto>((line, _) => new SelectableTextBlock
                {
                    Text = Preview(line?.Text
                        ?? ""), Foreground = Colour(line?.Instruction
                        ?? "context"), TextWrapping = TextWrapping.NoWrap,
                    MinHeight = 18, FontFamily = new FontFamily("Cascadia Mono,Consolas"), FontSize = 12
                })
            };

            _code.Styles.Add(new Style(selector => selector.OfType<ListBoxItem>())
            {
                Setters =
                {
                    new Setter(TemplatedControl.PaddingProperty, new Thickness(0)),
                    new Setter(Control.MinHeightProperty, 18d)
                }
            });

            ScrollViewer.SetHorizontalScrollBarVisibility(_code, ScrollBarVisibility.Auto);
            ScrollViewer.SetVerticalScrollBarVisibility(_code, ScrollBarVisibility.Auto);
            AutomationProperties.SetAutomationId(_code, "PatchCodeLines");
            Grid.SetRow(_code, 2);
            base.Children.Add(_code);

            copy.Click += async (_, _) =>
            {
                if (_files.SelectedItem is PatchFileDto file && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                    await clipboard.SetTextAsync(string.Join("\n", file.Lines.Select(line => line.Text)));
            };


            _files.SelectionChanged += (_, _) => Select();
            if (files.Count > 0)
                _files.SelectedIndex = 0;
            else
            {
                FileIndex.IsVisible = false;
                _path.Text = "No captured patch is available for this activity. Evidence may have expired or no patch has been received.";
            }
        }

        public static IBrush Colour(string instruction)
            => Brush(instruction switch
            {
                "add" => "#8EDDA4",
                "remove" => "#F399A5",
                "header" => "#86BEF1",
                _ => "#D2DAE5"
            });

        private void Select()
        {
            if (_files.SelectedItem is not PatchFileDto file)
                return;

            _path.Text = file.Lines.Any(line => line.Text.Length > 4000)
                ? file.Path + " · Long lines clipped at 4,000 characters in this preview. Copy patch file retains complete lines."
                : file.Path;

            _code.ItemsSource = file.Lines;
            _code.SelectedIndex = -1;
            var scroll = _code.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
            if (scroll != null)
                scroll.Offset = default;

        }

        private static string Preview(string line)
            => line.Length > 4000
                ? line[..4000] + " … [long line clipped in preview]"
                : line;

        private static IBrush Brush(string colour)
            => StudioTheme.Brush(colour);
    }
}
