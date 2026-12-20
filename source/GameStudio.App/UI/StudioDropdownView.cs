using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace GameStudio.App
{
    internal sealed class StudioDropdownView : Button
    {
        protected override Type StyleKeyOverride
            => typeof(Button);

        private readonly Popup _popup;
        private readonly double _menuWidth;
        private TopLevel? _inputRoot;
        private readonly Control? _icon;
        private readonly BusyIndicatorView _spinner = new(Brush.Parse(BusyIndicatorView.Accent), 16);
        public bool IsMenuOpen
            => _popup.IsOpen;

        public static void SetPreviewTip(Control target, string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                ToolTip.SetTip(target, null);
                return;
            }

            var preview = text.Length > 200
                ? text[..200].TrimEnd() + "..."
                : text;

            ToolTip.SetTip(target, new TextBlock
            {
                Text = string.Join(" ", preview.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)),
                MaxWidth = 340, MaxLines = 4,
                TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis
            });
        }

        public StudioDropdownView(string label, Control menu, double menuWidth, string? icon = null, bool upward = false)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(label);
            ArgumentNullException.ThrowIfNull(menu);
            _menuWidth = menuWidth;

            if (icon == null && upward == false)
                base.Content = StudioIcons.Dropdown(label);
            else
            {
                var slot = new Grid { Width = 15, Height = 15 };
                if (icon == null)
                {
                    _icon = UpArrow();
                    base.Content = slot;
                }
                else
                {
                    var row = StudioIcons.Label(label, icon);
                    _icon = row.Children[0];
                    row.Children.RemoveAt(0);
                    row.Children.Insert(0, slot);
                    if (upward)
                        row.Children.Add(UpArrow());
                    base.Content = row;
                }

                slot.Children.Add(_icon);
                slot.Children.Add(_spinner);
            }

            base.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            base.Padding = new Thickness(12, 7);
            base.VerticalContentAlignment = VerticalAlignment.Center;

            // Fluent's pressed scale moves captions on wide dropdown buttons.
            base.RenderTransform = new ScaleTransform(1, 1);
            base.Transitions = new Avalonia.Animation.Transitions();

            _popup = new Popup
            {
                PlacementTarget = this,
                Placement = PlacementMode.TopEdgeAlignedLeft,
                VerticalOffset = -6,
                IsLightDismissEnabled = true,
                OverlayDismissEventPassThrough = true,
                Child = new Border
                {
                    Background = StudioTheme.Brush("#142033"),
                    BorderBrush = StudioTheme.Brush("#3A506A"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(12),
                    Child = menu
                }
            };

            _popup.Opened += (_, _) =>
            {
                if (upward)
                    base.Classes.Add("uploadMenuOpen");
                _inputRoot = TopLevel.GetTopLevel(this);
                _inputRoot?.AddHandler(InputElement.PointerPressedEvent, OutsidePressed, RoutingStrategies.Tunnel, true);
            };

            _popup.Closed += (_, _) =>
            {
                base.Classes.Remove("uploadMenuOpen");
                _inputRoot?.RemoveHandler(InputElement.PointerPressedEvent, OutsidePressed);
                _inputRoot = null;
                _popup.OverlayInputPassThroughElement = null;
            };

            // Logical ownership keeps the popup styled and disposed with its button.
            LogicalChildren.Add(_popup);

            base.DetachedFromVisualTree += (_, _) =>
            {
                SetPending(false);
                CloseMenu();
            };
        }

        private static Control UpArrow()
        {
            var arrow = StudioIcons.Create(StudioIcons.Chevron, StudioTheme.Brush("#AFC3DA"), 14);
            arrow.RenderTransform = new RotateTransform(180);

            return arrow;
        }

        private void OutsidePressed(object? sender, PointerPressedEventArgs args)
        {
            if (args.Source is Control source
                && (ReferenceEquals(source, this) || this.IsVisualAncestorOf(source)
                    || source.GetLogicalAncestors().Contains(_popup)))
                return;

            CloseMenu();
        }

        public void SetPending(bool pending)
        {
            if (_icon == null)
                return;

            _icon.IsVisible = pending == false;
            _spinner.SetActive(pending);
        }

        public void OpenMenu()
        {
            // Popups have their own visual root; retain the Studio owner's font.
            _popup.Child?.SetCurrentValue(TextElement.FontFamilyProperty, base.FontFamily);

            var available = TopLevel.GetTopLevel(this)?.ClientSize.Width
                ?? _menuWidth + 24;

            _popup.Width = Math.Max(220, Math.Min(_menuWidth, available - 24));
            _popup.OverlayInputPassThroughElement = TopLevel.GetTopLevel(this);
            _popup.IsOpen = true;
        }

        public void CloseMenu()
            => _popup.IsOpen = false;
    }
}
