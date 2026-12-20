using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using GameStudio.Engine;

namespace GameStudio.App.NativeUiTests
{
    internal static class AlignmentViewerChecks
    {
        public static void Run(bool smoke)
        {
            var root = Path.Combine(AppContext.BaseDirectory, "alignment-viewer-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(root);
            var main = (Window)Program.Create("MainWindowView");
            var original = (Grid)main.Content!;
            var toolbar = (Control)Program.Field(main, "_toolbarFrame");
            original.Children.Remove(toolbar);
            main.Content = null;
            var games = Program.Field(main, "_gameTabs");
            games.GetType().GetMethod("SetEnabled")!.Invoke(games, new object[] { true });
            var tabs = new TabControl();
            var pages = new[] { "Toolbar", "Default buttons", "Regular buttons", "Compact buttons", "Headings", "Icon sizes", "Create game prompt", "Agents", "Source buttons", "Source compact", "Dropdowns", "Results" };
            var results = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Text = "Run the pixel checks to see their report here." };
            var items = pages.Select(name => new TabItem { Header = new TextBlock { Text = name, FontSize = 14 } }).ToArray();
            foreach (var button in toolbar.GetVisualDescendants().OfType<Button>())
                button.Focusable = false;
            var protectedToolbar = new Grid { Children = { toolbar, new Border { Background = Brushes.Transparent } } };
            items[0].Content = new StackPanel { Children = { protectedToolbar, new TextBlock { Text = "The actual main-window toolbar, with its inherited fonts and button templates. Commands are read-only here.", Margin = new Thickness(12) } } };
            items[1].Content = Scroll(ComposedAlignmentChecks.Gallery("default"));
            items[2].Content = Scroll(ComposedAlignmentChecks.Gallery("regular"));
            items[3].Content = Scroll(ComposedAlignmentChecks.Gallery("compact"));
            items[4].Content = Scroll(ComposedAlignmentChecks.Gallery("heading"));
            items[5].Content = Scroll(Icons());
            items[6].Content = Prompt(root);
            items[7].Content = Scroll(Agents());
            items[8].Content = Scroll(ButtonSourceChecks.Gallery("regular"));
            items[9].Content = Scroll(ButtonSourceChecks.Gallery("compact"));
            var promptLibrary = Program.Create("PromptLibraryModel");
            promptLibrary.GetType().GetMethod("Record")!.Invoke(promptLibrary, new object[] { "Private viewer prompt: adjust the lighting." });
            var dropdowns = (Control)Program.Create("PromptHistoryView", new TextBox(), promptLibrary);
            var dropdownPage = new StackPanel { Margin = new Thickness(16), Spacing = 16, Children = { dropdowns } };
            var uploadPickers = ComposedAlignmentChecks.UploadPickers();
            foreach (var picker in uploadPickers)
                dropdownPage.Children.Add(picker);
            items[10].Content = dropdownPage;
            items[11].Content = results;
            tabs.ItemsSource = items;
            tabs.SelectedIndex = 0;
            var run = new Button { Content = "Run pixel checks" };
            var status = new TextBlock { Text = "Uses current native Studio components. Resize the window to inspect different layouts.", VerticalAlignment = VerticalAlignment.Center };
            var theme = main.GetType().Assembly.GetType("GameStudio.App.StudioTheme")!;
            var themePicker = (ComboBox)Program.Create("ThemePickerView");

            themePicker.SelectionChanged += (_, _) =>
            {
                if (themePicker.SelectedItem is string selected)
                {
                    theme.GetMethod("Select")!.Invoke(null, new object[] { selected });
                    ((ComboBox)Program.Field(main, "_theme")).SelectedItem = selected;
                }
            };

            var statePicker = new ComboBox { ItemsSource = new[] { "Normal", "Hover", "Pressed", "Disabled" }, SelectedIndex = 0, Width = 110 };
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(12), Children = { run, themePicker, statePicker, status } };
            var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
            layout.Children.Add(actions);
            Grid.SetRow(tabs, 1);
            layout.Children.Add(tabs);

            var window = new Window
            {
                Title = "Game Studio · Alignment viewer", Content = layout, Width = 1320, Height = 820,
                MinWidth = 640, MinHeight = 400, Background = main.Background, Foreground = main.Foreground,
                FontFamily = main.FontFamily, FontSize = main.FontSize,
                WindowStartupLocation = WindowStartupLocation.CenterScreen
            };

            void ApplyState()
            {
                if (tabs.SelectedIndex < 0 || items[tabs.SelectedIndex].Content is not Control content)
                    return;
                var state = statePicker.SelectedItem as string;
                foreach (var button in content.GetVisualDescendants().OfType<Button>())
                {
                    button.IsEnabled = state != "Disabled";
                    ((IPseudoClasses)button.Classes).Set(":pointerover", state is "Hover" or "Pressed");
                    ((IPseudoClasses)button.Classes).Set(":pressed", state == "Pressed");
                }
            }
            statePicker.SelectionChanged += (_, _) => ApplyState();
            tabs.SelectionChanged += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(ApplyState);

            Process? checking = null;
            var closed = new TaskCompletionSource();
            window.Closed += (_, _) => closed.TrySetResult();

