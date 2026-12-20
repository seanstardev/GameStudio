using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace GameStudio.App
{
    /// <summary>Renders a native preview of Markdown while the editor retains the source. HTML and remote content never execute.</summary>
    internal sealed class ResourceMarkdownView : Border
    {
        private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
            .DisableHtml().UsePipeTables().UseEmphasisExtras().Build();

        private readonly ScrollViewer _scroll = new()
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };

        private string? _source;
        private int _generation;
        private int _remaining;

        public ResourceMarkdownView()
        {
            base.Background = StudioTheme.Brush("#0B121D");
            base.BorderBrush = StudioTheme.Brush("#334C65");
            base.BorderThickness = new Thickness(1);
            base.CornerRadius = new CornerRadius(8);
            base.Padding = new Thickness(4);
            base.Child = _scroll;
            AutomationProperties.SetAutomationId(this, "ResourceMarkdownPreview");
        }

        public static bool Supports(string name, string mediaType)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            ArgumentException.ThrowIfNullOrWhiteSpace(mediaType);
            var extension = Path.GetExtension(name);

            return mediaType.Equals("text/markdown", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".md", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".markdown", StringComparison.OrdinalIgnoreCase);
        }

        public async void ShowText(string source)
        {
            ArgumentNullException.ThrowIfNull(source);
            if (_source == source)
                return;

            _source = source;
            var generation = ++_generation;
            _scroll.Offset = default;
            _scroll.Content = new TextBlock { Text = "Preparing preview…", Margin = new Thickness(16) };

            try
            {
                var document = await Task.Run(() => Markdown.Parse(source, Pipeline));
                if (generation != _generation)
                    return;

                // Bound the visual tree even for a pasted document with thousands of tiny spans.
                _remaining = 2500;
                var body = new StackPanel { Spacing = 12, Margin = new Thickness(18, 12, 18, 18) };
                foreach (var block in document)
                {
                    if (_remaining <= 0)
                        break;
                    body.Children.Add(Render(block));
                }
                if (_remaining <= 0 || body.Children.Count == 0)
                {
                    var message = _remaining <= 0
                        ? "Preview shortened. Choose Edit for the complete source."
                        : "This document is empty.";

                    body.Children.Add(new TextBlock { Text = message, Foreground = Brushes.LightSteelBlue, TextWrapping = TextWrapping.Wrap });
                }
                _scroll.Content = body;
            }
            catch (Exception)
            {
                if (generation == _generation)
                    _scroll.Content = new TextBlock { Text = "Preview unavailable. Choose Edit to see the source.", Margin = new Thickness(16), TextWrapping = TextWrapping.Wrap };
            }
        }

        private Control Render(Block block)
        {
            _remaining--;
            if (block is ThematicBreakBlock)
                return new Border { Height = 1, Background = StudioTheme.Brush("#334C65") };

            if (block is Table table)
                return RenderTable(table);

            if (block is ContainerBlock group)
            {
                var stack = new StackPanel { Spacing = 6 };
                int number = 1;
                if (block is ListBlock list && int.TryParse(list.OrderedStart, out var first))
                    number = first;

                foreach (var child in group)
                {
                    if (_remaining <= 0)
                        break;
                    var item = Render(child);
                    if (block is ListBlock bullets)
                    {
                        var marker = bullets.IsOrdered
                            ? number++ + "."
                            : "•";

                        var row = new DockPanel();
                        row.Children.Add(new TextBlock { Text = marker, MinWidth = 22, FontSize = 14, Foreground = Brushes.LightSteelBlue });
                        row.Children.Add(item);
                        item = row;
                    }
                    stack.Children.Add(item);
                }
                if (block is QuoteBlock)
                    return new Border
                    {
                        BorderBrush = StudioTheme.Brush("#4BA4B8"), BorderThickness = new Thickness(3, 0, 0, 0),
                        Padding = new Thickness(12, 2), Child = stack
                    };

                return stack;
            }

            var text = new SelectableTextBlock { FontSize = 14, TextWrapping = TextWrapping.Wrap };
            if (block is HeadingBlock heading)
            {
                text.FontSize = Math.Max(15, 29 - heading.Level * 3);
                text.FontWeight = FontWeight.SemiBold;
                text.Margin = new Thickness(0, 4, 0, 0);
            }
            if (block is CodeBlock code)
            {
                text.FontFamily = new FontFamily("Consolas");
                text.Text = code.Lines.ToString();
                return new Border
                {
                    Child = text, Padding = new Thickness(12), CornerRadius = new CornerRadius(6),
                    Background = StudioTheme.Brush("#16283B")
                };
            }
            if (block is LeafBlock leaf)
            {
                if (leaf.Inline != null)
                    Append(leaf.Inline, text.Inlines!);
                else
                    text.Text = leaf.Lines.ToString();
            }

            return text;
        }

        private void Append(ContainerInline parent, InlineCollection target)
        {
            foreach (var node in parent)
            {
                if (--_remaining <= 0)
                    return;

                switch (node)
                {
                    case LiteralInline literal:
                        target.Add(new Run(literal.Content.ToString()));
                        break;
                    case LineBreakInline line:
                        target.Add(new Run(line.IsHard
                            ? "\n"
                            : " "));
                        break;
                    case CodeInline code:
                        target.Add(new Run(code.Content) { FontFamily = new FontFamily("Consolas"), Foreground = Brushes.LightSkyBlue });
                        break;
                    case HtmlEntityInline entity:
                        target.Add(new Run(entity.Transcoded.ToString()));
                        break;
                    case AutolinkInline link:
                        target.Add(new Run(link.Url));
                        break;
                    case ContainerInline nested:
                        var span = new Span();
                        if (nested is EmphasisInline emphasis)
                        {
                            if (emphasis.DelimiterChar == '~')
                                span.TextDecorations = TextDecorations.Strikethrough;
                            else if (emphasis.DelimiterCount == 2)
                                span.FontWeight = FontWeight.Bold;
                            else
                                span.FontStyle = FontStyle.Italic;
                        }
                        if (nested is LinkInline reference)
                        {
                            span.Foreground = Brushes.LightSkyBlue;
                            if (reference.IsImage)
                                span.Inlines.Add(new Run("Image · "));
                        }
                        Append(nested, span.Inlines);
                        target.Add(span);
                        break;
                }
            }
        }

        private Control RenderTable(Table table)
        {
            var grid = new Grid();
            foreach (TableRow row in table)
            {
                if (_remaining <= 0)
                    break;
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                int column = 0;
                foreach (TableCell cell in row)
                {
                    if (_remaining <= 0)
                        break;
                    if (column == grid.ColumnDefinitions.Count)
                        grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));

                    var box = new Border
                    {
                        Child = Render(cell), Padding = new Thickness(8),
                        BorderBrush = StudioTheme.Brush("#334C65"), BorderThickness = new Thickness(0, 0, 0, 1)
                    };

                    if (row.IsHeader)
                        box.Background = StudioTheme.Brush("#16283B");
                    Grid.SetColumn(box, column++);
                    Grid.SetRow(box, grid.RowDefinitions.Count - 1);
                    grid.Children.Add(box);
                }
            }

            return grid;
        }
    }
}
