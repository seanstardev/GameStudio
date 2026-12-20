using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class ComposerLayoutChecks
    {
        public static void Run()
        {
            var folder = Path.Combine(AppContext.BaseDirectory, "composer-fixture-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(folder);
            Directory.CreateDirectory(folder);
            var agent = Program.Create("AgentDefinitionDto", "fixture", "Fixture AI", "favicon", "https://example.invalid/", "", false, "", Array.Empty<string>());
            var other = Program.Create("AgentDefinitionDto", "other", "Other fixture AI", "favicon", "https://example.invalid/other", "", false, "", Array.Empty<string>());
            var agents = Array.CreateInstance(agent.GetType(), 2);
            agents.SetValue(agent, 0);
            agents.SetValue(other, 1);
            var catalog = Program.Create("AgentCatalogDto", agents, Array.Empty<string>());
            var store = Program.Create("AgentCatalogStore", Path.Combine(folder, "Workspace"));
            store.GetType().GetMethod("Save")!.Invoke(store, new[] { catalog });
            var settings = Program.Create("AppSettings", Path.Combine(folder, "Workspace"));
            var icons = Assembly.Load("GameStudio.App").GetType("GameStudio.App.StudioIcons")!;
            var cameraIcon = (Control)icons.GetMethod("Create")!.Invoke(null, new object[] { icons.GetField("Camera")!.GetRawConstantValue()!, Brushes.LightCyan, 18d })!;
            var camera = new Avalonia.Controls.Primitives.ToggleButton { Width = 36, Height = 36, Content = cameraIcon, IsChecked = true };
            var posting = (Control)Program.Create("PostingBarView", Program.Create("SourceContextView"), camera);
            var providers = (Grid)Program.Create("AiBrowserTabsView", posting, store, settings);
            var prompt = new TextBox { AcceptsReturn = true, Text = "Retained first game instruction" };
            var history = Program.Create("PromptHistoryView", prompt);
            var workspace = (Control)Program.Create("PromptWorkspaceView", prompt, history);
            var secondPrompt = new TextBox { Text = "Second game instruction" };
            var second = (Control)Program.Create("PromptWorkspaceView", secondPrompt, Program.Create("PromptHistoryView", secondPrompt));
            var window = new Window { Content = providers, Width = 720, Height = 850, Position = new PixelPoint(-2700, 40), ShowActivated = false };
            providers.GetType().GetMethod("SetPromptWorkspace")!.Invoke(providers, new object[] { workspace });
            posting.GetType().GetMethod("AttachWorkspace")!.Invoke(posting, new object[] { workspace });
            window.Show();

            try
            {
                Program.Pump(Task.Delay(200));
                var pages = (Control)Program.Field(providers, "_pages");
                var capture = posting.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "SnapshotCapture");
                Require(capture.CornerRadius == new CornerRadius(8, 0, 0, 8), "Split camera joins the archive chevron");
                Require(posting.GetVisualDescendants().OfType<TextBlock>().All(text => text.Text != "Post"),
                    "Upload icon replaces Post");
                var navigation = (Grid)Program.Field(providers, "_navigation");
                var settingsButton = (Button)Program.Field(providers, "_settings");
                var buttons = (Control)Program.Field(providers, "_buttonPanel");
                Require(Bottom(navigation) <= Top(pages) && Bottom(pages) <= Top(posting), "AI buttons sit above the browser and posting controls below it");
                Require(Bottom(prompt) <= Top(posting), "Attachment toolbar follows the draft");
                Require(Top((Control)history) < Top(prompt), "Recent and saved prompt controls precede the input");
                var labels = posting.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text).ToArray();
                Require(labels.Contains("Game") && labels.Contains("Request changes") == false && labels.Contains("Prompt") == false
                    && ((Control)Program.Field(posting, "_source")).IsVisible == false
                    && ((Control)Program.Field(posting, "_startActivity")).IsVisible == false,
                    "Attachment row retains Game without a duplicate upload action; Source and manual Activity remain hidden");
                var fullscreenButton = (Button)Program.Field(providers, "_browserFullscreen");
                Require(Left(settingsButton) < Left(buttons) && Left(fullscreenButton) > Left(buttons)
                    && Math.Abs(Top(fullscreenButton) - Top(settingsButton)) < 1,
                    "Settings and Fullscreen sit at the left and right vertical centres");
                Require(navigation.Children.Count == 3 && navigation.Children.OfType<Button>().Count() == 2,
                    "Navigation contains only its agent panel and two functional round controls");
                providers.GetType().GetMethod("RestoreSelection")!.Invoke(providers, new object[] { "fixture" });
                var agentButton = buttons.GetVisualDescendants().OfType<Button>().First();
                var menu = agentButton.ContextMenu!;
                menu.Open(agentButton);
                Program.Pump(Task.Delay(50));
                var menuItems = menu.Items.OfType<MenuItem>().ToArray();
                Require(menuItems.Length == 3 && (string?)menuItems[0].Header == "Reload page" && menuItems[0].Icon != null && menuItems[0].IsEnabled,
                    "The selected agent menu offers an enabled icon-bearing Reload page action");
                Require((string?)menuItems[1].Header == "Availability" && menuItems[1].Icon != null
                    && menuItems[1].Items.OfType<MenuItem>().Any(item => (string?)item.Header == "Indefinitely"),
                    "Availability submenu retains token-exhaustion actions with its pocket-watch icon");
                providers.GetType().GetMethod("RestoreSelection")!.Invoke(providers, new object[] { "other" });
                Require(menuItems[0].IsEnabled == false, "An open reload menu follows a change of selected agent");
                menu.Close();
                menu.Open(agentButton);
                Program.Pump(Task.Delay(30));
                Require(menuItems[0].IsEnabled == false, "Reload page is disabled for an inactive agent tab");
                menuItems[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Require(providers.GetType().GetProperty("SelectedAgentId")!.GetValue(providers)!.ToString() == "other",
                    "A stale reload click cannot select or reload an inactive agent");
                menu.Close();
                providers.GetType().GetMethod("RestoreSelection")!.Invoke(providers, new object[] { "fixture" });
                menu.Open(agentButton);
                Program.Pump(Task.Delay(30));
                Require(menuItems[0].IsEnabled, "Reload page re-enables when its agent is selected again");
                menu.Close();
                var divider = (Control)Program.Field(providers, "_promptDivider");
                Require(Bottom(pages) <= Top(divider) && Bottom(divider) <= Top(posting), "Splitter separates browser from the complete upload and prompt area");
                Require(workspace.GetVisualDescendants().OfType<Button>().All(button => Avalonia.Automation.AutomationProperties.GetAutomationId(button) != "PromptCollapse"), "Instruction prompt has no collapse button");
                providers.RowDefinitions[3].Height = new GridLength(280);
                Program.Pump(Task.Delay(100));
                var browserHeight = pages.Bounds.Height;
                providers.GetType().GetMethod("SetPromptWorkspace")!.Invoke(providers, new object[] { second });
                Program.Pump(Task.Delay(100));
                Require(secondPrompt.IsVisible && secondPrompt.Text == "Second game instruction", "Game switch shows the destination's retained prompt");
                providers.GetType().GetMethod("SetPromptWorkspace")!.Invoke(providers, new object[] { workspace });
                Program.Pump(Task.Delay(100));
                Require(prompt.Text == "Retained first game instruction" && Math.Abs(pages.Bounds.Height - browserHeight) < 2, "Returning to a game preserves its prompt draft and composer split");
                settingsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Program.Pump(Task.Delay(100));
                var manager = (Control)Program.Field(providers, "_manager");
                Require(TopLevel.GetTopLevel(manager) is Window overlay && ReferenceEquals(overlay, window) == false
                    && ((Control)Program.Field(providers, "_promptPanel")).IsVisible, "Agent settings use an owned overlay without replacing the composer");
                providers.GetType().GetMethod("CloseManager", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(providers, null);
                Program.Pump(Task.Delay(100));
                Require(prompt.IsVisible && ((Control)Program.Field(providers, "_promptPanel")).IsVisible, "Closing settings restores prompt composition");
                Capture("composer-layout.png");
                window.Width = 500;
                window.Height = 650;
                Program.Pump(Task.Delay(150));
                Require(pages.Bounds.Height >= 219 && prompt.Bounds.Width > 0, "Compact layout retains a usable browser and prompt");
                Require(Bottom(workspace) <= providers.Bounds.Height + 1, "Shrinking the window keeps the prompt inside the browser-side panel");
                Capture("composer-layout-narrow.png");
                window.Content = null;
                var split = new Grid { ColumnDefinitions = new ColumnDefinitions("*,18,*") };
                split.Children.Add(providers);
                var rightPane = new Grid { RowDefinitions = new RowDefinitions("*,10,0.28*") };
                rightPane.RowDefinitions[0].MinHeight = 220;
                rightPane.RowDefinitions[2].MinHeight = 244;
                rightPane.Children.Add(new Border());
                var rightDivider = (Control)Program.Create("StudioSplitterView", Avalonia.Controls.GridResizeDirection.Rows);
                Grid.SetRow(rightDivider, 1);
                rightPane.Children.Add(rightDivider);
                var reservedPane = new Border();
                Grid.SetRow(reservedPane, 2);
                rightPane.Children.Add(reservedPane);
                Grid.SetColumn(rightPane, 2);
                split.Children.Add(rightPane);
                window.Content = split;
                window.Width = 1100;
                Program.Pump(Task.Delay(100));
                providers.GetType().GetMethod("BindComposerHeight")!.Invoke(providers, new object[] { rightPane.RowDefinitions[2] });
                Program.Pump(Task.Delay(100));
                var expected = Math.Max(rightPane.RowDefinitions[2].MinHeight, (providers.Bounds.Height - navigation.DesiredSize.Height - 10) * 0.28);
                Require(Math.Abs(rightPane.RowDefinitions[2].ActualHeight - expected) < 2, "Shared default lower pane follows the 28-percent allocation and current minimum");
                var initialHeight = reservedPane.Bounds.Height;
                DragSplitter(divider, -20);
                Require(reservedPane.Bounds.Height > initialHeight + 10 && Math.Abs(reservedPane.Bounds.Height - ((Control)Program.Field(providers, "_composer")).Bounds.Height) < 2,
                    "Dragging the left splitter updates both lower pane heights");
                initialHeight = reservedPane.Bounds.Height;
                DragSplitter(rightDivider, 15);
                Require(reservedPane.Bounds.Height < initialHeight - 8 && Math.Abs(reservedPane.Bounds.Height - ((Control)Program.Field(providers, "_composer")).Bounds.Height) < 2,
                    "Dragging the right splitter updates both lower pane heights");
                var main = (Window)Program.Create("MainWindowView");
                Program.Set(main, "_providers", providers);
                var enter = main.GetType().GetMethod("SetAgentFullscreen", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                var requested = providers.GetType().GetEvent("FullscreenRequestedEvt")!;
                Action<bool> handler = value => enter.Invoke(main, new object[] { value });
                requested.AddEventHandler(providers, handler);

                try
                {
                    var retainedBrowser = providers.GetType().GetProperty("ActiveBrowser")!.GetValue(providers)!;
                    fullscreenButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Program.Pump(Task.Delay(100));
                    Require(Grid.GetColumnSpan(providers) == 3 && Grid.GetRowSpan(pages) == 4
                        && navigation.IsVisible == false && workspace.IsVisible == true,
                        "Fullscreen spans the browser across both columns and hides its composition chrome");
                    Require((bool)Program.Field(retainedBrowser, "_presentation"), "Fullscreen arms native Escape handling without a provider bridge");
                    var hint = (Avalonia.Controls.Primitives.Popup)Program.Field(providers, "_fullscreenHint");
                    Require(hint.IsOpen && hint.Child!.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Press Esc to exit fullscreen"), "Fullscreen displays the Escape hint");
                    main.RaiseEvent(new Avalonia.Input.KeyEventArgs
                    {
                        RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent,
                        Key = Avalonia.Input.Key.Escape
                    });
                    Program.Pump(Task.Delay(100));
                    Require(Grid.GetColumnSpan(providers) == 1 && Grid.GetRowSpan(pages) == 1 && navigation.IsVisible
                        && (bool)Program.Field(retainedBrowser, "_presentation") == false && hint.IsOpen == false,
                        "Escape restores the browser split, controls and native key state");
                    Require(ReferenceEquals(retainedBrowser, providers.GetType().GetProperty("ActiveBrowser")!.GetValue(providers))
                        && prompt.Text == "Retained first game instruction", "Fullscreen retains the same browser and prompt draft");
                }
                finally
                {
                    requested.RemoveEventHandler(providers, handler);
                    ((IDisposable)Program.Field(main, "_applicationCover")).Dispose();
                    ((IDisposable)Program.Field(main, "_clipboard")).Dispose();
                }
                Console.WriteLine("PASS Composer layout, prompt resizing/collapse, game retention and settings coverage.");
            }
            finally
            {
                providers.GetType().GetMethod("CloseBrowsers")!.Invoke(providers, null);
                window.Close();
            }

            double Top(Control control)
                => control.TranslatePoint(default, providers)!.Value.Y;

            double Left(Control control)
                => control.TranslatePoint(default, providers)!.Value.X;

            double Bottom(Control control)
                => Top(control) + control.Bounds.Height;

            void Capture(string name)
            {
                using var shot = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height));
                shot.Render(providers);
                shot.Save(Path.Combine(AppContext.BaseDirectory, name));
            }

            void DragSplitter(Control handle, double distance)
            {
                var pointer = new Avalonia.Input.Pointer(31, Avalonia.Input.PointerType.Mouse, true);

                var point = handle.TranslatePoint(new Point(handle.Bounds.Width / 2, handle.Bounds.Height / 2), window)
                    ?? throw new InvalidOperationException("Splitter is not attached.");

                var pressed = new Avalonia.Input.PointerPointProperties(Avalonia.Input.RawInputModifiers.LeftMouseButton, Avalonia.Input.PointerUpdateKind.LeftButtonPressed);
                handle.RaiseEvent(new Avalonia.Input.PointerPressedEventArgs(handle, pointer, window, point, 0, pressed, Avalonia.Input.KeyModifiers.None, 1));
                var end = new Point(point.X, point.Y + distance);
                handle.RaiseEvent(new Avalonia.Input.PointerEventArgs(Avalonia.Input.InputElement.PointerMovedEvent, handle, pointer, window, end, 1, pressed, Avalonia.Input.KeyModifiers.None));
                handle.RaiseEvent(new Avalonia.Input.PointerReleasedEventArgs(handle, pointer, window, end, 2,
                    new Avalonia.Input.PointerPointProperties(Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PointerUpdateKind.LeftButtonReleased), Avalonia.Input.KeyModifiers.None, Avalonia.Input.MouseButton.Left));
                pointer.Capture(null);
                Program.Pump(Task.Delay(100));
            }
        }

        private static void Require(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
