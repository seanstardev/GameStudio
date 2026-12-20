using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    /// <summary>Exercise real game controls and selectable tabs before the startup task completes.</summary>
    internal static class WorkspaceRestoreChecks
    {
        internal static void Exercise(Window window, string[] names, bool background, bool switchTab, Task startup, Stopwatch clock, bool capture)
        {
            var loader = (Control)Program.Field(window, "_loading");
            var tabs = (Control)Program.Field(window, "_gameTabs");

            Wait(() => loader.IsVisible == false, "Loader remained visible.");
            var rows = Rows(tabs);
            CheckOrder(rows, names);
            var pending = rows.Count(row => (bool)Property(row, "Loading"));
            Console.WriteLine($"VISIBLE {clock.ElapsedMilliseconds} ms, pending={pending}");

            var expected = background
                ? names.Length - 1
                : 0;

            if (pending != expected || tabs.IsEffectivelyVisible == false)
                throw new InvalidOperationException(
                    "The tab strip did not reflect the expected startup policy.");

            if (background)
            {
                var placeholders = tabs.GetVisualDescendants().OfType<Control>()
                    .Where(item => AutomationProperties.GetAutomationId(item)?.StartsWith("LoadingGame-", StringComparison.Ordinal) == true).ToArray();

                if (placeholders.Length != pending || placeholders.Any(item => item.IsEnabled))
                    throw new InvalidOperationException(
                        "A loading tab was missing or accepted input.");

                var loaders = (IDictionary)Program.Field(tabs, "_loaders");

                Wait(() => loaders.Values.Cast<Control>().Any(view => view.IsEffectivelyVisible && view.Bounds.Width > 0),
                    "No visible restore spinner.");
                var spinner = loaders.Values.Cast<Control>().First(item => item.IsEffectivelyVisible);
                var rotation = (Avalonia.Media.RotateTransform)Program.Field(spinner, "_rotation");
                var angle = rotation.Angle;
                Wait(() => rotation.Angle != angle, "Loading spinner did not animate.");
                if (capture)
                {
                    using var image = new RenderTargetBitmap(new PixelSize((int)tabs.Bounds.Width, (int)tabs.Bounds.Height));
                    image.Render(tabs);
                    image.Save(Path.Combine(AppContext.BaseDirectory, "restoring-tabs.png"));
                }
            }

            var prompt = (TextBox)Program.Field(window, "_prompt");
            if (prompt.IsEffectivelyVisible == false || prompt.IsEffectivelyEnabled == false || prompt.IsReadOnly)
                throw new InvalidOperationException(
                    "The selected game's prompt is unavailable.");

            prompt.Text = "Private restore test";
            if (switchTab)
            {
                Wait(() => Rows(tabs).Any(row => (string)Property(row, "Name") == "Beta" && (bool)Property(row, "Loading") == false),
                    "Beta did not become available.");
                var target = Rows(tabs).Single(row => (string)Property(row, "Name") == "Beta");
                var button = SelectButton(tabs, target);
                if (button.IsEffectivelyEnabled == false || startup.IsCompleted)
                    throw new InvalidOperationException(
                        "Ready tab is blocked.");

                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Wait(() => ActiveName(window) == "Beta" && (bool)Program.Field(window, "_restoringProjects"), "Ready tab did not activate during restore.");
                Console.WriteLine($"SWITCH Beta active after {clock.ElapsedMilliseconds} ms");
                return;
            }

            var browser = Program.Field(window, "_studio");
            var initialized = (Task)Property(browser, "WhenInitialized");
            Program.Pump(initialized, 60);
            var controller = (CoreWebView2Controller)Program.Field(browser, "_controller");
            bool Evaluate(string script)
            {
                var result = controller.CoreWebView2.ExecuteScriptAsync(script);
                Program.Pump(result, 30);
                return result.Result == "true";
            }

            Wait(() => Evaluate("window.gameStudioShell?.currentProject()==='Alpha' && document.getElementById('gameModeStatus')?.textContent==='Authoring tools enabled'"),
                "The selected game did not become playable.");
            Console.WriteLine($"EDITOR {clock.ElapsedMilliseconds} ms");
            if (controller.IsVisible == false || Evaluate("(document.getElementById('publishedModeBtn').click(), true)") == false)
                throw new InvalidOperationException(
                    "Active game browser unavailable.");

            Wait(() => Evaluate("document.getElementById('gameModeStatus')?.textContent==='Playing the game'"), "Game never entered Play.");
            var remaining = Rows(tabs).Count(row => (bool)Property(row, "Loading"));
            Console.WriteLine($"PLAY {clock.ElapsedMilliseconds} ms, pending={remaining}");
            if (background && (startup.IsCompleted || remaining == 0))
                throw new InvalidOperationException(
                    "Play was not confirmed while other games were loading.");
        }

        internal static void VerifyReady(Window window, string[] names, bool switched)
        {
            var tabs = (Control)Program.Field(window, "_gameTabs");
            var rows = Rows(tabs);
            CheckOrder(rows, names);

            var selected = switched
                ? "Beta"
                : "Alpha";

            var active = ActiveName(window);
            if (active != selected)
                throw new InvalidOperationException(
                    $"Expected {selected} to stay selected, found {active}.");

            foreach (var row in rows)
            {
                var name = (string)Property(row, "Name");
                if ((bool)Property(row, "Loading"))
                    throw new InvalidOperationException(
                        $"{name} still shows a loading tab after restore.");

                var button = SelectButton(tabs, row);
                if (button.IsEffectivelyEnabled == false)
                {
                    var windows = string.Join(", ", window.OwnedWindows.Select(item => item.GetType().Name));

                    var ancestors = string.Join(", ", button.GetVisualAncestors().OfType<Control>()
                        .Where(item => item.IsEnabled == false).Select(item => item.GetType().Name));

                    throw new InvalidOperationException(
                        $"{name} is disabled. Button enabled={button.IsEnabled}, strip enabled={Program.Field(tabs, "_enabled")}, disabled ancestors={ancestors}, dialogs={windows}.");
                }
            }

            if (names.Length == 5 && switched == false && ((TextBox)Program.Field(window, "_prompt")).Text != "Private restore test")
                throw new InvalidOperationException(
                    "Finishing background tabs replaced the user's draft.");

            Console.WriteLine("PASS Every tab available in the remembered order, active choice retained.");
        }

        private static object[] Rows(Control tabs)
            => ((IEnumerable)Program.Field(tabs, "_presented")).Cast<object>().ToArray();

        private static Button SelectButton(Control tabs, object row)
            => tabs.GetVisualDescendants().OfType<Button>().Single(item => AutomationProperties.GetAutomationId(item) == "GameTab-" + Property(row, "Id"));

        private static string ActiveName(Window window)
            => (string)Property(Program.Field(window, "_activeProject"), "Name");

        private static object Property(object owner, string name)
            => owner.GetType().GetProperty(name)!.GetValue(owner)!;

        private static void CheckOrder(object[] rows, string[] names)
        {
            if (rows.Select(item => (string)Property(item, "Name")).SequenceEqual(names) == false)
                throw new InvalidOperationException(
                    "Restored tabs changed order.");
        }

        private static void Wait(Func<bool> condition, string message)
        {
            var clock = Stopwatch.StartNew();
            while (condition() == false)
            {
                if (clock.Elapsed > TimeSpan.FromSeconds(60))
                    throw new TimeoutException(message);

                Program.Pump(Task.Delay(20));
            }
        }
    }
}

