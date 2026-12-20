using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

namespace GameStudio.App
{
    internal sealed class ResourceScopeView : StackPanel
    {
        private readonly Button _game;
        private readonly Button _global;
        public Button Selected { get; }
        public IReadOnlyList<Control> Commands { get; }
        public event Action<bool>? SelectedEvt;

        public ResourceScopeView(bool global)
        {
            base.Spacing = 8;
            _game = Create("Game", StudioIcons.Joystick, false);
            _global = Create("Global", StudioIcons.Globe, true);
            base.Children.Add(_game);
            base.Children.Add(_global);

            Commands = Array.AsReadOnly(new Control[]
            {
                _game,
                _global
            });


            Selected = global
                ? _global
                : _game;

            SetVertical(false);
        }

        public void SetVertical(bool vertical)
        {
            base.Orientation = vertical
                ? Orientation.Horizontal
                : Orientation.Vertical;

            foreach (var button in new[] { _game, _global })
            {
                var selected = ReferenceEquals(button, Selected);

                button.BorderThickness = vertical
                    ? new Thickness(1, 1, 1, 0)
                    : new Thickness(1, 1, 0, 1);

                button.CornerRadius = vertical
                    ? new CornerRadius(8, 8, 0, 0)
                    : new CornerRadius(8, 0, 0, 8);

                button.Width = vertical
                    ? CardPageView.DefaultCommandWidth
                    : double.NaN;

                button.Background = StudioTheme.Brush(selected
                    ? "#0D1725"
                    : "#142235");

                button.BorderBrush = StudioTabHeaderView.Outline(selected);
                button.Resources["ButtonBackgroundPointerOver"] = button.Background;
                button.Resources["ButtonBackgroundPressed"] = button.Background;
                button.Resources["ButtonBorderBrushPointerOver"] = button.BorderBrush;
                button.Resources["ButtonBorderBrushPressed"] = button.BorderBrush;
            }
        }

        private Button Create(string title, string icon, bool global)
        {
            var button = new Button { Content = StudioIcons.Label(title, icon, 15, 5), HorizontalAlignment = HorizontalAlignment.Stretch };
            ActionButtonStyle.Regular(button);
            AutomationProperties.SetAutomationId(button, "ResourceScope-" + title);
            AutomationProperties.SetName(button, title + " resources");
            ToolTip.SetTip(button, title + " resources");
            button.Click += (_, _) => SelectedEvt?.Invoke(global);

            return button;
        }
    }
}
