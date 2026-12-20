using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using GameStudio.Engine;

namespace GameStudio.App
{
    internal static class HistoryDetailsView
    {
        internal static StackPanel PatchFormatLabel()
        {
            var label = StudioIcons.Label("Patch format", StudioIcons.FileDiff, 17, 6);
            var caption = (StudioCaptionView)label.Children[1];
            caption.FontSize = 12;
            caption.Foreground = Brushes.LightSteelBlue;
            return label;
        }

        public static async Task ShowAsync(Control source, HistoryPreviewDto detail, ReadOnlyDetailsView? preparing = null)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(detail);

            using var owned = preparing == null
                ? ReadOnlyDetailsView.Begin(source, "Update details", "HistoryDetails")
                : null;

            var overlay = preparing
                ?? owned;

            if (overlay == null)
                return;

            overlay.TitleIcon = HistoryKindStyle.Icon(detail.Entry.Kind);

            if (owned != null)
                await overlay.WaitForLoadingAsync();

            var files = await Task.Run(() => PatchPreviewReader.Parse(detail.SourceText));

            if (overlay.IsClosed)
                return;
            var entry = detail.Entry;
            var table = ActivityDetailsView.CreateTable("HistoryMetadata");
            table.ColumnDefinitions[0].Width = new GridLength(128);
            ActivityDetailsView.AddField(table, "Summary", entry.Summary);
            ActivityDetailsView.AddField(table, "State", entry.State.ToString());
            ActivityDetailsView.AddField(table, "Kind", HistoryKindStyle.Title(entry.Kind));
            ActivityDetailsView.AddField(table, PatchFormatLabel(), entry.SourceFormat switch
            {
                "aider" => "Aider SEARCH/REPLACE",
                "aider-explicit" => "Aider Explicit",
                "v4a" => "Codex V4A",
                "none" => "Native authored update",
                _ => "Unknown (historical)"
            });

            ActivityDetailsView.AddField(table, "Captured", entry.CapturedAt.ToLocalTime().ToString("g"));
            if (entry.UndoneAt is { } undone)
                ActivityDetailsView.AddField(table, "Undone", undone.ToLocalTime().ToString("g"));
            if (entry.RedoneAt is { } redone)
                ActivityDetailsView.AddField(table, "Redone", redone.ToLocalTime().ToString("g"));
            ActivityDetailsView.AddField(table, "Identifier", entry.DiffId);
            table.Children.OfType<SelectableTextBlock>().Last().FontSize = 10;
            var body = new Grid { RowDefinitions = new RowDefinitions("2*,*,Auto"), RowSpacing = 16 };
            var metadata = new StackPanel { Spacing = 12 };
            if (entry.Agent != null)
                overlay.SetTitleBadge(HistoryAgentLogoView.Pill(entry.Agent));

            metadata.Children.Add(new Border
            {
                MinHeight = ActionButtonStyle.RegularHeight,
                Child = new TextBlock
                {
                    Text = "Captured details. Your Undo/Redo selection stays unchanged.",
                    VerticalAlignment = VerticalAlignment.Center, FontSize = 12,
                    TextWrapping = TextWrapping.Wrap, Foreground = Avalonia.Media.Brushes.LightSlateGray
                }
            });
            metadata.Children.Add(ActivityDetailsView.TableFrame(table));
            var details = new ThinScrollView(metadata, Orientation.Vertical);
            AutomationProperties.SetAutomationId(details.Viewer, "HistoryMetadataScroll");
            body.Children.Add(details);

            var code = new PatchCodeView(files);

            ((ListBox)code.FileIndex).ItemTemplate = new FuncDataTemplate<PatchFileDto>((file, _) =>
            {
                var operation = entry.Operations.FirstOrDefault(item => item.Path == file?.Path);
                var reference = new StackPanel { Spacing = 4 };
                reference.Children.Add(new TextBlock
                {
                    Text = operation == null
                        ? file?.Path
                        : operation.Operation.ToUpperInvariant() + " · " + operation.Path,
                    Foreground = StudioTheme.Brush("#87CEFA"), TextWrapping = TextWrapping.Wrap, FontSize = 13
                });

                if (operation != null)
                    reference.Children.Add(new TextBlock { Text = operation.Description, TextWrapping = TextWrapping.Wrap, FontSize = 12 });

                return reference;
            });

            if (code.FileIndex.IsVisible == false)
                body.RowDefinitions[1].Height = GridLength.Auto;
            Grid.SetRow(code.FileIndex, 1);
            body.Children.Add(code.FileIndex);

            var copy = new Button { Content = StudioIcons.Label("Copy patch", StudioIcons.Copy), HorizontalAlignment = HorizontalAlignment.Right };

            AutomationProperties.SetAutomationId(copy, "HistoryCopyPatch");
            ActionButtonStyle.Regular(copy);

            copy.Click += async (_, _) =>
            {
                if (TopLevel.GetTopLevel(source)?.Clipboard is { } clipboard)
                    await clipboard.SetTextAsync(detail.SourceText);
            };

            Grid.SetRow(copy, 2);
            body.Children.Add(copy);

            overlay.FooterContent = DialogLayout.Information(overlay.Dispose);
            await overlay.PresentAsync(string.Empty, body, code, scrollInformation: false);

            await overlay.Completion;
        }
    }
}
