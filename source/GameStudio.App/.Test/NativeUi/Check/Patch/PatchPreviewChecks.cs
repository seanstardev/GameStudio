using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class PatchPreviewChecks
    {
        public static void Run()
        {
            const string patch = "GAMESTUDIO_DIFF_BEGIN:fixture\n*** Begin Patch\n*** Update File: source/engine.js\n@@\n unchanged();\n-old();\n+new();\n*** Add File: source/animation.js\n+export function animate() {\n+  return true;\n+}\n*** Update File: source/engine.js\n@@\n+second();\n*** End Patch\nGAMESTUDIO_DIFF_END:fixture";
            var assembly = Assembly.Load("GameStudio.App");
            var reader = assembly.GetType("GameStudio.App.PatchPreviewReader", true)!;
            var parse = reader.GetMethod("Parse")!;
            var files = (Array)parse.Invoke(null, new object[] { patch })!;
            Check(files.Length == 2, "Repeated file operations share one file index, in first appearance order");
            Check(Value(files.GetValue(0)!, "Path") == "source/engine.js", "First file is engine.js");
            var firstLines = ((IEnumerable)files.GetValue(0)!.GetType().GetProperty("Lines")!.GetValue(files.GetValue(0))!).Cast<object>().ToArray();
            Check(firstLines.Any(line => Value(line, "Text") == "+second();"), "Later hunks remain in their file");
            Check(firstLines.All(line => Value(line, "Text").Contains("GAMESTUDIO_DIFF_", StringComparison.Ordinal) == false
                && Value(line, "Text") is not ("*** Begin Patch" or "*** End Patch")), "Code excludes routing and patch bookends");
            Check(firstLines.Single(line => Value(line, "Text") == "-old();").GetType().GetProperty("Instruction")!.GetValue(firstLines.Single(line => Value(line, "Text") == "-old();"))!.Equals("remove"), "V4A removals retain their instruction");
            var aider = (Array)parse.Invoke(null, new object[] { "source/a.js\n<<<<<<< SEARCH\n+literal source\n*** Begin Patch\nGAMESTUDIO_DIFF_END:literal\n=======\n-literal replacement\n>>>>>>> REPLACE" })!;
            var aiderLines = ((IEnumerable)aider.GetValue(0)!.GetType().GetProperty("Lines")!.GetValue(aider.GetValue(0))!).Cast<object>().ToArray();
            Check(aiderLines.Any(line => Value(line, "Text") == "+literal source" && Value(line, "Instruction") == "remove")
                && aiderLines.Any(line => Value(line, "Text") == "-literal replacement" && Value(line, "Instruction") == "add"), "Aider colours follow SEARCH/REPLACE sections rather than literal source prefixes");

            Check(aiderLines.Any(line => Value(line, "Text") == "*** Begin Patch" && Value(line, "Instruction") == "remove")
                && aiderLines.Any(line => Value(line, "Text") == "GAMESTUDIO_DIFF_END:literal"), "Bookend-like literal source inside SEARCH remains source content");

            var fixture = Path.Combine(AppContext.BaseDirectory, "preview-fixture");
            Directory.CreateDirectory(Path.Combine(fixture, "logs"));

            var record = new
            {
                format = "scg.rejected-patch.v1", provider = "Meta AI", project = "Willowmere", activityId = "preview-activity",
                diffId = "routing-id", patches = new[] { new { storage = "saved", receivedText = "unrelated received envelope", validatedText = patch, validatedTextIsReceived = false } }
            };

            var path = Path.Combine(fixture, "logs", "log-rejected-fixture.txt");
            File.WriteAllText(path, JsonSerializer.Serialize(record));
            var model = Program.Create("DiffActivityModel");
            model.GetType().GetMethod("Begin")!.Invoke(model, new object[] { "preview-activity", "Meta AI", "Willowmere", "Improve the rocks and animation without changing the village." });
            var state = model.GetType().GetMethod("SetState")!;
            state.Invoke(model, new object[] { "preview-activity", Enum.Parse(state.GetParameters()[1].ParameterType, "Rejected"), "Patch rejected: source/engine.js block 1. Context does not match. · logs/log-rejected-fixture.txt" });
            var activity = ((IEnumerable)model.GetType().GetMethod("Snapshot")!.Invoke(model, null)!).Cast<object>().Single();
            var log = Program.Create("AppLog", fixture);
            var load = reader.GetMethod("ReadAsync")!;
            var task = (Task)load.Invoke(null, new[] { log, activity, null })!;
            Program.Pump(task);
            Check(((Array)task.GetType().GetProperty("Result")!.GetValue(task)!).Length == 2, "Only the actual validated body loads from matching activity evidence");
            File.WriteAllText(path, JsonSerializer.Serialize(new { format = "scg.rejected-patch.v1", provider = "Other", project = "Willowmere" }));
            task = (Task)load.Invoke(null, new[] { log, activity, null })!;
            Program.Pump(task);
            Check(((Array)task.GetType().GetProperty("Result")!.GetValue(task)!).Length == 0, "Other-agent evidence is not displayed");
            File.Delete(path);
            task = (Task)load.Invoke(null, new[] { log, activity, null })!;
            Program.Pump(task);
            Check(((Array)task.GetType().GetProperty("Result")!.GetValue(task)!).Length == 0, "Expired evidence has an honest empty state");
            File.WriteAllText(path, JsonSerializer.Serialize(record));

            var source = new Border();
            var logProperty = (AvaloniaProperty)assembly.GetType("GameStudio.App.PatchCodeView", true)!.GetField("LogProperty")!.GetValue(null)!;
            var owner = new Window { Width = 1540, Height = 920, Content = source, Position = new PixelPoint(-3000, 30), ShowActivated = false };
            owner.SetValue(logProperty, log);
            owner.Show();

            try
            {
                Program.Pump(Task.Delay(60));
                var opening = (Task)assembly.GetType("GameStudio.App.ActivityDetailsView", true)!.GetMethod("ShowAsync")!.Invoke(null, new[] { source, activity, null })!;
                Program.Pump(Task.Delay(200));
                var dialog = owner.OwnedWindows.Single();
                OverlayLoadingChecks.WaitReady(dialog);
                var surface = dialog.GetVisualDescendants().OfType<Border>().Single(item => AutomationProperties.GetAutomationId(item) == "ActivityDetailsSurface");
                var index = dialog.GetVisualDescendants().OfType<ListBox>().Single(item => AutomationProperties.GetAutomationId(item) == "PatchFileIndex");
                var code = dialog.GetVisualDescendants().OfType<ListBox>().Single(item => AutomationProperties.GetAutomationId(item) == "PatchCodeLines");
                Check(surface.Bounds.Width >= 1350, "Overlay is substantially wider");
                Check(index.SelectedIndex == 0, "First file is selected by default");
                Check(((IEnumerable)code.ItemsSource!).Cast<object>().Any(line => Value(line, "Text") == "+new();"), "First-file code is shown");
                Check(((IEnumerable)code.ItemsSource!).Cast<object>().All(line => Value(line, "Text").Contains("animate", StringComparison.Ordinal) == false), "Unselected file code is excluded");
                var colours = code.GetVisualDescendants().OfType<SelectableTextBlock>().ToArray();
                Check(colours.Any(line => line.Text == "+new();" && line.Foreground is ISolidColorBrush colour && colour.Color == Color.Parse("#8EDDA4"))
                    && colours.Any(line => line.Text == "-old();" && line.Foreground is ISolidColorBrush colour && colour.Color == Color.Parse("#F399A5")), "Added and removed lines render green and red");
                Save(dialog, "patch-preview-first.png");
                index.SelectedIndex = 1;
                Program.Pump(Task.Delay(60));
                Check(((IEnumerable)code.ItemsSource!).Cast<object>().Any(line => Value(line, "Text").Contains("animate", StringComparison.Ordinal))
                    && ((IEnumerable)code.ItemsSource!).Cast<object>().All(line => Value(line, "Text") != "+new();"), "File index changes the code without mixing files");
                Save(dialog, "patch-preview-second.png");
                var indexScroll = index.GetVisualDescendants().OfType<ScrollViewer>().Single();
                var shortWidth = indexScroll.Viewport.Width;
                Check(indexScroll.GetVisualDescendants().OfType<ScrollBar>().All(bar => bar.Orientation != Orientation.Vertical || bar.IsVisible == false),
                    "Short file index has no vertical scrollbar");
                var manyFiles = (Array)parse.Invoke(null, new object[] { string.Join("\n", Enumerable.Range(0, 80).Select(number => "*** Update File: source/file-" + number + ".js\n@@\n+new();")) })!;
                index.ItemsSource = manyFiles;
                Program.Pump(Task.Delay(100));
                Check(indexScroll.GetVisualDescendants().OfType<ScrollBar>().Any(bar => bar.Orientation == Orientation.Vertical && bar.IsVisible),
                    "Long file index shows its scrollbar only when needed");
                Check(indexScroll.Viewport.Width < shortWidth - 8, "Scrollbar consumes width so filenames are never covered");
                Save(dialog, "patch-preview-long-index.png");
                var bigPatch = "*** Update File: source/big.js\n@@\n+" + new string('x', 12000) + "\n" + string.Join("\n", Enumerable.Range(0, 10000).Select(number => "+line" + number));
                var bigFiles = (Array)parse.Invoke(null, new object[] { bigPatch })!;
                index.ItemsSource = bigFiles;
                index.SelectedIndex = 0;
                Program.Pump(Task.Delay(100));
                Check(code.GetVisualDescendants().OfType<SelectableTextBlock>().Count() < 150, "Large patches use a bounded number of visible line controls");
                Check(code.GetVisualDescendants().OfType<SelectableTextBlock>().Any(line => line.Text?.EndsWith("[long line clipped in preview]", StringComparison.Ordinal) == true),
                    "Extreme lines have an explicit preview limit");
                Check(((IEnumerable)code.ItemsSource!).Cast<object>().Any(line => Value(line, "Text").Length > 12000), "Preview clipping preserves complete underlying patch lines");
                var codeScroll = code.GetVisualDescendants().OfType<ScrollViewer>().Single();
                codeScroll.Offset = new Vector(1500, 0);
                Program.Pump(Task.Delay(100));
                var longLine = code.GetVisualDescendants().OfType<SelectableTextBlock>().First(line => line.Text?.StartsWith("+xxx", StringComparison.Ordinal) == true);
                var offsetBefore = codeScroll.Offset.X;
                var start = longLine.TranslatePoint(new Point(offsetBefore + 60, 8), dialog)!.Value;
                var end = new Point(start.X + 50, start.Y);

                using var mouse = (IDisposable)Activator.CreateInstance(typeof(MouseDevice), BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                    null, new object?[] { null }, null)!;

                var inputType = typeof(MouseDevice).Assembly.GetType("Avalonia.Input.InputManager", true)!;
                var input = (IInputManager)inputType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;

                void Mouse(RawPointerEventType kind, Point point, ulong time, RawInputModifiers modifiers)
                {
                    var raw = (RawPointerEventArgs)Activator.CreateInstance(typeof(RawPointerEventArgs), BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                        null, new object[] { mouse, time, dialog, kind, point, modifiers }, null)!;

                    inputType.GetMethod("ProcessInput", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(input, new object[] { raw });
                }

                Mouse(RawPointerEventType.LeftButtonDown, start, 1000, RawInputModifiers.LeftMouseButton);
                Program.Pump(Task.Delay(60));
                Mouse(RawPointerEventType.Move, end, 1100, RawInputModifiers.LeftMouseButton);
                Mouse(RawPointerEventType.LeftButtonUp, end, 1200, RawInputModifiers.None);
                Check(codeScroll.Offset.X >= offsetBefore - 1 && Math.Min(longLine.SelectionStart, longLine.SelectionEnd) > 100
                    && longLine.SelectedText.Length > 0 && longLine.SelectedText.Length < 20,
                    "Dragging a substring after horizontal scrolling preserves the viewport and selects only that substring");

                index.ItemsSource = files;
                index.SelectedIndex = 1;
                Program.Pump(Task.Delay(100));
                Check(Math.Abs(indexScroll.Viewport.Width - shortWidth) < 1, "File content reclaims scrollbar width when the list fits again");
                owner.Width = 620;
                Program.Pump(Task.Delay(100));
                Check(surface.Bounds.Width <= 573 && code.Bounds.Width > 400 && code.Bounds.Height > 100, "Narrow windows stack the panes and preserve usable scroll space");
                Save(dialog, "patch-preview-narrow.png");
                dialog.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
                Program.Pump(opening);
                Check(owner.OwnedWindows.Any() == false, "Escape cleans up the overlay");
            }
            finally
            {
                foreach (var child in owner.OwnedWindows.ToArray())
                    child.Close();
                owner.Close();
            }
        }

        private static string Value(object item, string property)
            => (string)item.GetType().GetProperty(property)!.GetValue(item)!;

        private static void Save(Window window, string name)
        {
            using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height));
            bitmap.Render(window);
            bitmap.Save(Path.Combine(AppContext.BaseDirectory, name));
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }
    }
}

