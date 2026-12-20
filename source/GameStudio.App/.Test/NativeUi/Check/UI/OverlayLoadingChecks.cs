using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class OverlayLoadingChecks
    {
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowEnabled(IntPtr window);

        public static void Run()
        {
            var type = Assembly.Load("GameStudio.App").GetType("GameStudio.App.ReadOnlyDetailsView", true)!;
            var source = new Border();
            var owner = new Window { Width = 1050, Height = 740, Content = source, Position = new PixelPoint(-3000, 30), ShowActivated = false };
            owner.Show();
            Program.Pump(Task.Delay(60));

            try
            {
                CheckCheckpointDismissal(owner, type.Assembly);
                CheckProgress(owner, source);
                CheckHistoryOverflow(owner, source, type.Assembly);
                using var overlay = (IDisposable)type.GetMethod("Begin")!.Invoke(null, new object[] { source, "Loading fixture", "LoadingFixture" })!;
                var iconType = type.Assembly.GetType("GameStudio.App.StudioIcons")!;
                type.GetProperty("TitleIcon")!.SetValue(overlay, iconType.GetField("ResourceTiles")!.GetRawConstantValue());
                var dialog = owner.OwnedWindows.Single();
                var card = dialog.GetVisualDescendants().OfType<Border>().Single(item => AutomationProperties.GetAutomationId(item) == "LoadingFixtureSurface");
                var loader = dialog.GetVisualDescendants().OfType<StackPanel>().Single(item => AutomationProperties.GetAutomationId(item) == "LoadingFixtureLoading");
                Check(card.Opacity == 0 && loader.IsVisible, "Dark loading cover appears before details exist; incomplete content is hidden");
                Check(IsWindowEnabled(owner.TryGetPlatformHandle()!.Handle) == false, "Loading immediately disables native background input");
                Program.Pump((Task)type.GetMethod("WaitForLoadingAsync")!.Invoke(overlay, null)!);
                var spinner = loader.GetVisualDescendants().OfType<Control>().Single(item => item.GetType().Name == "OverlaySpinnerView");
                var handler = Program.Field(spinner, "_handler");
                var rotation = (double)Program.Field(handler, "_rotation");
                Thread.Sleep(150);
                Thread.MemoryBarrier();
                var middleRotation = (double)Program.Field(handler, "_rotation");
                Thread.Sleep(200);
                Thread.MemoryBarrier();
                var finalRotation = (double)Program.Field(handler, "_rotation");
                Check(middleRotation != rotation && finalRotation != middleRotation,
                    "Spinner repeatedly draws on the rendering thread while the UI thread is deliberately blocked");
                var backdrop = (Grid)dialog.Content!;
                ClickBackdrop(backdrop);
                dialog.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
                dialog.Close();
                Check(dialog.IsVisible && loader.IsVisible, "Backdrop, Escape and native close cannot cancel preparation");
                Save(dialog, "details-loading.png");
                owner.Content = new Border();

                var prepared = new TextBlock { Text = "Complete details", Foreground = Brushes.White };
                var queuedClick = false;
                var deliveredClick = false;

                prepared.LayoutUpdated += (_, _) =>
                {
                    if (queuedClick)
                        return;
                    queuedClick = true;
                    Dispatcher.UIThread.Post(() =>
                    {
                        deliveredClick = true;
                        ClickBackdrop(backdrop);
                    }, DispatcherPriority.Input);
                };

                var ready = (Task)type.GetMethod("PresentAsync")!.Invoke(overlay, new object?[] { "Prepared fixture", prepared, null, null, true })!;
                Program.Pump(ready);
                var title = dialog.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "Loading fixture");
                var titleRow = (Grid)title.Parent!;
                var titleIcon = (Viewbox)titleRow.Children[0];
                Check(titleIcon.TranslatePoint(new Point(titleIcon.Bounds.Width, 0), titleRow)!.Value.X
                    < title.TranslatePoint(default, titleRow)!.Value.X,
                    "Prepared overlay title displays its supplied matching icon to the left");
                Check(card.Opacity == 1 && card.IsHitTestVisible && loader.IsVisible == false && loader.Children.Count == 0,
                    "Prepared content replaces the spinner only after the composition commit");
                Check(queuedClick && deliveredClick && dialog.IsVisible, "A backdrop click queued during layout cannot dismiss the newly revealed view");
                Check(card.CornerRadius.TopLeft == 18, "Ready view keeps the rounded overlay panel");
                Check(source.GetVisualRoot() == null && dialog.IsVisible, "Owned preparation survives removal of its original card from the background");
                type.GetMethod("SetDismissalEnabled")!.Invoke(overlay, new object[] { false });

                var close = dialog.GetVisualDescendants().OfType<Button>().Single(button =>
                    AutomationProperties.GetAutomationId(button) == "LoadingFixtureClose");

                close.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Check(dialog.IsVisible, "Busy dismissal blocks the close button");
                type.GetMethod("SetDismissalEnabled")!.Invoke(overlay, new object[] { true });
                Save(dialog, "details-ready.png");
                ClickBackdrop(backdrop);
                Program.Pump((Task)type.GetProperty("Completion")!.GetValue(overlay)!);
                Check(dialog.IsVisible == false && IsWindowEnabled(owner.TryGetPlatformHandle()!.Handle), "Backdrop dismissal returns only after details are ready");
                Program.Pump(Task.Delay(80));
                Check((bool)Program.Field(handler, "_active") == false, "Closing the view stops its composition spinner");

                owner.Content = source;
                owner.UpdateLayout();
                var failed = (IDisposable)type.GetMethod("Begin")!.Invoke(null, new object[] { source, "Failed preparation", "FailedFixture" })!;
                Program.Pump((Task)type.GetMethod("WaitForLoadingAsync")!.Invoke(failed, null)!);
                failed.Dispose();
                Program.Pump((Task)type.GetProperty("Completion")!.GetValue(failed)!);
                Check(owner.OwnedWindows.Any() == false && IsWindowEnabled(owner.TryGetPlatformHandle()!.Handle), "Failed preparation can always release its modal guard through owner cleanup");
            }
            finally
            {
                foreach (var child in owner.OwnedWindows.ToArray())
                    child.Close();
                owner.Close();
            }
        }

        private static void CheckHistoryOverflow(Window owner, Control source, Assembly app)
        {
            owner.Width = 880;
            owner.Height = 600;
            Program.Pump(Task.Delay(100));
            var entry = CardArrivalChecks.Entry(string.Concat(Enumerable.Repeat("A long description of the changes. ", 30)));

            var detail = typeof(GameStudio.Engine.HistoryPreviewDto).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance).Single()
                .Invoke(new object[] { entry, "Captured change" });

            var show = app.GetType("GameStudio.App.HistoryDetailsView")!.GetMethod("ShowAsync")!;
            var task = (Task)show.Invoke(null, new object?[] { source, detail, null })!;
            var window = owner.OwnedWindows.Single();
            WaitReady(window);
            Program.Pump(Task.Delay(100));
            var controls = window.GetVisualDescendants().OfType<Control>().ToArray();
            Control Find(string id)
                => controls.Single(control => AutomationProperties.GetAutomationId(control) == id);

            var metadata = (ScrollViewer)Find("HistoryMetadataScroll");
            var copy = Find("HistoryCopyPatch");
            var surface = Find("HistoryDetailsSurface");
            var position = copy.TranslatePoint(new Point(0, copy.Bounds.Height), surface)!.Value;
            Check(metadata.Extent.Height > metadata.Viewport.Height && copy.Bounds.Height > 0 && position.Y < surface.Bounds.Height,
                "Long history metadata scrolls independently and keeps Copy patch inside the surface");
            metadata.ScrollToEnd();
            Program.Pump(Task.Delay(60));
            Check(metadata.Offset.Y > 0 && copy.TranslatePoint(new Point(0, copy.Bounds.Height), surface) == position,
                "Scrolling the summary leaves the action in place");
            window.Close();
            Program.Pump(task);
            owner.Width = 1050;
            owner.Height = 740;
        }

        private static void CheckProgress(Window owner, Control target)
        {
            var other = new Window { Width = 300, Height = 180, Position = new PixelPoint(-2400, 20) };
            other.Show();

            try
            {
                foreach (var name in new[] { "UploadProgressView", "ResourcePreviewProgressView" })
                {
                    var popup = (Avalonia.Controls.Primitives.Popup)Program.Create(name);
                    var show = popup.GetType().GetMethod("Show")!;
                    var hide = popup.GetType().GetMethod("Hide")!;
                    owner.Activate();
                    WaitFor(() => owner.IsActive);
                    show.Invoke(popup, new object[] { target });
                    Check(popup.IsOpen, name + " opens over its active owner");
                    other.Activate();
                    WaitFor(() => other.IsActive);
                    Check(popup.IsOpen == false, name + " hides during focus loss");
                    show.Invoke(popup, new object[] { target });
                    Check(popup.IsOpen == false, name + " stays hidden through background progress");
                    owner.Activate();
                    WaitFor(() => owner.IsActive);
                    Check(popup.IsOpen, name + " resumes unfinished work");
                    owner.WindowState = WindowState.Minimized;
                    WaitFor(() => popup.IsOpen == false);
                    owner.WindowState = WindowState.Normal;
                    owner.Activate();
                    WaitFor(() => popup.IsOpen);
                    Check(owner.IsActive, name + " resumes on active restore");
                    other.Activate();
                    WaitFor(() => other.IsActive);
                    hide.Invoke(popup, null);
                    owner.Activate();
                    WaitFor(() => owner.IsActive);
                    Check(popup.IsOpen == false && popup.PlacementTarget == null, name + " never restores finished work");
                }
            }
            finally
            {
                other.Close();
            }

            static void WaitFor(Func<bool> ready)
            {
                var clock = Stopwatch.StartNew();
                while (ready() == false && clock.ElapsedMilliseconds < 5000)
                    Program.Pump(Task.Delay(30));
                Check(ready(), "Progress fixture reached the expected window state");
            }
        }

        private static void CheckCheckpointDismissal(Window owner, Assembly app)
        {
            var show = app.GetType("GameStudio.App.GameWorkspaceDialogs")!.GetMethod("NewFromCheckpointAsync")!;
            Func<string, IProgress<string>, Task> create = (_, _) => throw new InvalidOperationException("Dismissal must not create a game.");
            var task = (Task)show.Invoke(null, new object[] { owner, create, "Harbour lights" })!;
            Program.Pump(Task.Delay(100));
            var dialog = owner.OwnedWindows.Single();
            var input = dialog.GetVisualDescendants().OfType<TextBox>().Single();
            var card = (Border)Program.Field(dialog, "_card");
            var left = input.TranslatePoint(default, card)!.Value.X;
            Check(Math.Abs(left - (card.Bounds.Width - input.Bounds.Width - left)) <= 1, "Checkpoint form has equal side padding");
            Check(dialog.GetVisualDescendants().OfType<Button>().All(button => button.Content is not Control content
                || content.GetVisualDescendants().OfType<TextBlock>().All(text => text.Text != "Cancel")), "Checkpoint naming omits redundant Cancel");
            input.Text = "Changed suggestion";
            ClickBackdrop((Grid)dialog.Content!);
            Program.Pump(task);
            Check(dialog.IsVisible == false, "Backdrop dismisses checkpoint naming even with an edited suggestion");
        }

        public static void WaitReady(Window window)
        {
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 10000)
            {
                if (window.GetVisualDescendants().OfType<Border>().Any(card => AutomationProperties.GetAutomationId(card)?.EndsWith("Surface", StringComparison.Ordinal) == true && card.Opacity == 1 && card.IsHitTestVisible))
                    return;
                Program.Pump(Task.Delay(10));
            }
            throw new TimeoutException("Details did not finish loading.");
        }

        private static void ClickBackdrop(Grid backdrop)
        {
            var pointer = new Avalonia.Input.Pointer(1, PointerType.Mouse, true);
            var properties = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
            backdrop.RaiseEvent(new PointerPressedEventArgs(backdrop, pointer, backdrop, new Point(3, 3), 0, properties, KeyModifiers.None, 1));
        }

        private static void Save(Window window, string name)
        {
            using var image = new RenderTargetBitmap(new PixelSize((int)window.Width, (int)window.Height));
            image.Render((Control)window.Content!);
            image.Save(Path.Combine(AppContext.BaseDirectory, name));
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }
    }
}
