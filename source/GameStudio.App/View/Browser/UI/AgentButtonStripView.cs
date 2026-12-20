using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;

namespace GameStudio.App
{
    // The scroll extent contains all agents; only one or two complete rows are visible.
    internal sealed class AgentButtonStripView : Grid
    {
        private Control? _selected;
        private bool _revealQueued;

        public WrapPanel Buttons { get; } = new()
        {
            Orientation = Orientation.Horizontal, ItemsAlignment = WrapPanelItemsAlignment.Center,
            ItemSpacing = 6, LineSpacing = 6
        };

        public ThinScrollView Scroller { get; }

        public AgentButtonStripView()
        {
            Scroller = new ThinScrollView(Buttons, Orientation.Vertical);
            base.Children.Add(Scroller);
            base.SizeChanged += (_, _) => RevealSelection();

            Scroller.Viewer.PropertyChanged += (_, args) =>
            {
                if (args.Property == ScrollViewer.ViewportProperty)
                    RevealSelection();
            };
        }

        internal static Button CreateButton(AgentDefinitionDto agent, ProviderFaviconView favicon, BusyIndicatorView indicator, SleepIndicatorView sleeping)
        {
            ArgumentNullException.ThrowIfNull(agent);
            ArgumentNullException.ThrowIfNull(favicon);
            ArgumentNullException.ThrowIfNull(indicator);
            ArgumentNullException.ThrowIfNull(sleeping);
            var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center };
            label.Children.Add(favicon);
            label.Children.Add(new StudioCaptionView { Text = agent.Name, VerticalAlignment = VerticalAlignment.Center });
            label.Children.Add(new AgentResourceMarkerView(agent));

            label.Children.Add(indicator);
            label.Children.Add(sleeping);

            return new Button
            {
                Content = label, CornerRadius = new CornerRadius(9), Padding = new Thickness(12, 7),
                BorderThickness = new Thickness(1), FontSize = 12, Margin = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
            };
        }

        // Null represents a catalog with no selected/enabled agent.
        public void Select(Control? selected)
        {
            _selected = selected;
            RevealSelection();
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var rowHeight = 0d;
            foreach (var button in Buttons.Children)
            {
                button.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                rowHeight = Math.Max(rowHeight, button.DesiredSize.Height);
            }

            Scroller.MaxHeight = rowHeight * 2 + Buttons.LineSpacing;

            return base.MeasureOverride(availableSize);
        }

        private void RevealSelection()
        {
            if (_revealQueued)
                return;

            _revealQueued = true;
            Dispatcher.UIThread.Post(() =>
            {
                _revealQueued = false;
                if (_selected?.IsVisible == true && Buttons.Children.Contains(_selected))
                    _selected.BringIntoView();
            }, DispatcherPriority.Loaded);
        }
    }
}
