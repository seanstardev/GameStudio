using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class ThemeChecks
    {
        private static readonly Type Theme = Assembly.Load("GameStudio.App").GetType("GameStudio.App.StudioTheme")!;

        public static void Run()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "theme-fixture-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(root);

            try
            {
                var settings = Program.Create("AppSettings", Path.Combine(root, "Workspace"));
                Check((string)Call(settings, "LoadTheme")! == "Default", "Missing theme defaults to Default");
                Call(settings, "SaveLastAgent", "fixture-agent");
                Call(settings, "SaveTheme", "Forest");
                Check((string)Call(Program.Create("AppSettings", Path.Combine(root, "Workspace")), "LoadTheme")! == "Forest", "Theme survives a fresh settings instance");
                Check((string)Call(settings, "LoadLastAgent")! == "fixture-agent", "Theme writes preserve other settings");
                var document = XDocument.Load(Path.Combine(root, "Workspace", "settings.xml"));
                document.Root!.SetElementValue("Theme", "Retired theme");
                document.Save(Path.Combine(root, "Workspace", "settings.xml"));
                Check((string)Call(settings, "LoadTheme")! == "Default", "Unknown stored themes fall back without affecting other settings");
                document.Root!.SetElementValue("Theme", "Midnight");
                document.Save(Path.Combine(root, "Workspace", "settings.xml"));
                Check((string)Call(settings, "LoadTheme")! == "Midnight", "Midnight remains selectable");
                document.Root!.SetElementValue("Theme", "Default");
                document.Save(Path.Combine(root, "Workspace", "settings.xml"));
                Check((string)Call(settings, "LoadTheme")! == "Midnight", "Legacy Default retains its blue palette");
                Call(settings, "SaveTheme", "Default");
                Check(XDocument.Load(Path.Combine(root, "Workspace", "settings.xml")).Root!.Element("Theme")!.Value == "Graphite", "Default preserves the existing Graphite settings key");
                Check((string)Call(settings, "LoadTheme")! == "Default", "Graphite displays as Default after reopening");
                Highlights();
                VerifyPalette();
                VerifyWrapperPalettes();
                VerifyBranding();
                VerifyToolbar(settings);
                VerifyBrowser();
                VerifyWrapper(root);
            }
            finally
            {
                Select("Default");
                if (Path.GetFullPath(root).StartsWith(Path.GetFullPath(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase) == false)
                    throw new InvalidOperationException(
                        "Theme fixture cleanup escaped its directory.");
                FixtureFolders.Delete(root);
            }
        }

        public static void Highlights()
        {
            var files = new ListBox { ItemsSource = new[] { "selection.txt", "index.html" }, SelectedIndex = 0 };
            var input = new TextBox { Text = "Selected text", SelectionEnd = 8 };
            var check = new CheckBox { Content = "Checked", IsChecked = true };
            var progress = new ProgressBar { Value = 65 };
            var box = new ComboBoxItem { Content = "Selected option", IsSelected = true };

            var window = new Window
            {
                Width = 320, Height = 300, ShowActivated = false, Position = new PixelPoint(-3000, 30),
                Content = new StackPanel { Spacing = 8, Children = { files, input, check, box, progress } }
            };

            try
            {
                window.Show();
                foreach (var name in (IEnumerable<string>)Theme.GetProperty("Names")!.GetValue(null)!)
                {
                    Select(name);
                    Program.Pump(Task.Delay(120));
                    using var image = new RenderTargetBitmap(new PixelSize(320, 300));
                    image.Render(window);
                    image.Save(Path.Combine(AppContext.BaseDirectory, "highlights-" + name + ".png"));
                    var row = (ListBoxItem)files.ContainerFromIndex(0)!;
                    CheckSelected(row);
                    CheckSelected(box);
                    Check(check.GetVisualDescendants().OfType<Border>().Any(border => border.Background == Brush("#204866")),
                        name + " checked fill");
                    foreach (var item in new Control[] { row, box })
                    {
                        var states = (IPseudoClasses)item.Classes;
                        states.Set(":pointerover", true);
                        Check(Fill(item) == Brush("#28597B"), name + " selected hover " + item.GetType().Name + " " + Fill(item));
                        states.Set(":pressed", true);
                        Check(Fill(item) == Brush("#316689"), name + " selected press " + item.GetType().Name + " " + Fill(item));
                        states.Set(":pressed", false);
                        states.Set(":pointerover", false);
                    }
                    Check(input.SelectionBrush == Brush("#316689") && progress.Foreground == Brush("#65C6ED"), name + " selection and progress");
                }
            }
            finally
            {
                window.Close();
                Select("Default");
            }
        }

        internal static void CheckSelected(Control item)
            => Check(Fill(item) == Brush("#204866"), item.GetType().Name + " uses live selected fill");

        private static IBrush? Fill(Control item)
            => item.GetVisualDescendants().OfType<ContentPresenter>().Single(view => view.TemplatedParent == item).Background;

        public static void RunBackColours()
        {
            var styles = Theme.Assembly.GetType("GameStudio.App.ActionButtonStyle")!;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
            var normal = (Button)styles.GetMethod("CreateBack")!.Invoke(null, new object[] { "BackColourDefault" })!;
            var hover = (Button)styles.GetMethod("CreateBack")!.Invoke(null, new object[] { "BackColourHover" })!;
            var pressed = (Button)styles.GetMethod("CreateBack")!.Invoke(null, new object[] { "BackColourPressed" })!;
            ((IPseudoClasses)hover.Classes).Set(":pointerover", true);
            ((IPseudoClasses)pressed.Classes).Set(":pressed", true);
            row.Children.Add(normal);
            row.Children.Add(hover);
            row.Children.Add(pressed);
            var frame = new Border { Child = row, Padding = new Thickness(24), Background = Brush("#101E30") };
            var window = new Window { Content = frame, Width = 430, Height = 105, Position = new PixelPoint(-3000, 30), ShowActivated = false };

            try
            {
                window.Show();
                foreach (var name in (IEnumerable<string>)Theme.GetProperty("Names")!.GetValue(null)!)
                {
                    Select(name);
                    Program.Pump(Task.Delay(50));
                    foreach (var button in row.Children.OfType<Button>())
                    {
                        var fill = ((ISolidColorBrush)Fill(button)!).Color;
                        Check(button.Background == Brush("#182437"), name + " Back uses the regular theme fill");
                        var ink = ((ISolidColorBrush)button.Foreground!).Color;
                        var contrast = (Luminance(ink) + 0.05) / (Luminance(fill) + 0.05);
                        Check(contrast >= 4.5, name + " Back text contrast: " + contrast.ToString("F2"));
                    }
                    using var image = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height));
                    image.Render(window);
                    image.Save(Path.Combine(AppContext.BaseDirectory, "back-" + name.ToLowerInvariant() + ".png"));
                }
            }
            finally
            {
                window.Close();
                Select("Default");
            }

            static double Luminance(Color colour)
            {
                static double Channel(byte channel)
                {
                    var value = channel / 255d;

                    return value <= 0.04045
                        ? value / 12.92
                        : Math.Pow((value + 0.055) / 1.055, 2.4);
                }

                return 0.2126 * Channel(colour.R) + 0.7152 * Channel(colour.G) + 0.0722 * Channel(colour.B);
            }
        }

        private static void VerifyPalette()
        {
            Select("Default");
            var surface = Brush("#0B121D");
            var initial = surface.Color;
            var status = Brush("#245A3D");
            var green = status.Color;
            Select("Forest");
            Check(surface.Color != initial && ReferenceEquals(surface, Brush("#0B121D")), "Existing shared brushes change live without replacing views");
            Check(status.Color == green, "Theme changes preserve semantic green actions");
            var css = (string)Theme.GetMethod("Css")!.Invoke(null, new object[] { "body{background:#0B121D;color:#ffffff;outline:#0B121D80}" })!;
            Check(css.Contains("#0B121D", StringComparison.Ordinal) == false && css.Contains("#FFFFFF", StringComparison.Ordinal) && css.Contains("80}", StringComparison.Ordinal),
                "Wrapper colour mapping preserves white and CSS alpha");
            Select("Default");
            Check(surface.Color == initial, "Returning to Default restores the exact original colour");
        }

        private static void VerifyWrapperPalettes()
        {
            var snapshots = new List<object>();
            long previous = -1;
            foreach (var name in (IEnumerable<string>)Theme.GetProperty("Names")!.GetValue(null)!)
            {
                Select(name);
                var snapshot = Theme.GetProperty("Wrapper")!.GetValue(null)!;
                var version = (long)snapshot.GetType().GetProperty("Version")!.GetValue(snapshot)!;
                Check(version > previous, "Wrapper palette revision advances for " + name);
                snapshots.Add(snapshot);
                previous = version;
            }

            var json = JsonSerializer.Serialize(snapshots, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "wrapper-theme-palettes.json"), json);
            Select("Default");
        }

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr parameter, IntPtr data);

        [StructLayout(LayoutKind.Sequential)]
        private struct IconInfo
        {
            public int IsIcon;
            public int HotspotX;
            public int HotspotY;
            public IntPtr Mask;
            public IntPtr Colour;
        }

        [DllImport("user32.dll")]
        private static extern bool GetIconInfo(IntPtr icon, out IconInfo info);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr window);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetricsForDpi(int index, uint dpi);

        [DllImport("gdi32.dll")]
        private static extern int GetBitmapBits(IntPtr bitmap, int length, [Out] byte[] pixels);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr handle);

        private static void VerifyWindowIcons(IntPtr window, Color disc)
        {
            var dpi = GetDpiForWindow(window);
            foreach (var (slot, metric) in new[] { (0, 49), (1, 11) })
            {
                var size = GetSystemMetricsForDpi(metric, dpi);
                var icon = SendMessage(window, 0x007F, slot, 0);
                Check(GetIconInfo(icon, out var info), "Windows returned the native icon");

                try
                {
                    // Windows reports the centre of an icon as its hotspot.
                    Check(info.HotspotX == size / 2 && info.HotspotY == size / 2,
                        $"Windows icon slot {slot} is rendered at {size}px for {dpi} DPI");
                    var pixels = new byte[size * size * 4];
                    Check(GetBitmapBits(info.Colour, pixels.Length, pixels) == pixels.Length, "Native icon has a complete colour bitmap");
                    var offset = (size + size / 2) * 4;
                    // The top of the 16px disc is inside the Lanczos filter's edge footprint.
                    Check(pixels[offset + 3] == 255 && Math.Abs(pixels[offset] - disc.B) <= 3
                        && Math.Abs(pixels[offset + 1] - disc.G) <= 3 && Math.Abs(pixels[offset + 2] - disc.R) <= 3,
                        "Native icon uses the current disc colour");
                    Check(Enumerable.Range(0, size * size).Any(index => pixels[index * 4 + 3] is > 0 and < 255),
                        "Native icon retains antialiased edges");
                }
                finally
                {
                    DeleteObject(info.Colour);
                    DeleteObject(info.Mask);
                }
            }
        }

        private static void VerifyBranding()
        {
            var landing = (Control)Program.Create("LandingPageView");
            var window = new Window { Content = landing, Width = 600, Height = 240, Position = new PixelPoint(-3000, 20), ShowActivated = false };
            window.Show();

            try
            {
                var logo = landing.GetVisualDescendants().OfType<Image>().First();
                var handle = window.TryGetPlatformHandle()!.Handle;
                var original = logo.Source;
                var apply = Theme.GetMethod("ApplyPalette")!;
                var random = new Random(1847);

                foreach (var hue in new[] { random.Next(10, 80), random.Next(120, 180) })
                {
                    var previous = logo.Source;
                    var small = SendMessage(handle, 0x007F, 0, 0);
                    var large = SendMessage(handle, 0x007F, 1, 0);
                    Func<Color, Color> palette = colour => new HslColor(1, hue, .8, colour.ToHsl().L).ToRgb();
                    apply.Invoke(null, new object[] { "Runtime", palette });
                    Program.Pump(Task.Delay(40));
                    Check(logo.Source is DrawingImage && logo.Source != previous, "Live SVG refreshed for runtime hue " + hue);
                    Check(small != 0 && large != 0 && small != SendMessage(handle, 0x007F, 0, 0) && large != SendMessage(handle, 0x007F, 1, 0),
                        "Windows refreshed both native icon sizes for runtime hue " + hue);
                    var group = (DrawingGroup)((DrawingImage)logo.Source!).Drawing!;
                    var disc = (ISolidColorBrush)((GeometryDrawing)group.Children[1]).Brush!;
                    Check(disc.Color == palette(Color.Parse("#1C3044")), "SVG uses the supplied runtime colours");
                    var next = new Window { Position = new PixelPoint(-3000, 20), ShowActivated = false };
                    next.Show();
                    VerifyWindowIcons(handle, disc.Color);
                    VerifyWindowIcons(next.TryGetPlatformHandle()!.Handle, disc.Color);
                    next.Close();
                }

                Select("Default");
                VerifyWindowIcons(handle, Brush("#1C3044").Color);
                var night = (DrawingGroup)((DrawingImage)logo.Source!).Drawing!;
                Check(logo.Source != original && ((ISolidColorBrush)((GeometryDrawing)night.Children[1]).Brush!).Color == Brush("#1C3044").Color,
                    "Returning to Default restores the Default disc");
                var letters = night.Children.OfType<DrawingGroup>().SelectMany(group => group.Children).OfType<GeometryDrawing>().ToArray();
                Check(letters.Length == 2 && letters.All(letter => ((ISolidColorBrush)letter.Brush!).Color == Brush("#DCE7F7").Color),
                    "Default uses its themed lettering");
            }
            finally
            {
                window.Close();
                Select("Default");
            }
        }

        private static void VerifyToolbar(object settings)
        {
            var main = (Window)Program.Create("MainWindowView");
            Program.Set(main, "_settings", settings);
            var frame = (Border)Program.Field(main, "_toolbarFrame");
            var posting = (Control)Program.Field(main, "_postingBar");
            ((Panel)frame.Parent!).Children.Remove(frame);
            var rows = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), RowSpacing = 16 };
            rows.Children.Add(frame);
            Grid.SetRow(posting, 1);
            rows.Children.Add(posting);

            var sample = new Border
            {
                Background = Brush("#14253A"), BorderBrush = Brush("#33465F"), BorderThickness = new Thickness(1),
                Padding = new Thickness(20), CornerRadius = new CornerRadius(8),
                Child = new TextBlock { Text = "Studio surfaces, controls and outlines", Foreground = Brush("#DCE7F7") }
            };

            Grid.SetRow(sample, 2);
            rows.Children.Add(sample);
            var content = new Border { Background = Brush("#0B121D"), Padding = new Thickness(12), Child = rows };

            var window = new Window
            {
                Width = 1200, Height = 250, Content = content, ShowActivated = false,
                FontFamily = main.FontFamily, FontSize = main.FontSize,
                Position = new PixelPoint(-3000, 20)
            };

            var selector = (ComboBox)Program.Field(main, "_theme");
            selector.IsEnabled = true;
            var path = (TextBlock)Program.Field(main, "_folderLabel");
            path.Text = @"C:\Sample\StudioLab";
            window.Show();

            try
            {
                var menu = window.GetVisualDescendants().OfType<Button>().Single(button =>
                    Avalonia.Automation.AutomationProperties.GetAutomationId(button) == "StudioMenu");

                var flyout = (Flyout)menu.Flyout!;
                flyout.ShowAt(menu);
                Program.Pump(Task.Delay(180));
                Check(selector.Focusable, "Menu theme choice is keyboard accessible");
                var original = selector.SelectedIndex;
                foreach (var key in new[] { Avalonia.Input.Key.Up, Avalonia.Input.Key.Down })
                {
                    var press = new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = key };
                    selector.RaiseEvent(press);
                    Check(press.Handled && selector.SelectedIndex == original,
                        "Closed theme selector ignores " + key + " without changing theme");
                }

                foreach (var name in new[] { "Default", "Midnight", "Forest", "Plum", "Ocean", "Copper", "Rose", "Default" })
                {
                    selector.SelectedItem = name;
                    Program.Pump((Task)Program.Field(main, "_themeWriteTask"));
                    Program.Pump(Task.Delay(60));
                    Check((string)Theme.GetProperty("Name")!.GetValue(null)! == name, "Toolbar switches to " + name);
                    Check((string)Call(settings, "LoadTheme")! == name, "Toolbar persists " + name);
                    Check(flyout.IsOpen && selector.IsEffectivelyVisible && selector.Bounds.Width > 0
                        && ((Control)flyout.Content!).GetVisualDescendants().Contains(selector),
                        "Theme choice remains in the Studio menu");
                    var selectedText = selector.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == name && text.IsEffectivelyVisible);
                    var selectedCentre = selectedText.TranslatePoint(new Point(selectedText.Bounds.Width / 2, 0), selector)!.Value.X;
                    Check(Math.Abs(selectedCentre - selector.Bounds.Width / 2) <= 1,
                        "Selected theme text is centred across the whole dropdown for " + name);
                    VerifyPicker(selector, name);
                    Check(ComposedAlignmentChecks.Audit(selector, "theme-picker-" + name) == 0,
                        "Theme icon and caption ink align for " + name);
                    selector.IsDropDownOpen = true;
                    Program.Pump(Task.Delay(30));
                    var themeItems = selector.GetRealizedContainers().OfType<ComboBoxItem>().ToArray();
                    Check(themeItems.Length == 7, "All seven theme dropdown items are rendered");
                    foreach (var item in themeItems)
                    {
                        var text = item.GetVisualDescendants().OfType<TextBlock>().Single();
                        var centre = text.TranslatePoint(new Point(text.Bounds.Width / 2, 0), item)!.Value.X;
                        Check(Math.Abs(centre - item.Bounds.Width / 2) <= 1,
                            "Theme dropdown item is centred: " + item.Content);
                    }
                    selector.IsDropDownOpen = false;
                    using var image = new RenderTargetBitmap(new PixelSize(1200, 250));
                    image.Render(content);
                    image.Save(Path.Combine(AppContext.BaseDirectory, "theme-" + name + ".png"));
                }
                foreach (var width in new[] { 800, 1280 })
                {
                    window.Width = width;
                    Program.Pump(Task.Delay(60));
                    VerifyPicker(selector, "width-" + width);
                    Check(ComposedAlignmentChecks.Audit(selector, "theme-picker-width-" + width) == 0,
                        "Theme picker retains painted alignment after resizing to " + width);
                }
            }
            finally
            {
                window.Close();
                main.Close();
            }
        }

        private static void VerifyPicker(ComboBox selector, string label)
        {
            var icon = selector.GetVisualDescendants().OfType<Viewbox>().Single(control =>
                Avalonia.Automation.AutomationProperties.GetAutomationId(control) == "ThemePickerIcon");

            var caption = selector.GetVisualDescendants().OfType<TextBlock>().Single(control =>
                Avalonia.Automation.AutomationProperties.GetAutomationId(control) == "ThemePickerCaption");

            var arrow = selector.GetVisualDescendants().OfType<PathIcon>().Single(control => control.Name == "DropDownGlyph");
            var iconCentre = icon.TranslatePoint(new Point(icon.Bounds.Width / 2, 0), selector)!.Value.X;
            var arrowCentre = arrow.TranslatePoint(new Point(arrow.Bounds.Width / 2, 0), selector)!.Value.X;
            var captionBounds = new Rect(caption.TranslatePoint(default, selector)!.Value, caption.Bounds.Size);
            Check(Math.Abs(iconCentre + arrowCentre - selector.Bounds.Width) <= 0.5,
                "Theme icon balances the dropdown arrow: " + label);
            Check(Math.Abs(captionBounds.Center.X - selector.Bounds.Width / 2) <= 0.5,
                "Theme caption remains centred between equal edge slots: " + label);
            Check(captionBounds.Left > iconCentre && captionBounds.Right < arrowCentre,
                "Theme caption is separated from its icon and arrow: " + label);
            Check(caption.GetType().Name == "StudioCaptionView", "Theme selection uses the shared caption renderer");
        }

        private static void VerifyBrowser()
        {
            Select("Forest");
            var browser = (Control)Program.Create("BrowserView", "theme-browser-" + Guid.NewGuid().ToString("N"));
            var owner = new Window { Width = 640, Height = 400, Content = browser, Position = new PixelPoint(-3000, 20), ShowActivated = false };
            owner.Show();

            try
            {
                Program.Pump((Task)browser.GetType().GetProperty("WhenInitialized")!.GetValue(browser)!, 30);
                var controller = (CoreWebView2Controller)Program.Field(browser, "_controller");
                var expected = (Color)Theme.GetProperty("Background")!.GetValue(null)!;
                Check(controller.DefaultBackgroundColor.R == expected.R && controller.DefaultBackgroundColor.G == expected.G
                    && controller.DefaultBackgroundColor.B == expected.B, "New WebView2 controllers start with the current theme background");
                Select("Plum");
                expected = (Color)Theme.GetProperty("Background")!.GetValue(null)!;
                Check(controller.DefaultBackgroundColor.R == expected.R && controller.DefaultBackgroundColor.G == expected.G
                    && controller.DefaultBackgroundColor.B == expected.B, "Existing WebView2 backgrounds follow live theme changes");
            }
            finally
            {
                Call(browser, "CloseBrowser");
                owner.Close();
            }
        }

        private static void VerifyWrapper(string root)
        {
            Select("Forest");
            var files = Program.Create("ProjectFilesProxy", root, true);
            var browser = (Control)Program.Create("BrowserView", "theme-wrapper-" + Guid.NewGuid().ToString("N"));
            var content = Program.Create("StudioContent", root);
            var uri = (Uri)content.GetType().GetProperty("IndexUri")!.GetValue(content)!;
            browser.GetType().GetMethod("EnableProjectBridge")!.Invoke(browser, new object?[] { files, content, null });
            var owner = new Window { Width = 640, Height = 400, Content = browser, Position = new PixelPoint(-3000, 20), ShowActivated = false };
            owner.Show();

            try
            {
                Program.Pump((Task)browser.GetType().GetProperty("WhenInitialized")!.GetValue(browser)!, 30);
                var core = ((CoreWebView2Controller)Program.Field(browser, "_controller")).CoreWebView2;
                Call(browser, "Navigate", uri);
                WaitForBackground(core);
                var initialTheme = core.ExecuteScriptAsync("document.documentElement.dataset.studioTheme");
                Program.Pump(initialTheme);
                Check(JsonSerializer.Deserialize<string>(initialTheme.Result) == "Forest", "Startup applies the selected wrapper theme");

                var childFixture = core.ExecuteScriptAsync(
                    "(() => { const frame = document.createElement('iframe'); frame.id = 'theme-isolation';"
                    + " frame.srcdoc = \"<body style='background:#0B121D'>Keep game colours\"; document.body.append(frame); })()");

                Program.Pump(childFixture);
                Program.Pump(Task.Delay(100));
                var page = Program.Field(browser, "_responsePageVersion");
                Select("Plum");
                WaitForBackground(core);
                Check(Equals(page, Program.Field(browser, "_responsePageVersion")), "Changing theme recolours the wrapper without navigating or reloading its game");
                var child = core.ExecuteScriptAsync("getComputedStyle(document.querySelector('#theme-isolation').contentDocument.body).backgroundColor");
                Program.Pump(child);
                Check(JsonSerializer.Deserialize<string>(child.Result) == "rgb(11, 18, 29)", "The game iframe retains its own colours");
                Select("Ocean");
                Select("Default");
                WaitForBackground(core);
                var latestTheme = core.ExecuteScriptAsync("document.documentElement.dataset.studioTheme");
                Program.Pump(latestTheme);
                Check(JsonSerializer.Deserialize<string>(latestTheme.Result) == "Default", "Rapid live selections finish on the latest theme");

                Program.Pump((Task)Call(browser, "SetProjectActiveAsync", false)!);
                Select("Copper");
                Program.Pump((Task)Call(browser, "SetProjectActiveAsync", true)!);
                WaitForBackground(core);
                Check(Equals(page, Program.Field(browser, "_responsePageVersion")), "Reactivating a tab updates its theme without navigation");
            }
            finally
            {
                Call(browser, "CloseBrowser");
                owner.Close();
            }
        }

        private static void WaitForBackground(CoreWebView2 core)
        {
            var mapped = (string)Theme.GetMethod("Css")!.Invoke(null, new object[] { "#020617" })!;
            var colour = Color.Parse(mapped);
            var expected = "rgb(" + colour.R + ", " + colour.G + ", " + colour.B + ")";
            for (var attempt = 0; attempt < 100; attempt++)
            {
                var reading = core.ExecuteScriptAsync("document.body && getComputedStyle(document.body).backgroundColor");
                Program.Pump(reading);
                if (JsonSerializer.Deserialize<string>(reading.Result) == expected)
                {
                    Check(true, "Trusted wrapper uses the selected " + Theme.GetProperty("Name")!.GetValue(null) + " colours");

                    return;
                }
                Program.Pump(Task.Delay(30));
            }

            throw new InvalidOperationException(
                "Wrapper theme was not applied.");
        }

        internal static SolidColorBrush Brush(string colour)
            => (SolidColorBrush)Theme.GetMethod("Brush")!.Invoke(null, new object[] { colour })!;

        private static void Select(string name)
            => Theme.GetMethod("Select")!.Invoke(null, new object[] { name });

        private static object? Call(object owner, string method, params object[] arguments)
            => owner.GetType().GetMethod(method)!.Invoke(owner, arguments);

        private static void Check(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }
    }
}
