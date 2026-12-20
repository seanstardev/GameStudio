using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace GameStudio.App
{
    internal sealed class StudioTabHeaderView : Border
    {
        public const double CornerSize = 8;

        private readonly DispatcherTimer _attention = StudioAttentionStyle.CreateTimer();
        private bool _selected;
        private bool _unread;
        private bool _fault;
        private bool _bright;
        private bool _active = true;

        public StudioTabHeaderView(Grid body, bool selected)
        {
            ArgumentNullException.ThrowIfNull(body);
            body.Height = 30;
            base.Child = body;
            base.CornerRadius = new CornerRadius(CornerSize, CornerSize, 0, 0);

            _attention.Tick += (_, _) =>
            {
                _bright = _bright == false;
                Paint();
            };

            base.DetachedFromVisualTree += (_, _) => _attention.Stop();

            base.AttachedToVisualTree += (_, _) =>
            {
                if (_unread && _active)
                    _attention.Start();
            };

            SetSelected(selected);
        }

        public void SetSelected(bool selected)
        {
            _selected = selected;

            base.BorderThickness = selected
                ? new Thickness(1, 1, 1, 0)
                : new Thickness(1);

            base.Margin = selected
                ? new Thickness(0)
                : new Thickness(0, 3, 0, 1);

            Paint();
        }

        public void SetAttention(bool unread, bool fault = false)
        {
            _unread = unread;
            _fault = fault;
            if (unread && _active && this.GetVisualRoot() != null)
                _attention.Start();
            else
                _attention.Stop();
            Paint();
        }

        public void SetActive(bool active)
        {
            _active = active;
            SetAttention(_unread, _fault);
        }

        public static Button SelectButton(Control caption)
        {
            ArgumentNullException.ThrowIfNull(caption);

            var button = new Button
            {
                Content = caption, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Padding = new Thickness(10, 4), HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch
            };

            button.Resources["ButtonBackgroundPointerOver"] = Brushes.Transparent;
            button.Resources["ButtonBackgroundPressed"] = Brushes.Transparent;
            button.Resources["ButtonBorderBrushPointerOver"] = Brushes.Transparent;
            button.Resources["ButtonBorderBrushPressed"] = Brushes.Transparent;

            return button;
        }

        public static IBrush Outline(bool selected)
            => StudioTheme.Brush(selected
                ? "#4AA5CE"
                : "#33465F");

        public static Button ActionButton(string icon, string title, string id, IBrush? brush = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(icon);
            ArgumentException.ThrowIfNullOrWhiteSpace(title);
            ArgumentException.ThrowIfNullOrWhiteSpace(id);

            var colour = brush
                ?? Brushes.LightSteelBlue;

            var button = new Button
            {
                Content = StudioIcons.Create(icon, colour, 15), Width = 28, Height = 30,
                UseLayoutRounding = false,
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0),
                MinWidth = 0, MinHeight = 0, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center
            };

            button.Resources["ButtonBackgroundPointerOver"] = Brushes.Transparent;
            button.Resources["ButtonBackgroundPressed"] = Brushes.Transparent;
            Avalonia.Automation.AutomationProperties.SetName(button, title);
            Avalonia.Automation.AutomationProperties.SetAutomationId(button, id);
            ToolTip.SetTip(button, title);

            return button;
        }

        private void Paint()
        {
            var background = _selected
                ? "#0D1725"
                : "#142235";

            var border = Outline(_selected);

            if (_unread)
            {
                background = _fault
                    ? _bright
                        ? StudioAttentionStyle.FaultBrightBackground
                        : StudioAttentionStyle.FaultDimBackground
                    : _bright
                        ? StudioAttentionStyle.BrightBackground
                        : StudioAttentionStyle.DimBackground;

                border = StudioTheme.Brush(_fault
                    ? StudioAttentionStyle.FaultOutline
                    : StudioAttentionStyle.Outline);
            }
            base.Background = StudioTheme.Brush(background);
            base.BorderBrush = border;
        }
    }
}
