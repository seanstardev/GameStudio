using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.VisualTree;
using GameStudio.Engine;

namespace GameStudio.App.NativeUiTests
{
    internal static class SnapshotViewChecks
    {
        public static void Run()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "snapshot-view-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var store = new ProjectSnapshotStore(new FileProjectStorage(root));

            var scene = new Border
            {
                Width = 960, Height = 540, Background = Brushes.DarkSlateBlue,
                Child = new TextBlock { Text = "Saved game preview", FontSize = 40, Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };

            scene.Measure(new Size(960, 540));
            scene.Arrange(new Rect(0, 0, 960, 540));
            using var bitmap = new RenderTargetBitmap(new PixelSize(960, 540));
            bitmap.Render(scene);
            using var stream = new MemoryStream();
            bitmap.Save(stream);
            var png = stream.ToArray();
            var picker = (Control)Program.Create("SnapshotPickerView");
            var host = new Grid();
            picker.HorizontalAlignment = HorizontalAlignment.Left;
            picker.VerticalAlignment = VerticalAlignment.Bottom;

            var bar = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom
            };

            var resources = (Control)Program.Create("ResourcePickerView");
            bar.Children.Add(picker);
            bar.Children.Add(resources);
            host.Children.Add(bar);
            var owner = new Window { Width = 1100, Height = 800, Position = new PixelPoint(-3000, 30), ShowActivated = false, Content = host };
            owner.Show();

            try
            {
                Program.Pump(Task.Delay(100));
                var capture = (Button)Program.Field(picker, "_capture");
                var history = (Button)Program.Field(picker, "_open");
                var resource = (Button)Program.Field(resources, "_open");
                var captures = 0;
                var opens = 0;
                picker.GetType().GetEvent("CaptureRequestedEvt")!.AddEventHandler(picker, new Action(() => captures++));
                picker.GetType().GetEvent("OpenRequestedEvt")!.AddEventHandler(picker, new Action(() => opens++));
                Check(capture.Bounds.Right == history.Bounds.Left && capture.Bounds.Height == history.Bounds.Height
                    && capture.CornerRadius.TopRight == 0 && history.CornerRadius.TopLeft == 0, "Snap and history share one straight edge");
                capture.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(captures == 1 && opens == 0, "Snap only requests a new attachment");
                history.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(captures == 1 && opens == 1, "The history arrow never captures");
                Save(bar, "upload-closed.png");
                foreach (var trigger in new[] { history, resource })
                {
                    Call(trigger, "OpenMenu");
                    Program.Pump(Task.Delay(140));
                    Check(trigger.Classes.Contains("uploadMenuOpen") && capture.Classes.Contains("uploadMenuOpen") == false,
                        "Only the open menu trigger stays depressed");
                    Save(bar, trigger == history
                        ? "upload-history.png"
                        : "upload-resource.png");

                    ((Popup)Program.Field(trigger, "_popup")).IsOpen = false;
                    Program.Pump(Task.Delay(60));
                    Check(trigger.Classes.Contains("uploadMenuOpen") == false, "Popup dismissal clears the pressed appearance");
                }

                var first = store.CaptureAsync(png);
                Program.Pump(first);
                var listing = store.ListAsync();
                Program.Pump(listing);
                Call(picker, "Show", "test-project", listing.Result, store);
                Program.Pump(Task.Delay(150));
                var list = (ListBox)Program.Field(picker, "_list");
                Check(list.ItemCount == 1 && list.GetVisualDescendants().OfType<Border>().All(border => border.Height != 1),
                    "One Snap entry has no dividing line");
                Call(picker, "Reset");
                for (var count = 0; count < 24; count++)
                    Program.Pump(store.CaptureAsync(png));
                listing = store.ListAsync();
                Program.Pump(listing);
                Call(picker, "Show", "test-project", listing.Result, store);
                Program.Pump(Task.Delay(350));
                Check(list.ItemCount == 11 && list.GetVisualDescendants().OfType<ListBoxItem>().Count() <= 11,
                    "Snap dropdown stays bounded to ten archives plus the current preview");
                var latest = list.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "SnapshotPost-snap.png");
                Check(latest.Bounds.Height > 60 && list.Bounds.Height <= 400,
                    "Snap rows and their internal scroller fit the bounded dropdown");
                Check(list.GetVisualDescendants().OfType<Border>().Any(border => border.Height == 1), "Latest Snap has a divider when archives exist");
                var open = (Control)Program.Field(picker, "_open");
                var popup = (Popup)Program.Field(open, "_popup");
                Save(popup.Child!, "snap-dropdown.png");
                var item = latest.GetVisualAncestors().OfType<ListBoxItem>().First();
                ((IPseudoClasses)item.Classes).Set(":pointerover", true);
                item.IsSelected = true;
                Program.Pump(Task.Delay(60));
                Save(popup.Child!, "snap-dropdown-row-hover.png");
                ((IPseudoClasses)latest.Classes).Set(":pointerover", true);
                Program.Pump(Task.Delay(60));
                Save(popup.Child!, "snap-dropdown-button-hover.png");
                Call(picker, "Reset");
                VerifyPreview(owner, listing.Result.Last(), store, false);
                VerifyPreview(owner, listing.Result.First(), store, true);
                var remaining = store.ListAsync();
                Program.Pump(remaining);
                Check(remaining.Result.Count == 10 && remaining.Result.Last().IsLatest,
                    "Preview Delete removes exactly one archived image and keeps the game preview");
            }
            finally
            {
                owner.Close();
                FixtureFolders.Delete(root);
            }

