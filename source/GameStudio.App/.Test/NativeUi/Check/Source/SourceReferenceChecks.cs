using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class SourceReferenceChecks
    {
        public static void Run(bool includeScreenshot = true)
        {
            var source = Program.Create("SourceContextView");
            var dropdown = Program.Field(source, "_open");
            var popup = (Popup)Program.Field(dropdown, "_popup");

            var menu = popup.Child
                ?? throw new Exception(
                    "Source menu content is missing.");

            popup.Child = null;

            string? selected = null;
            string? viewed = null;
            source.GetType().GetEvent("SourceSelectedEvt")!.AddEventHandler(source, (Action<string>)(id => selected = id));
            source.GetType().GetEvent("SourceViewRequestedEvt")!.AddEventHandler(source, (Action<string>)(id => viewed = id));

            var window = new Window
            {
                Width = 545,
                Height = 560,
                Position = new PixelPoint(-3000, 40),
                ShowActivated = false,
                Content = menu
            };

            try
            {
                window.Show();
                var resourceType = source.GetType().Assembly.GetType("GameStudio.App.SourceResourceDto")!;
                var resources = Array.CreateInstance(resourceType, 3);
                resources.SetValue(Program.Create("SourceResourceDto", "uid_z", "z/large.js", 9000, 50), 0);
                resources.SetValue(Program.Create("SourceResourceDto", "uid_a", "a/small.js", 100, 5), 1);
                resources.SetValue(Program.Create("SourceResourceDto", "uid_b", "b/medium.js", 5000, 20), 2);
                source.GetType().GetField("_resources", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(source, resources);
                source.GetType().GetMethod("RenderRows", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(source, null);

                Program.Pump(Task.Delay(250));
                var list = (ListBox)Program.Field(source, "_list");
                var sort = (ComboBox)Program.Field(source, "_sort");
                if (FirstPath() != "z/large.js")
                    throw new Exception(
                        "Source documents are not sorted by size by default.");

                sort.SelectedIndex = 1;
                if (FirstPath() != "a/small.js")
                    throw new Exception(
                        "Alphabetical source sorting failed.");

                ((TextBox)Program.Field(source, "_filter")).Text = "medium";
                Program.Pump(Task.Delay(75));
                if (FirstPath() != "b/medium.js")
                    throw new Exception(
                        "Source filtering did not compose with sorting.");

                Program.Pump(Task.Delay(150));
                var view = menu.GetVisualDescendants().OfType<Button>().Single(item => AutomationProperties.GetName(item)?.StartsWith("View b/medium.js", StringComparison.Ordinal) == true);
                view.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (viewed != "uid_b" || selected != null)
                    throw new Exception(
                        "View source did not route independently from uploading.");

                ((TextBox)Program.Field(source, "_filter")).Text = "";
                Program.Pump(Task.Delay(150));
                if (menu.GetVisualDescendants().OfType<Button>().Any(item => AutomationProperties.GetName(item) == "Post Game Studio reference documents"))
                    throw new Exception(
                        "Source must not offer a separate reference upload.");

                var filter = (TextBox)Program.Field(source, "_filter");
                var sortPoint = sort.TranslatePoint(default, menu)!.Value;
                var filterPoint = filter.TranslatePoint(default, menu)!.Value;

                if (Math.Abs(sortPoint.X + sort.Bounds.Width - filterPoint.X - filter.Bounds.Width) > 1)
                    throw new Exception(
                        "Source sorting must align with the filter's right edge.");

                list.SelectedItem = list.ItemsSource!.Cast<object>().First();
                list.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });

                if (selected != "uid_a" || viewed != "uid_b")
                    throw new Exception(
                        "Normal source uploading must remain independent from View.");

                using var image = new RenderTargetBitmap(new PixelSize((int)menu.Bounds.Width, (int)menu.Bounds.Height));
                image.Render(menu);
                image.Save(Path.Combine(AppContext.BaseDirectory, "source-dropdown.png"));
                Console.WriteLine("PASS Native Source layout, sorting/filtering and independent View/upload actions without a reference button.");

                string FirstPath()
                {
                    var item = list.ItemsSource!.Cast<object>().First();

                    return (string)item.GetType().GetProperty("Path")!.GetValue(item)!;
                }

                VerifyDropdownPassThrough();
                if (includeScreenshot)
                    VerifyScreenshotToggle();
            }
            finally
            {
                window.Close();
            }
        }

        private static void VerifyDropdownPassThrough()
        {
            var menu = new TextBlock { Text = "Menu contents" };
            var dropdown = (Button)Program.Create("StudioDropdownView", "Fixture menu", menu, 300d, null!);
            var popup = (Popup)Program.Field(dropdown, "_popup");
            var outside = new Button { Content = "Outside action", HorizontalAlignment = HorizontalAlignment.Left };
            var calls = 0;
            outside.Click += (_, _) => calls++;
            var layout = new StackPanel { Spacing = 100 };
            layout.Children.Add(dropdown);
            layout.Children.Add(outside);
            var window = new Window { Width = 600, Height = 500, Content = layout, Position = new PixelPoint(-3000, 40), ShowActivated = false };

            try
            {
                window.Show();
                dropdown.GetType().GetMethod("OpenMenu")!.Invoke(dropdown, null);
                Program.Pump(Task.Delay(100));
                if (popup.IsOpen == false || ReferenceEquals(popup.OverlayInputPassThroughElement, window) == false)
                    throw new Exception("The whole application must remain available beneath the dropdown.");

                using var mouse = (IDisposable)Activator.CreateInstance(typeof(MouseDevice), BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                    null, new object?[] { null }, null)!;

                var inputType = typeof(MouseDevice).Assembly.GetType("Avalonia.Input.InputManager", true)!;
                var input = inputType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
                var point = outside.TranslatePoint(new Point(15, 15), window)!.Value;
                foreach (var kind in new[] { RawPointerEventType.Move, RawPointerEventType.LeftButtonDown, RawPointerEventType.LeftButtonUp })
                {
                    var modifiers = kind == RawPointerEventType.LeftButtonDown
                        ? RawInputModifiers.LeftMouseButton
                        : RawInputModifiers.None;

                    var raw = Activator.CreateInstance(typeof(RawPointerEventArgs), BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                        null, new object[] { mouse, 1000UL, window, kind, point, modifiers }, null)!;

                    inputType.GetMethod("ProcessInput", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(input, new[] { raw });
                    Program.Pump(Task.Delay(20));
                    if (kind == RawPointerEventType.Move
                        && (window.InputHitTest(point) is not Visual hit || (ReferenceEquals(outside, hit) == false && outside.IsVisualAncestorOf(hit) == false) || popup.IsOpen == false))
                        throw new Exception("Outside hit: " + window.InputHitTest(point)?.GetType().Name + "; open=" + popup.IsOpen);
                }
                if (popup.IsOpen || calls != 1)
                    throw new Exception("A single outside click must close the dropdown and activate its target exactly once.");

                Console.WriteLine("PASS Dropdown preserves outside hover and closes while activating the first outside click.");
            }
            finally
            {
                window.Close();
            }
        }

        private static void VerifyScreenshotToggle()
        {
            var main = Program.Create("MainWindowView");
            var bar = (Control)Program.Field(main, "_postingBar");
            var toggle = (ToggleButton)Program.Field(main, "_screenshot");
            bar.GetType().GetMethod("SetAvailability")!.Invoke(bar, new object[] { true, true });
            if (bar.Parent is Panel parent)
                parent.Children.Remove(bar);

            var window = new Window { Width = 800, Height = 110, ShowActivated = false, Position = new PixelPoint(-3000, 650), Content = bar };
            window.Show();

            try
            {
                Program.Pump(Task.Delay(100));
                if (toggle.IsChecked != true || toggle.GetVisualDescendants().OfType<Viewbox>().Any() == false)
                    throw new Exception(
                        "Project screenshot selection must start on and contain only its camera icon.");

                var click = typeof(ToggleButton).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!;
                foreach (var width in new[] { 800, 520 })
                {
                    window.Width = width;

                    window.Height = width == 800
                        ? 110
                        : 170;

                    foreach (var enabled in new[] { true, false })
                    {
                        Program.Pump(Task.Delay(100));
                        if (toggle.IsChecked != enabled)
                            throw new Exception(
                                "Camera button did not toggle screenshot upload selection.");

                        var cameraPoint = toggle.TranslatePoint(default, bar)!.Value;
                        if (cameraPoint.X < 0 || cameraPoint.X + toggle.Bounds.Width > bar.Bounds.Width
                            || toggle.CornerRadius != new CornerRadius(8))
                            throw new Exception(
                                "The standalone camera must remain rounded and inside the attachment row.");

                        using var image = new RenderTargetBitmap(new PixelSize((int)bar.Bounds.Width, (int)bar.Bounds.Height));
                        image.Render(bar);
                        image.Save(Path.Combine(AppContext.BaseDirectory, "project-screenshot-" + width + "-" + enabled + ".png"));
                        click.Invoke(toggle, null);
                    }
                }

                Console.WriteLine("PASS Camera-only Project screenshot button starts on and toggles with visible checked state.");
            }
            finally
            {
                window.Close();
                ((Window)main).Close();
            }
        }
    }
}
