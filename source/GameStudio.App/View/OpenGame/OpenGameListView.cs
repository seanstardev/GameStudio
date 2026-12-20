using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace GameStudio.App
{
    /// <summary>Presents available games and their selection state in the open-game chooser.</summary>
    internal sealed class OpenGameListView : Grid
    {
        private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSalmon };
        public event Func<string, Task>? OpenRequestedEvt;
        public event Action<bool>? BusyChangedEvt;

        public OpenGameListView(IReadOnlyList<ProjectInfoDto> projects,
            IReadOnlyDictionary<string, Bitmap> previews, IReadOnlyList<string> openNames)
        {
            ArgumentNullException.ThrowIfNull(projects);
            ArgumentNullException.ThrowIfNull(previews);
            ArgumentNullException.ThrowIfNull(openNames);
            base.RowDefinitions = new RowDefinitions("Auto,*,Auto");
            base.RowSpacing = 12;
            var filter = new TextBox { Watermark = "Find a game…" };
            var items = new StackPanel { Spacing = 10 };
            var scroll = new ThinScrollView(items, Orientation.Vertical);
            AutomationProperties.SetAutomationId(filter, "NativeOpenGameFilter");
            AutomationProperties.SetAutomationId(this, "OpenGameList");
            base.Children.Add(filter);
            Grid.SetRow(scroll, 1);
            base.Children.Add(scroll);
            Grid.SetRow(_error, 2);
            base.Children.Add(_error);
            filter.TextChanged += (_, _) => Refresh();
            Refresh();

            void Refresh()
            {
                items.Children.Clear();
                foreach (var project in projects.Where(project => project.Name.Contains(filter.Text
                    ?? "", StringComparison.OrdinalIgnoreCase)))
                {
                    previews.TryGetValue(project.Name, out var preview);

                    var button = new OpenGameItemView(project, preview,
                        openNames.Contains(project.Name, StringComparer.OrdinalIgnoreCase));

                    button.Click += async (_, _) =>
                    {
                        if (OpenRequestedEvt == null)
                            return;

                        base.IsEnabled = false;
                        BusyChangedEvt?.Invoke(true);
                        _error.Text = "";

                        try
                        {
                            await OpenRequestedEvt(project.Name);
                        }
                        catch (Exception error)
                        {
                            _error.Text = error.Message;
                        }
                        finally
                        {
                            base.IsEnabled = true;
                            BusyChangedEvt?.Invoke(false);
                        }
                    };

                    items.Children.Add(button);
                }
                if (items.Children.Count == 0)
                    items.Children.Add(new TextBlock { Text = "No matching games.", Foreground = StudioTheme.Brush("#9AB1CC") });
            }
        }
    }
}
