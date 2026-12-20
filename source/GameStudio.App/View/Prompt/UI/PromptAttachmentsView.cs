using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Displays the current attachments and keeps missing items visible so the user can remove them.</summary>
    internal sealed class PromptAttachmentsView : Border
    {
        private readonly PromptDraftModel _draft;
        private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal, Spacing = 13, VerticalAlignment = VerticalAlignment.Top };
        private readonly Dictionary<PromptAttachmentDto, (Grid Tile, CardArrivalAnimation Animation)> _tiles = new();
        private readonly ThinScrollView _scroll;
        private readonly bool _editable;
        private readonly Border? _divider;

        public PromptAttachmentsView(PromptDraftModel draft, PromptEntryDto? summary = null)
        {
            _draft = draft
                ?? throw new ArgumentNullException(nameof(draft));

            _editable = summary == null;
            _scroll = new ThinScrollView(_row);
            base.Height = 80;
            if (_editable)
            {
                base.Margin = new Thickness(ComposerLayoutStyle.AttachmentInset, 0);
                base.Height = 74;
                // The divider passes behind the tiles just below their remove buttons.
                var layers = new Grid();

                _divider = new Border
                {
                    Height = 1, Margin = new Thickness(0, 25, 0, 0), VerticalAlignment = VerticalAlignment.Top,
                    Background = StudioTheme.Brush("#36526A"), IsHitTestVisible = false
                };

                layers.Children.Add(_divider);
                layers.Children.Add(_scroll);
                base.Child = layers;

                draft.ChangedEvt += () =>
                {
                    var previous = _tiles.Count;
                    Render(draft.Items);
                    if (_tiles.Count > previous && previous > 0)
                    {
                        var last = _row.Children.Last();
                        Dispatcher.UIThread.Post(() => last.BringIntoView(), DispatcherPriority.Loaded);
                    }
                };

                draft.ArtworkChangedEvt += () => Render(draft.Items);
                draft.AttentionEvt += Attention;
            }
            else
                base.Child = _scroll;

            Render(summary?.DraftItems
                ?? draft.Items);
        }

        private void Render(IEnumerable<PromptAttachmentDto> items)
        {
            foreach (var pair in _tiles.Values)
                pair.Animation.Dispose();
            _tiles.Clear();
            _row.Children.Clear();
            foreach (var item in items)
            {
                var height = _editable
                    ? 52
                    : 58;

                var tile = new Grid { Width = 102, Height = height };
                _row.Children.Add(tile);

                var face = new Border
                {
                    CornerRadius = new CornerRadius(7), ClipToBounds = true,
                    Background = StudioTheme.Brush("#18283B"), BorderBrush = StudioTheme.Brush("#45627F"),
                    BorderThickness = new Thickness(1)
                };

                tile.Children.Add(face);
                StudioDropdownView.SetPreviewTip(tile, _draft.Find(item)?.Name
                    ?? item.Name);
                ShowItem(item, tile, face);
                if (_editable == false)
                    continue;

                var remove = StudioIcons.CloseButton(Brushes.White, 18, 14);
                remove.Margin = new Thickness(0, -6, -6, 0);
                remove.HorizontalAlignment = HorizontalAlignment.Right;
                remove.VerticalAlignment = VerticalAlignment.Top;
                var caption = "Remove " + item.Name;
                Avalonia.Automation.AutomationProperties.SetName(remove, caption);
                StudioDropdownView.SetPreviewTip(remove, caption);
                remove.Click += (_, _) => _draft.Replace(_draft.Items.Where(other => other != item));
                tile.Children.Add(remove);
                var arrival = new CardArrivalAnimation(tile);
                arrival.SetActive(true);
                _tiles[item] = (tile, arrival);
            }

            base.IsVisible = _row.Children.Count != 0;
            _row.Margin = new Thickness(5, 8, 6, 4);
        }

        public void SetDivider(bool visible)
        {
            if (_divider != null)
                _divider.IsVisible = visible;
        }

        private void Attention(PromptAttachmentDto[] items, bool missing)
        {
            var first = true;
            foreach (var item in items)
            {
                if (_tiles.TryGetValue(item, out var pair) == false)
                    continue;

                if (missing && pair.Tile.Children[0] is Border missingFace)
                    Missing(pair.Tile, missingFace, item);
                if (first)
                    Dispatcher.UIThread.Post(() => pair.Tile.BringIntoView(), DispatcherPriority.Loaded);
                first = false;
                pair.Animation.Play();
                if (pair.Tile.Children[0] is Border { Child: Panel panel }
                    && panel.Children.LastOrDefault() is Avalonia.Controls.Shapes.Rectangle outline)
                {
                    outline.Stroke = Brushes.LightYellow;
                    DispatcherTimer.RunOnce(() => outline.Stroke = Brush.Parse("#FFBA55"), TimeSpan.FromMilliseconds(550));
                }
            }
        }

        private void ShowItem(PromptAttachmentDto item, Grid tile, Border face)
        {
            if (item.Kind == "Resource" && _draft.Find(item) is { } resource)
            {
                StudioDropdownView.SetPreviewTip(tile, resource.Name);
                face.Child = new ResourceThumbnailView(resource, width: 100, fallback: FileFallback(resource));
                tile.Children.Add(new Border
                {
                    Width = 32, Height = 28, Margin = new Thickness(-3, 0, 0, -3),
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
                    Background = StudioTheme.Brush("#0D1725"), BorderBrush = StudioTheme.Brush("#55718A"),
                    BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4, 10, 4, 6),
                    Child = StudioIcons.Create(StudioIcons.ResourceTiles, PromptRequestStyle.ResourceBrush, 20)
                });
                return;
            }
            if (item.Kind == "Snap" && _draft.Snapshots?.Invoke() is { } store)
            {
                var image = new SnapshotImageView(item.Id, store);

                image.LoadedEvt += error =>
                {
                    if (error != null)
                        Missing(tile, face, item);
                };

                face.Child = image;
                return;
            }
            if (item.Kind is "Resource" or "Snap")
            {
                Missing(tile, face, item);
                return;
            }

            var change = item.Kind == "Change";
            if (change)
            {
                face.Background = Brush.Parse("#123B2E");
                face.BorderBrush = Brush.Parse("#2B8663");
            }

            face.Child = Caption(item.Name, change
                ? StudioIcons.Joystick
                : StudioIcons.Terminal,
                change
                    ? Brush.Parse("#8CE2B6")
                    : Brushes.White);
        }

        private static Control FileFallback(ResourceBundleDto bundle)
        {
            var file = bundle.Files.FirstOrDefault();

            var name = file?.Name
                ?? bundle.Name;

            var panel = new Panel();
            var icon = StudioIcons.Create(ResourceThumbnailView.FallbackIcon(file?.MediaType, name), StudioTheme.Brush("#AFC3DA"), 44);
            icon.Opacity = 0.23;
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            icon.VerticalAlignment = VerticalAlignment.Center;
            panel.Children.Add(icon);

            // Reserve the suffix before trimming the filename above the resource badge.
            var title = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(6, 4, 9, 0),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
            };

            var extension = Path.GetExtension(name);

            var stem = new TextBlock
            {
                Text = name[..(name.Length - extension.Length)], FontSize = 11, FontWeight = FontWeight.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap
            };

            var suffix = new TextBlock
            {
                Text = extension, FontSize = 11, FontWeight = FontWeight.SemiBold, MaxWidth = 40,
                TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap
            };

            Grid.SetColumn(suffix, 1);
            title.Children.Add(stem);
            title.Children.Add(suffix);
            panel.Children.Add(title);
            return panel;
        }

        private static Control Caption(string text, string icon, IBrush colour)
        {
            var panel = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            var symbol = StudioIcons.Create(icon, colour, 20);
            symbol.HorizontalAlignment = HorizontalAlignment.Center;
            panel.Children.Add(symbol);
            panel.Children.Add(new TextBlock { Text = text, Foreground = colour, FontSize = 11 });
            return panel;
        }

        private static void Missing(Grid tile, Border face, PromptAttachmentDto item)
        {
            StudioDropdownView.SetPreviewTip(tile, "Missing attachment. Remove it or attach a replacement. " + item.Name);
            face.Background = Brush.Parse("#332819");
            face.BorderThickness = new Thickness(0);
            var panel = new Panel();
            panel.Children.Add(Caption("Missing", item.Kind == "Snap"
                ? StudioIcons.Camera
                : StudioIcons.ResourceTiles, Brush.Parse("#FFCB74")));
            panel.Children.Add(new Avalonia.Controls.Shapes.Rectangle
            {
                RadiusX = 7, RadiusY = 7, Stroke = Brush.Parse("#FFBA55"), StrokeThickness = 1.5,
                StrokeDashArray = new Avalonia.Collections.AvaloniaList<double> { 3, 2 }
            });
            face.Child = panel;
        }
    }
}