            run.Click += async (_, _) =>
            {
                run.IsEnabled = false;
                status.Text = "Checking composed controls…";

                try
                {
                    checking = Process.Start(new ProcessStartInfo
                    {
                        FileName = Environment.ProcessPath
                            ?? throw new InvalidOperationException("The viewer executable is unavailable."), Arguments = "--alignment-checks",
                        UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
                    })
                        ?? throw new InvalidOperationException(
                            "The alignment check process could not start.");

                    var output = checking.StandardOutput.ReadToEndAsync();
                    var error = checking.StandardError.ReadToEndAsync();
                    await checking.WaitForExitAsync();

                    results.Text = await output + await error;

                    status.Text = checking.ExitCode == 0
                        ? "Pixel checks passed."
                        : "Pixel checks found a mismatch. See Results.";

                    tabs.SelectedIndex = items.Length - 1;
                }
                catch (Exception failure)
                {
                    results.Text = failure.ToString();
                    status.Text = "The pixel checks failed. See Results.";
                }
                finally
                {
                    checking?.Dispose();
                    checking = null;
                    run.IsEnabled = true;
                }
            };

            window.Show();

            try
            {
                if (smoke)
                {
                    for (var index = 0; index < items.Length; index++)
                    {
                        tabs.SelectedIndex = index;
                        Program.Pump(Task.Delay(80));
                        if (index is 0 or 1 or 2 or 3 or 4 or 6 or 7
                            && ComposedAlignmentChecks.Audit((Control)items[index].Content!, "viewer-" + index) != 0)
                            throw new InvalidOperationException("The viewer contains a composed alignment mismatch on page " + pages[index]);
                        using var image = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height));
                        image.Render(window);
                        image.Save(Path.Combine(AppContext.BaseDirectory, "viewer-" + index + ".png"));
                    }
                    tabs.SelectedIndex = 2;
                    foreach (var state in new[] { "Hover", "Pressed", "Disabled", "Normal" })
                    {
                        statePicker.SelectedItem = state;
                        Program.Pump(Task.Delay(80));
                    }
                    themePicker.SelectedItem = "Forest";
                    Program.Pump(Task.Delay(40));
                    themePicker.SelectedItem = "Default";
                    run.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var deadline = DateTime.UtcNow.AddSeconds(300);
                    while (run.IsEnabled == false && DateTime.UtcNow < deadline)
                        Program.Pump(Task.Delay(40));
                    if (run.IsEnabled == false || status.Text != "Pixel checks passed.")
                        throw new InvalidOperationException("Persistent viewer pixel-check action failed: " + results.Text);
                    window.Close();
                    Console.WriteLine("PASS Persistent alignment viewer renders all twelve tabs using native Studio components.");
                }
                else
                    Program.Pump(closed.Task);
            }
            finally
            {
                if (checking is { HasExited: false })
                {
                    checking.Kill(true);
                    checking.WaitForExit();
                }
                window.Close();
                ((IDisposable)Program.Field(main, "_clipboard")).Dispose();
                ((IDisposable)Program.Field(main, "_applicationCover")).Dispose();
                dropdowns.GetType().GetMethod("Reset")!.Invoke(dropdowns, null);
                foreach (var picker in uploadPickers)
                    picker.GetType().GetMethod("Reset")?.Invoke(picker, null);
                FixtureFolders.Delete(root);
            }
        }

        private static ScrollViewer Scroll(Control content)
            => new() { Content = Program.Create("ThinScrollView", content, Orientation.Vertical), HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };

        private static Control Prompt(string root)
        {
            var library = new ResourceLibraryStore(Path.Combine(root, "Workspace"));
            var imported = library.ImportHtmlAsync("starting-point-prototype.html", System.Text.Encoding.UTF8.GetBytes("<!doctype html><title>Starting point</title>"));
            Program.Pump(imported);
            var draft = new TextBox { AcceptsReturn = true };
            var history = Program.Create("PromptHistoryView", draft);
            var workspace = (Control)Program.Create("PromptWorkspaceView", draft, history);
            workspace.GetType().GetMethod("SetCreation")!.Invoke(workspace, new object[] { true, true, imported.Result });

            return workspace;
        }

        internal static Control Agents()
        {
            var definitions = new[] { "Alpha", "Bravo", "Charlie" }.Select(name => Program.Create("AgentDefinitionDto", name.ToLowerInvariant(), name,
                "favicon", "https://alignment.invalid/", "Private alignment example", false, "", Array.Empty<string>())).ToArray();

            var agents = Array.CreateInstance(definitions[0].GetType(), definitions.Length);
            for (var index = 0; index < definitions.Length; index++)
                agents.SetValue(definitions[index], index);
            var catalog = Program.Create("AgentCatalogDto", agents, Array.Empty<string>());

            return (Control)Program.Create("AgentManagerView", catalog, null!);
        }

        private static Control Icons()
        {
            var source = System.Reflection.Assembly.Load("GameStudio.App").GetType("GameStudio.App.StudioIcons")!;
            var rows = new StackPanel { Spacing = 6, Margin = new Thickness(12) };
            foreach (var field in source.GetFields().Where(field => field.IsLiteral && field.FieldType == typeof(string)))
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Height = 64 };
                row.Children.Add(new TextBlock { Text = field.Name, Width = 130, VerticalAlignment = VerticalAlignment.Center });
                foreach (var size in new[] { 11.0, 12, 14, 15, 16, 17, 20, 24, 25, 32, 48 })
                {
                    var cell = new StackPanel { Width = 64 };
                    cell.Children.Add(new TextBlock { Text = size.ToString(), FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center });
                    cell.Children.Add((Control)source.GetMethod("Create")!.Invoke(null, new object[] { field.GetRawConstantValue()!, Brushes.LightSteelBlue, size })!);
                    row.Children.Add(cell);
                }
                rows.Children.Add(row);
            }

            return rows;
        }
    }
}