            Console.WriteLine("PASS Snap dropdown, virtualization, preview and protected deletion.");
        }

        private static void VerifyPreview(Window owner, GameSnapshotDto snapshot, ProjectSnapshotStore store, bool deletable)
        {
            var assembly = Assembly.Load("GameStudio.App");

            var task = (Task<bool>)assembly.GetType("GameStudio.App.SnapshotPreviewView")!.GetMethod("ShowAsync")!
                .Invoke(null, new object[] { owner, snapshot, store })!;

            Program.Pump(Task.Delay(350));
            var dialog = owner.OwnedWindows.Single();
            OverlayLoadingChecks.WaitReady(dialog);
            var delete = dialog.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "DeleteSnapshot");
            var deadline = DateTime.UtcNow.AddSeconds(8);
            while (dialog.GetVisualDescendants().OfType<Image>().Any(image => image.Source != null) == false && DateTime.UtcNow < deadline)
                Program.Pump(Task.Delay(30));
            Check(dialog.GetVisualDescendants().OfType<Image>().Any(image => image.Source != null), "Snap preview loads the saved image");
            Check(delete.IsEnabled == deletable, "Only archived Snap images can be deleted");
            Check(delete.Content is StackPanel panel && panel.Children.OfType<Viewbox>().Any()
                && panel.Children.Any(child => child.GetType().GetProperty("Text")?.GetValue(child) as string == "Delete snapshot"),
                "Delete snapshot uses the full caption and X vector");
            Check(delete.Background is SolidColorBrush fill && fill.Color == Color.Parse("#A62B32")
                && delete.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().All(path => path.Stroke is SolidColorBrush ink && ink.Color == Color.Parse("#F5F5F5")),
                "Snapshot deletion uses the shared red danger fill and contrasting light X");
            var timestamp = dialog.GetVisualDescendants().OfType<StackPanel>().Single(row => AutomationProperties.GetAutomationId(row) == "SnapshotTimestamp");
            var dates = timestamp.Children.OfType<TextBlock>().ToArray();
            Check(timestamp.Orientation == Orientation.Horizontal && dates.Length == 2 && dates[1].Text!.StartsWith("· ", StringComparison.Ordinal)
                && dates[1].FontWeight == FontWeight.Normal
                && Math.Abs(dates[0].TranslatePoint(default, dialog)!.Value.Y - dates[1].TranslatePoint(default, dialog)!.Value.Y) < 1,
                "Snapshot date and normal-weight relative age share one line with a middle dot");
            if (deletable)
            {
                Save((Control)dialog.Content!, "snap-preview-archive.png");
                delete.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            else
            {
                Check(ToolTip.GetTip(delete) is string text && text.Contains("cannot be deleted", StringComparison.Ordinal),
                    "Protected latest Snap explains why Delete is disabled");
                Save((Control)dialog.Content!, "snap-preview.png");
                dialog.Close();
            }
            Program.Pump(task);
            Check(task.Result == deletable, "Preview reports only confirmed archive deletion");
        }

        private static object? Call(object value, string method, params object[] arguments)
            => value.GetType().GetMethod(method)!.Invoke(value, arguments);

        private static void Save(Control content, string file)
        {
            using var bitmap = new RenderTargetBitmap(new PixelSize((int)content.Bounds.Width, (int)content.Bounds.Height));
            bitmap.Render(content);
            bitmap.Save(Path.Combine(AppContext.BaseDirectory, file));
        }

        private static void Check(bool passed, string message)
        {
            if (passed == false)
                throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }
    }
}
