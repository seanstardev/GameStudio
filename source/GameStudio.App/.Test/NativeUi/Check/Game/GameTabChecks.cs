using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GameStudio.Engine;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class GameTabChecks
    {
        internal static void Run(bool headingsOnly = false)
        {
            var root = Path.Combine(AppContext.BaseDirectory, "tab-ui-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(root);
            var tabs = (Control)Program.Create("GameTabsView");
            var order = new List<string> { "Alpha", "Beta", "Gamma", "Delta" };
            var states = new Dictionary<string, string> { ["Alpha"] = "Unresponsive", ["Gamma"] = "Stopped" };
            var actions = new List<string>();
            var moves = 0;

            var window = new Window
            {
                FontFamily = new Avalonia.Media.FontFamily("Segoe UI"), Width = 700, Height = 110, Content = tabs, Position = new PixelPoint(-3000, 30), ShowActivated = false
            };

            tabs.VerticalAlignment = VerticalAlignment.Top;
            tabs.GetType().GetEvent("ActionRequestedEvt")!.AddEventHandler(tabs, new Func<string, string, Task>((action, id) =>
            {
                actions.Add(action + ":" + id);

                return Task.CompletedTask;
            }));

            tabs.GetType().GetEvent("ReorderRequestedEvt")!.AddEventHandler(tabs, new Action<string, string?>((id, before) =>
            {
                if (id == before)
                    return;

                order.Remove(id);
                order.Insert(before == null
                    ? order.Count
                    : order.IndexOf(before), id);

                moves++;
                Present();
            }));

            Call(tabs, "SetEnabled", true);
            Present();
            window.Show();

            try
            {
                Program.Pump(Task.Delay(120));
                CheckHeadings();
                if (headingsOnly)
                    return;

                Present();
                Program.Pump(Task.Delay(80));
                var recoveries = (IDictionary)Field(tabs, "_recoveries")!;
                var abort = (Control)recoveries["Alpha"]!;
                var normal = (Control)recoveries["Beta"]!;
                var retry = (Control)recoveries["Gamma"]!;
                Check(abort.IsVisible && normal.IsVisible == false && retry.IsVisible,
                    "Only unresponsive or stopped tabs have recovery icons; healthy tabs have none");
                Check(tabs.GetVisualDescendants().OfType<Button>().All(button => AutomationProperties.GetAutomationId(button) != "NativeGamePreview"),
                    "The permanent wide preview button is removed");
                Check(abort.Bounds.Width == 28 && abort.Bounds.Height == 30
                    && ((Button)Property(abort, "Action")).Bounds.Size == Button("GameSettings-Alpha").Bounds.Size,
                    "Recovery uses the exact existing tab-action dimensions");
                var body = (Grid)abort.Parent!;
                Check(Grid.GetColumn(abort) + 1 == Grid.GetColumn(Button("GameSettings-Alpha")),
                    "Recovery sits immediately before the settings cog");
                Check(AutomationProperties.GetName((Button)Property(retry, "Action")) == "Retry preview",
                    "Stopped previews offer a quiet accessible Retry action");
                Program.Set(abort, "_motionAllowed", true);
                Call(abort, "SetActive", false);
                Call(abort, "SetActive", true);
                var halo = (Border)Field(abort, "_halo")!;
                var action = (Button)Property(abort, "Action");
                var glyph = (Control)action.Content!;
                var glyphCentre = glyph.TranslatePoint(new Point(glyph.Bounds.Width / 2, glyph.Bounds.Height / 2), abort)!.Value;
                var haloCentre = halo.TranslatePoint(new Point(halo.Bounds.Width / 2, halo.Bounds.Height / 2), abort)!.Value;
                Console.WriteLine($"Recovery centres: glyph={glyphCentre}, halo={haloCentre}, action={action.Bounds}, glyphBounds={glyph.Bounds}");
                Check(Math.Abs(glyphCentre.X - haloCentre.X) < 0.1 && Math.Abs(glyphCentre.Y - haloCentre.Y) < 0.1,
                    "The Stop glyph is centered precisely in its circular halo");
                var startOpacity = halo.Opacity;
                Save(tabs, "tab-recovery-start.png");
                Program.Pump(Task.Delay(650));
                Check(halo.Opacity > startOpacity + 0.08 && Timer(abort).IsEnabled,
                    "The amber halo breathes smoothly while the Stop glyph stays stationary");
                Save(tabs, "tab-recovery-peak.png");
                Check(glyph.TranslatePoint(new Point(glyph.Bounds.Width / 2, glyph.Bounds.Height / 2), abort) == glyphCentre,
                    "Pulsing the circle does not move the centered glyph");
                var theme = tabs.GetType().Assembly.GetType("GameStudio.App.StudioTheme")!;
                foreach (var name in (IEnumerable<string>)theme.GetProperty("Names")!.GetValue(null)!)
                {
                    theme.GetMethod("Select")!.Invoke(null, new object[] { name });
                    Save(tabs, "tab-recovery-" + name + ".png");
                }
                theme.GetMethod("Select")!.Invoke(null, new object[] { "Default" });
                Program.Set(abort, "_motionAllowed", false);
                Call(abort, "SetActive", true);
                Check(Timer(abort).IsEnabled == false && abort.IsVisible && Math.Abs(halo.Opacity - 0.14) < 0.001,
                    "Reduced motion keeps a static amber recovery icon without a timer");
                Program.Set(abort, "_motionAllowed", true);
                Call(abort, "SetActive", true);
                tabs.IsVisible = false;
                Check(Timer(abort).IsEnabled == false, "Hidden tab controls stop the recovery animation");
                tabs.IsVisible = true;
                states.Remove("Alpha");
                Present();
                Program.Pump(Task.Delay(40));
                recoveries = (IDictionary)Field(tabs, "_recoveries")!;
                Check(((Control)recoveries["Alpha"]!).IsVisible == false,
                    "A responsive recovery hides the Abort icon again");
                var frame = Frame("Beta");
                var stopMenu = frame.ContextMenu!.Items.Cast<MenuItem>().Single(item => AutomationProperties.GetAutomationId(item) == "StopPreview-Beta");
                stopMenu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Check(actions.SequenceEqual(new[] { "stop-preview:Beta" }),
                    "Right-click fallback targets a healthy tab without selecting it");
                Call(tabs, "SetAvailability", false, true);
                Check(stopMenu.IsEnabled && Button("GameTab-Beta").IsEnabled == false,
                    "Preview recovery stays available when posting disables normal tab controls");
                stopMenu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Check(actions.Count == 2, "Context-menu recovery remains callable during a posting handoff");
                Call(tabs, "SetEnabled", true);
                actions.Clear();

                var click = Button("GameTab-Delta");
                var clickPointer = new Avalonia.Input.Pointer(18, PointerType.Mouse, true);
                var clickPoint = click.TranslatePoint(new Point(10, 10), window)!.Value;
                click.RaiseEvent(new PointerPressedEventArgs(click, clickPointer, window, clickPoint, 0,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None, 1));
                click.RaiseEvent(new PointerReleasedEventArgs(click, clickPointer, window, clickPoint, 1,
                    new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
                Check(actions.SequenceEqual(new[] { "select:Delta" }), "An ordinary title click still selects exactly once");
                actions.Clear();

                Drag("Alpha", new Point(tabs.Bounds.Width - 3, 15));
                Check(string.Join(",", order) == "Beta,Gamma,Delta,Alpha" && moves == 1 && actions.Count == 0,
                    "Dragging a background title reorders it without selecting a game");
                Check((string)Field(tabs, "_selected")! == "Beta", "Dragging preserves the selected tab");
                var original = string.Join(",", order);
                Drag("Gamma", new Point(-20, -20));
                Check(string.Join(",", order) == original, "Dropping outside the tab strip cancels reordering");
                Drag("Gamma", new Point(5, 15), escape: true);
                Check(string.Join(",", order) == original, "Escape cancels reordering and restores the source heading");
                Drag("Gamma", new Point(5, 15), loseCapture: true);
                Check(string.Join(",", order) == original, "Lost pointer capture cancels reordering");
                var dragOwner = Field(tabs, "_drag")!;
                var pendingPointer = Begin("Gamma", new Point(5, 15));
                states["Gamma"] = "Failed";
                Present();
                Check((bool)Property(dragOwner, "IsTracking"), "Metadata refresh does not interrupt a captured drag");
                pendingPointer.Capture(null);
                Check((bool)Property(dragOwner, "IsTracking") == false, "Cancellation applies the deferred presentation safely");
                pendingPointer = Begin("Gamma", new Point(5, 15));
                order.Remove("Delta");
                Present();
                Check((bool)Property(dragOwner, "IsTracking") == false && string.Join(",", order) == original.Replace("Delta,", "").Replace(",Delta", ""),
                    "Closing a tab during drag cancels it without applying a stale move");
                order.Insert(Array.IndexOf(original.Split(','), "Delta"), "Delta");
                Present();
                var select = Button("GameTab-Alpha");
                select.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Left,
                    KeyModifiers = KeyModifiers.Control | KeyModifiers.Shift });
                Check(order[^2] == "Alpha", "Keyboard ordering uses the same identity-safe operation");
                Call(tabs, "SetEnabled", false);
                var before = string.Join(",", order);
                Call(Field(tabs, "_drag")!, "MoveStep", "Alpha", -1);
                Check(string.Join(",", order) == before, "Disabled ordering rejects programmatic move requests");
                Call(tabs, "SetEnabled", true);
                order.AddRange(Enumerable.Range(0, 18).Select(index => "Long game " + index));
                Present();
                Program.Pump(Task.Delay(80));
                var scroll = (ScrollViewer)Property(Field(tabs, "_scroll")!, "Viewer");
                var pointer = Begin("Beta", new Point(tabs.Bounds.Width - 3, 15));
                Program.Pump(Task.Delay(200));
                Check(scroll.Offset.X > 0, "Dragging near an overflowing edge scrolls the tab strip");
                pointer.Capture(null);
                Check(((Canvas)Property(Field(tabs, "_drag")!, "Overlay")).Children.OfType<Image>().Single().Source == null,
                    "Cancelled drags release the captured bitmap");
                states["Beta"] = "Unresponsive";
                Present();
                var attachedAbort = (Control)((IDictionary)Field(tabs, "_recoveries")!)["Beta"]!;
                Program.Set(attachedAbort, "_motionAllowed", true);
                Call(attachedAbort, "SetActive", true);
                Check(Timer(attachedAbort).IsEnabled, "An attached visible recovery control owns its pulse timer");
                window.Content = null;
                Check(Timer(attachedAbort).IsEnabled == false, "Detached recovery controls have no live pulse timer");
            }
            finally
            {
                window.Close();
                FixtureFolders.Delete(root);
            }

            void CheckHeadings()
            {
                var headings = Array.CreateInstance(tabs.GetType().Assembly.GetType("GameStudio.App.ProjectTabDto")!, 3);
                headings.SetValue(Program.Create("ProjectTabDto", "One", "Metroidvania", false, true, false), 0);
                headings.SetValue(Program.Create("ProjectTabDto", "Two", "Sector Zero", false, false, false), 1);
                headings.SetValue(Program.Create("ProjectTabDto", "Three", "City lights", false, false, false), 2);
                foreach (var selected in new[] { "One", "Two", "Three" })
                {
                    Call(tabs, "Present", selected, headings);
                    Program.Pump(Task.Delay(80));
                    Save(window, $"game-headings-{selected}.png");
                    var baselines = new List<double>();
                    foreach (var id in new[] { "One", "Two", "Three" })
                    {
                        var title = Button("GameTab-" + id).GetVisualDescendants().OfType<TextBlock>().Single();
                        baselines.Add(ComposedAlignmentChecks.HeadingBaseline(title, window));
                        ComposedAlignmentChecks.CheckTabInk(Frame(id), $"game-heading-{selected}-{id}", title,
                            (Control)Button("GameSettings-" + id).Content!, (Control)Button("CloseGame-" + id).Content!);
                    }
                    Check(baselines.Max() - baselines.Min() <= 0.5, "Selected and idle games share a title baseline");
                }
            }

            void Present()
            {
                var array = Array.CreateInstance(tabs.GetType().Assembly.GetType("GameStudio.App.ProjectTabDto")!, order.Count);
                var stateType = tabs.GetType().Assembly.GetType("GameStudio.App.GamePreviewRecoveryEnum")!;
                for (var index = 0; index < order.Count; index++)
                {
                    var id = order[index];

                    var state = states.TryGetValue(id, out var value)
                        ? value
                        : "None";

                    array.SetValue(Program.Create("ProjectTabDto", id, id, false, false, false, Enum.Parse(stateType, state), "Fixture recovery", true), index);
                }
                Call(tabs, "Present", "Beta", array);
                tabs.UpdateLayout();
            }

            Button Button(string id)
                => tabs.GetVisualDescendants().OfType<Button>().Single(item => AutomationProperties.GetAutomationId(item) == id);

            Control Frame(string id)
            {
                var strip = (Panel)Field(tabs, "_strip")!;

                return (Control)strip.Children.Single(child => (string)child.Tag! == id);
            }

            Avalonia.Input.Pointer Begin(string id, Point end)
            {
                var select = Button("GameTab-" + id);
                var pointer = new Avalonia.Input.Pointer(17, PointerType.Mouse, true);
                var start = select.TranslatePoint(new Point(12, 12), window)!.Value;
                var finish = tabs.TranslatePoint(end, window)!.Value;
                var pressed = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
                select.RaiseEvent(new PointerPressedEventArgs(select, pointer, window, start, 0, pressed, KeyModifiers.None, 1));
                select.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, select, pointer, window, finish, 1, pressed, KeyModifiers.None));
                Save(tabs, "game-tab-drag.png");

                return pointer;
            }

            void Drag(string id, Point end, bool escape = false, bool loseCapture = false)
            {
                var select = Button("GameTab-" + id);
                var pointer = Begin(id, end);
                if (escape)
                    tabs.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
                else if (loseCapture)
                    pointer.Capture(null);
                else
                    select.RaiseEvent(new PointerReleasedEventArgs(select, pointer, window, tabs.TranslatePoint(end, window)!.Value, 2,
                        new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
                Program.Pump(Task.Delay(30));
            }
        }

        internal static void RunSession()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "tab-session-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(root);
            var workspace = new ProjectWorkspace(Path.Combine(root, "Workspace"));
            var template = File.ReadAllBytes(Path.Combine(root, "Data/Template/game-template.html"));
            foreach (var name in new[] { "Alpha", "Beta", "Gamma" })
                Program.Pump(workspace.CreateAsync(name, template));
            var settings = Program.Create("AppSettings", Path.Combine(root, "Workspace"));
            Call(settings, "SaveOpenGames", root, new[] { "Alpha", "Beta", "Gamma" }, "Beta");
            var catalog = Program.Create("AgentCatalogStore", Path.Combine(root, "Workspace"));
            var agent = Program.Create("AgentDefinitionDto", "fixture", "Offline", "favicon", "https://tab-session.invalid/", "Private fixture", true, "", Array.Empty<string>());
            var array = Array.CreateInstance(agent.GetType(), 1);
            array.SetValue(agent, 0);
            Call(catalog, "Save", Program.Create("AgentCatalogDto", array, Array.Empty<string>()));
            var main = Main();

            try
            {
                main.Show();
                Program.Pump((Task)Field(main, "_startupTask")!, 60);
                var projects = ((IList)Field(main, "_projects")!).Cast<object>().ToArray();
                var alpha = projects.Single(item => (string)Property(item, "Name") == "Alpha");
                var beta = projects.Single(item => (string)Property(item, "Name") == "Beta");
                var gamma = projects.Single(item => (string)Property(item, "Name") == "Gamma");
                var betaBrowser = Property(beta, "Browser");
                Until(() => (bool)Property(betaBrowser, "CanCaptureGameScreenshot"));
                var betaController = (CoreWebView2Controller)Field(betaBrowser, "_controller")!;
                var betaCore = betaController.CoreWebView2;
                Program.Pump(betaCore.ExecuteScriptAsync("window.tabOrderToken='keep';true"));
                var draft = (TextBox)Property(beta, "Prompt");
                draft.Text = "Retain this draft";
                Program.Pump((Task)Call(main, "ActivateGameAsync", alpha)!, 10);
                Until(() => (bool)Property(Property(alpha, "Browser"), "CanCaptureGameScreenshot"));
                Program.Pump((Task)Call(main, "ActivateGameAsync", beta)!, 10);
                var tabs = Field(main, "_gameTabs")!;
                Call(Field(tabs, "_drag")!, "MoveStep", Property(alpha, "Id"), 2);
                Check(Names(main) == "Beta,Gamma,Alpha" && ReferenceEquals(Field(main, "_activeProject"), beta),
                    "Native reorder changes project order without changing the active owner");
                Check(ReferenceEquals(Field(betaBrowser, "_controller"), betaController) && draft.Text == "Retain this draft",
                    "Native reorder retains the exact controller and draft");
                var token = betaCore.ExecuteScriptAsync("window.tabOrderToken");
                Program.Pump(token);
                Check(token.Result == "\"keep\"", "Native reorder retains the actual browser document");
                Program.Pump((Task)Field(main, "_settingsWriteTask")!, 30);
                var remembered = (IEnumerable)Call(settings, "LoadOpenGames", root)!;
                Check(string.Join(",", remembered.Cast<string>()) == "Beta,Gamma,Alpha" && (string)Call(settings, "LoadLastGame", root)! == "Beta",
                    "Reordered tabs and unchanged active game persist through the existing XML writer");

                var alphaBrowser = Property(alpha, "Browser");
                Call(alphaBrowser, "SetPreviewUnresponsive", true);
                var recoveries = (IDictionary)Field(tabs, "_recoveries")!;
                var abort = (Button)Property(recoveries[Property(alpha, "Id")]!, "Action");
                Check(abort.IsVisible && ((Control)abort.Parent!).IsVisible,
                    "A known background-tab stall publishes its recovery icon");
                abort.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(() => (bool)Property(alphaBrowser, "PreviewStopped") && (bool)Property(alphaBrowser, "PreviewStopping") == false);
                Check(ReferenceEquals(Field(main, "_activeProject"), beta) && ReferenceEquals(Field(betaBrowser, "_controller"), betaController),
                    "Background Abort stops only its bound game and does not activate it");
                recoveries = (IDictionary)Field(tabs, "_recoveries")!;
                var retry = (Button)Property(recoveries[Property(alpha, "Id")]!, "Action");
                retry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(() => (bool)Property(alphaBrowser, "CanCaptureGameScreenshot"));
                Check(ReferenceEquals(Field(main, "_activeProject"), beta) && ReferenceEquals(Field(betaBrowser, "_controller"), betaController),
                    "Background Retry reloads only its bound preview without changing active selection");
                var strip = (Panel)Field(tabs, "_strip")!;
                var gammaFrame = (Control)strip.Children.Single(child => (string)child.Tag! == (string)Property(gamma, "Id"));
                var menu = (ContextMenu)Property(gammaFrame, "ContextMenu");
                var stop = menu.Items.Cast<MenuItem>().First();
                stop.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                var gammaBrowser = Property(gamma, "Browser");
                Until(() => (bool)Property(gammaBrowser, "PreviewStopped"));
                Check(Field(gammaBrowser, "_controller") == null && ReferenceEquals(Field(main, "_activeProject"), beta),
                    "Right-click Stop on an unvisited background game neither starts nor selects it");
                draft.Text = "";
                main.Close();
                Program.Pump((Task)Call(main, "CloseProjectAsync")!, 30);
                main = Main();
                main.Show();
                Program.Pump((Task)Field(main, "_startupTask")!, 60);
                Check(Names(main) == "Beta,Gamma,Alpha" && (string)Property(Field(main, "_activeProject")!, "Name") == "Beta",
                    "A fresh Studio window restores the reordered tabs and active selection");

            }
            finally
            {
                main.Close();
                Program.Pump((Task)Call(main, "CloseProjectAsync")!, 30);
                FixtureFolders.Delete(root);
            }

            Window Main()
            {
                var window = (Window)Program.Create("MainWindowView");
                Program.Set(window, "_settings", settings);
                Program.Set(window, "_agentCatalog", catalog);
                window.Position = new PixelPoint(-3000, 30);
                window.ShowActivated = false;

                return window;
            }
        }

        private static string Names(object main)
            => string.Join(",", ((IList)Field(main, "_projects")!).Cast<object>().Select(item => (string)Property(item, "Name")));

        private static DispatcherTimer Timer(object view)
            => (DispatcherTimer)Field(view, "_pulse")!;

        private static void Save(Control control, string name)
        {
            control.UpdateLayout();

            using var image = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(control.Bounds.Width), (int)Math.Ceiling(control.Bounds.Height)));
            image.Render(control);
            image.Save(Path.Combine(AppContext.BaseDirectory, name));
        }

        private static object Property(object owner, string name)
            => owner.GetType().GetProperty(name)!.GetValue(owner)!;

        private static object? Field(object owner, string name)
            => owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner);

        private static object? Call(object owner, string name, params object[] args)
            => owner.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(owner, args);

        private static void Until(Func<bool> ready)
        {
            var clock = Stopwatch.StartNew();
            while (ready() == false && clock.Elapsed < TimeSpan.FromSeconds(30))
                Program.Pump(Task.Delay(30));

            Check(ready(), "The native tab session reached its expected state");
        }

        private static void Check(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(
                    message);

            Console.WriteLine("PASS " + message);
        }

    }
}
