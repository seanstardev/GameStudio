using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class ComposerSpacingChecks
    {
        public static void Run()
        {
            var folder = Path.Combine(AppContext.BaseDirectory, "spacing-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(folder);
            Directory.CreateDirectory(folder);
            var agentType = Assembly.Load("GameStudio.App").GetType("GameStudio.App.AgentDefinitionDto")!;
            var catalog = Program.Create("AgentCatalogDto", Array.CreateInstance(agentType, 0), Array.Empty<string>());
            var store = Program.Create("AgentCatalogStore", Path.Combine(folder, "Workspace"));
            store.GetType().GetMethod("Save")!.Invoke(store, new[] { catalog });
            var posting = (Border)Program.Create("PostingBarView", Program.Create("SourceContextView"), new ToggleButton { IsChecked = true });
            var providers = (Grid)Program.Create("AiBrowserTabsView", posting, store, Program.Create("AppSettings", Path.Combine(folder, "Workspace")));
            var input = new TextBox { Text = "Retained shared instruction", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
            var history = Program.Create("PromptHistoryView", input);
            var workspace = (Control)Program.Create("PromptWorkspaceView", input, history);
            providers.GetType().GetMethod("SetPromptWorkspace")!.Invoke(providers, new object[] { workspace });
            posting.GetType().GetMethod("AttachWorkspace")!.Invoke(posting, new object[] { workspace });
            var activityMode = Assembly.Load("GameStudio.App").GetType("GameStudio.App.ActivityPresentationEnum")!;
            var activities = (Control)Program.Create("ActivitiesView", Enum.Parse(activityMode, "Board"));
            var panels = (Control)Program.Create("ProjectPanelsView", activities, Program.Create("HistoryView"));
            var layoutType = Assembly.Load("GameStudio.App").GetType("GameStudio.App.ComposerLayoutStyle")!;
            var rows = (RowDefinitions)layoutType.GetMethod("CreateRows")!.Invoke(null, new object[] { false })!;
            var right = new Grid { RowDefinitions = rows };
            right.Children.Add(new Border { Background = new SolidColorBrush(Color.Parse("#101C2C")), Child = new TextBlock { Text = "Game view", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
            var divider = (Control)Program.Create("StudioSplitterView", GridResizeDirection.Rows);
            Grid.SetRow(divider, 1);
            right.Children.Add(divider);
            Grid.SetRow(panels, 2);
            right.Children.Add(panels);
            var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,14,*"), Background = new SolidColorBrush(Color.Parse("#0B121D")) };
            columns.Children.Add(providers);
            Grid.SetColumn(right, 2);
            columns.Children.Add(right);
            var window = new Window { Content = columns, Width = 1600, Height = 850, Position = new PixelPoint(-3000, 30), ShowActivated = false };
            window.Show();
            Program.Pump(Task.Delay(100));
            providers.GetType().GetMethod("BindComposerHeight")!.Invoke(providers, new object[] { rows[2] });
            Program.Pump(Task.Delay(100));

            try
            {
                var composer = (Control)Program.Field(providers, "_composer");
                Require(rows[2].Height.IsAbsolute && Math.Abs(composer.Bounds.Height - 268) <= 1,
                    "Both lower areas use the shared 28-percent default with its 268-DIP floor");
                Aligned();
                CheckLayout("Classic", 68, 46);
                Capture("composer-default.png");
                providers.RowDefinitions[3].SetCurrentValue(RowDefinition.HeightProperty, new GridLength(320));
                Program.Pump(Task.Delay(100));
                Require(Math.Abs(rows[2].Height.Value - 320) < 1, "Changing the left splitter height updates the right area");
                Aligned();
                CheckLayout("Classic", 68, 46);
                Capture("composer-expanded.png");
                rows[2].SetCurrentValue(RowDefinition.HeightProperty, new GridLength(280));
                Program.Pump(Task.Delay(100));
                Require(Math.Abs(providers.RowDefinitions[3].Height.Value - 280) < 1,
                    "Changing the right splitter height updates the left area");
                Aligned();
                providers.GetType().GetMethod("BindComposerHeight")!.Invoke(providers, new object[] { rows[2] });
                Require(rows[2].Height.Value == 280, "Rebinding preserves a user-selected pixel height rather than resetting the default");
                rows[2].SetCurrentValue(RowDefinition.HeightProperty, new GridLength(240));
                window.Width = 1100;
                Program.Pump(Task.Delay(100));
                Require(providers.RowDefinitions[3].MinHeight == rows[2].MinHeight,
                    "Wrapped upload controls propagate their minimum height to both lower areas");
                Aligned();
                Require(input.Text == "Retained shared instruction", "Resizing preserves the shared prompt draft");
                Capture("composer-compact.png");
                var layout = workspace.GetType().GetMethod("SetLayout")!;

                foreach (var mode in new[] { "Integrated", "Sidebar", "Classic" })
                {
                    layout.Invoke(workspace, new[] { Enum.Parse(layout.GetParameters()[0].ParameterType, mode) });
                    window.UpdateLayout();
                    Aligned();
                    if (mode == "Classic")
                        CheckLayout(mode, 68, 46);
                    else
                        CheckLayout(mode, 44, 44);
                }
            }
            finally
            {
                providers.GetType().GetMethod("CloseBrowsers")!.Invoke(providers, null);
                history.GetType().GetMethod("Reset")!.Invoke(history, null);
                ((IDisposable)activities).Dispose();
                window.Close();
            }

            void CheckLayout(string mode, double projectHeight, double plainHeight)
            {
                var composer = (Control)Program.Field(providers, "_composer");
                var pages = (Control)Program.Field(providers, "_pages");

                var gap = composer.TranslatePoint(default, providers)!.Value.Y
                    - pages.TranslatePoint(new Point(0, pages.Bounds.Height), providers)!.Value.Y;

                Require(Math.Abs(gap - 10) < 1, $"{mode} retains the 10-DIP splitter gutter (actual {gap})");

                var inset = mode == "Classic"
                    ? 6
                    : 0;

                Require(posting.Padding.Top == inset, $"{mode} uses the expected toolbar inset");

                var buttons = workspace.GetVisualDescendants().OfType<Button>()
                    .Where(button => AutomationProperties.GetAutomationId(button)?.StartsWith("PromptUpload-", StringComparison.Ordinal) == true)
                    .ToDictionary(button => AutomationProperties.GetAutomationId(button)!);

                Require(buttons.Count == 2 && buttons["PromptUpload-Project"].Bounds.Height == projectHeight
                    && buttons["PromptUpload-PromptOnly"].Bounds.Height == plainHeight,
                    $"{mode} keeps both upload buttons at {projectHeight} and {plainHeight} DIP");
            }

            void Aligned()
            {
                var composer = (Control)Program.Field(providers, "_composer");
                var panelBottom = panels.TranslatePoint(new Point(0, panels.Bounds.Height), window)!.Value.Y;
                var promptBottom = workspace.TranslatePoint(new Point(0, workspace.Bounds.Height), window)!.Value.Y;
                Require(Math.Abs(panelBottom - promptBottom) <= 1,
                    $"Panel and prompt bottom edges align (panel {panelBottom}, prompt {promptBottom})");
                Require(Math.Abs(composer.Bounds.Height - panels.Bounds.Height - panels.Margin.Top - panels.Margin.Bottom) < 1,
                    "Both lower areas retain equal allocated height, including the panel's intentional footer inset");
            }

            void Capture(string name)
            {
                using var image = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height));
                image.Render(columns);
                image.Save(Path.Combine(AppContext.BaseDirectory, name));
            }
        }

        private static void Require(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
