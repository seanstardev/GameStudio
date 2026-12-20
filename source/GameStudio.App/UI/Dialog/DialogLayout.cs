using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace GameStudio.App
{
    internal static class DialogLayout
    {
        public const int Gap = 8;
        public const int MinimumActionWidth = 92;
        public const int SectionGap = 16;
        public const int DecisionWidth = 680;

        public static Grid Header(Control title, Button close)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 16 };
            row.Children.Add(title);
            Grid.SetColumn(close, 1);
            row.Children.Add(close);

            return row;
        }

        public static Border Divider()
            => new() { Height = 1, Background = StudioTheme.Brush("#334C65") };

        public static Grid Decision(Button back, Button confirm, Button? alternate = null)
        {
            back.IsDefault = true;
            ActionButtonStyle.Neutral(back);
            var row = Pair(back, confirm, "Decision");
            if (alternate != null)
            {
                Stretch(alternate);
                Grid.SetColumn(alternate, 1);
                row.Children.Add(alternate);
            }

            return row;
        }

        public static Grid Editor(Button cancel, Button save)
            => Pair(cancel, save, "Editor");

        public static Grid Selection(Button back, Button accept)
            => Pair(back, accept, "Selection");

        private static Grid Pair(Button secondary, Button primary, string kind)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = Gap };
            AutomationProperties.SetAutomationId(row, "DialogActions-" + kind);
            Stretch(secondary);
            Stretch(primary);
            row.Children.Add(secondary);
            Grid.SetColumn(primary, 1);
            row.Children.Add(primary);

            return row;
        }

        private static void Stretch(Button button)
        {
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.Height = ActionButtonStyle.RegularHeight;
        }

        public static Button Cancel(Action cancel)
        {
            var button = new Button { Content = StudioIcons.Label("Cancel", StudioIcons.Clear) };
            ActionButtonStyle.Neutral(button);
            button.Click += (_, _) => cancel();

            return button;
        }

        public static Grid Management(Control? secondary, params Button[] primary)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = Gap };
            AutomationProperties.SetAutomationId(row, "DialogActions-Management");
            if (secondary is Button left)
            {
                left.HorizontalAlignment = HorizontalAlignment.Left;
                left.MinWidth = Math.Max(MinimumActionWidth, left.MinWidth);
            }
            if (secondary != null)
                row.Children.Add(secondary);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Gap };
            foreach (var button in primary)
            {
                button.MinWidth = Math.Max(MinimumActionWidth, button.MinWidth);
                actions.Children.Add(button);
            }

            Grid.SetColumn(actions, 1);
            row.Children.Add(actions);

            return row;
        }

        public static Grid Information(Action dismiss)
        {
            var close = new Button { Content = StudioIcons.Label("Close", StudioIcons.Clear) };
            ActionButtonStyle.Neutral(close);
            close.Click += (_, _) => dismiss();

            return Management(null, close);
        }
    }
}
