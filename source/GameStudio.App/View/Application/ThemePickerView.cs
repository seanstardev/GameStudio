using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace GameStudio.App
{
    internal sealed class ThemePickerView : ComboBox
    {
        protected override Type StyleKeyOverride
            => typeof(ComboBox);

        public ThemePickerView()
        {
            base.ItemsSource = StudioTheme.Names;
            base.SelectedIndex = 0;
            base.Width = GameTabsView.ActionWidth;
            base.Height = 32;
            base.Padding = new Thickness(8, 4);
            base.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            base.VerticalAlignment = VerticalAlignment.Center;
            base.Focusable = false;
            base.SelectionBoxItemTemplate = new FuncDataTemplate<string>((name, _) => CreateSelection(name));
            AutomationProperties.SetName(this, "Studio theme");
            ToolTip.SetTip(this, "Studio colour theme");

            base.Styles.Add(new Style(selector => selector.OfType<ComboBox>().Template().OfType<ContentControl>().Name("ContentPresenter"))
            {
                Setters = { new Setter(Grid.ColumnSpanProperty, 2) }
            });

            base.Styles.Add(new Style(selector => selector.OfType<ComboBoxItem>())
            {
                Setters = { new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Center) }
            });

            base.AddHandler(InputElement.KeyDownEvent, (_, args) =>
            {
                if (base.IsDropDownOpen == false && args.Key is Key.Up or Key.Down)
                    args.Handled = true;
            }, RoutingStrategies.Tunnel);
        }

        private static Control CreateSelection(string? name)
        {
            // Matching edge slots balance the leading theme icon against the template's arrow.
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("16,*,16"), UseLayoutRounding = false };
            var icon = StudioIcons.Create(StudioIcons.Theme, Brushes.LightGray, 14);
            icon.IsHitTestVisible = false;
            AutomationProperties.SetAutomationId(icon, "ThemePickerIcon");
            row.Children.Add(icon);

            var caption = new StudioCaptionView
            {
                Text = name, TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };

            AutomationProperties.SetAutomationId(caption, "ThemePickerCaption");
            Grid.SetColumn(caption, 1);
            row.Children.Add(caption);

            return row;
        }
    }
}
