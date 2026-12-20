using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class ApplyUiChecks
    {
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowEnabled(IntPtr window);

        public static void Run()
        {
            var parent = new Window { Width = 760, Height = 520, ShowActivated = false, Position = new PixelPoint(40, 40), Content = new Border { Background = Brushes.DarkBlue } };
            var cover = Program.Create("ApplicationBusyView", parent);
            parent.Show();
            Program.Pump(Task.Delay(80));

            try
            {
                SetBusy(cover, "one", true);
                var surface = (Window)Program.Field(cover, "_window");
                if (surface.IsVisible == false || IsWindowEnabled(parent.TryGetPlatformHandle()!.Handle))
                    throw new Exception("Apply cover did not disable its native owner.");
                if (surface.Position != parent.PointToScreen(default) || Math.Abs(surface.ClientSize.Width - parent.ClientSize.Width) > 2 || Math.Abs(surface.ClientSize.Height - parent.ClientSize.Height) > 2)
                    throw new Exception("Apply cover did not cover the owner client area.");
                using (var image = new RenderTargetBitmap(new PixelSize(760, 520)))
                {
                    image.Render((Control)surface.Content!);
                    image.Save(Path.Combine(AppContext.BaseDirectory, "application-busy.png"));
                }
                if (surface.ActualTransparencyLevel != WindowTransparencyLevel.Transparent
                    || surface.Background is not ISolidColorBrush background || background.Color.A != 0)
                    throw new Exception("Apply cover must dim the background through a transparent native surface.");
                var panel = (Border)Program.Field(cover, "_surface");
                if (panel.CornerRadius.TopLeft != 18 || panel.Bounds.Width >= surface.Bounds.Width)
                    throw new Exception("Apply cover must use the inset rounded details panel.");
                if (surface.GetVisualDescendants().OfType<Button>().Any())
                    throw new Exception("Apply panel must have no dismiss button.");
                surface.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
                surface.Close();
                if (surface.IsVisible == false)
                    throw new Exception("A user close dismissed the committing cover.");
                SetBusy(cover, "two", true);
                SetBusy(cover, "one", false);
                if (surface.IsVisible == false)
                    throw new Exception("Finishing one project dismissed another applying project.");
                SetBusy(cover, "two", false);
                Program.Pump((Task)cover.GetType().GetProperty("Completion")!.GetValue(cover)!);
                if (surface.IsVisible || IsWindowEnabled(parent.TryGetPlatformHandle()!.Handle) == false)
                    throw new Exception("Finishing the last apply did not restore the owner.");
                SetBusy(cover, "failed", true);
                SetBusy(cover, "failed", false);
                if (IsWindowEnabled(parent.TryGetPlatformHandle()!.Handle) == false)
                    throw new Exception("Failure cleanup left the owner blocked.");
                Console.WriteLine("PASS Dimmed rounded native apply panel, transparent client cover, modal input guard, Escape/close guard, aggregate projects and cleanup.");
            }
            finally
            {
                ((IDisposable)cover).Dispose();
                parent.Close();
            }
            VerifyPostingNotice();
        }

        private static void SetBusy(object cover, string id, bool busy)
        {
            Program.Pump((Task)cover.GetType().GetMethod("SetBusyAsync")!.Invoke(cover, new object[] { id, "Fixture " + id, busy })!);
        }

        private static void VerifyPostingNotice()
        {
            var folder = Path.Combine(AppContext.BaseDirectory, "notice-fixture-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(folder);
            Directory.CreateDirectory(folder);
            var toolbar = new Border { Height = 70, Background = Brushes.Teal };
            var providers = (Control)Program.Create("AiBrowserTabsView", toolbar, Program.Create("AgentCatalogStore", Path.Combine(folder, "Workspace")), Program.Create("AppSettings", Path.Combine(folder, "Workspace")));
            var id = (string)providers.GetType().GetProperty("SelectedAgentId")!.GetValue(providers)!;
            var browsers = (IDictionary)Program.Field(providers, "_browsers");
            var oldBrowser = browsers[id]!;
            ((Panel)Program.Field(providers, "_pages")).Children.Clear();
            oldBrowser.GetType().GetMethod("CloseBrowser")!.Invoke(oldBrowser, null);
            var browser = (Control)Program.Create("BrowserView", "AI");
            browsers[id] = browser;
            ((Panel)Program.Field(providers, "_pages")).Children.Add(browser);
            var parent = new Window { Width = 760, Height = 600, ShowActivated = false, Position = new PixelPoint(60, 60), Content = providers };
            parent.Show();
            Program.Pump(Task.Delay(500));

            try
            {
                providers.GetType().GetMethod("ShowPostingError")!.Invoke(providers, new object[] { "Click inside the browser prompt first, then try again." });
                Program.Pump(Task.Delay(200));
                var popup = (Popup)Program.Field(providers, "_noticePopup");
                var notice = (Control)Program.Field(providers, "_postingNotice");
                var upper = notice.PointToScreen(default);
                var lower = notice.PointToScreen(new Point(notice.Bounds.Width, notice.Bounds.Height));
                var browserTop = browser.PointToScreen(default);
                var browserBottom = browser.PointToScreen(new Point(browser.Bounds.Width, browser.Bounds.Height));
                Console.WriteLine("Notice open=" + popup.IsOpen + " bounds=" + upper + ".." + lower + " browser=" + browserTop + ".." + browserBottom + " placement=" + popup.PlacementRect);
                if (popup.IsOpen == false || upper.Y < browserTop.Y || lower.Y > browserBottom.Y || upper.X < browserTop.X || lower.X > browserBottom.X)
                    throw new Exception("Posting warning is not inside the bottom of the browser view.");
                if (browserBottom.Y - lower.Y > 20 || toolbar.IsVisible == false)
                    throw new Exception("Posting warning obscured the toolbar or is not at the browser bottom.");
                using (var image = new RenderTargetBitmap(new PixelSize((int)notice.Bounds.Width, (int)notice.Bounds.Height)))
                {
                    image.Render(notice);
                    image.Save(Path.Combine(AppContext.BaseDirectory, "browser-focus-notice.png"));
                }
                notice.GetType().GetMethod("Dismiss")!.Invoke(notice, null);
                Program.Pump(Task.Delay(220));
                if (popup.IsOpen)
                    throw new Exception("Click dismissal left the posting popup open.");
                providers.GetType().GetMethod("ShowPostingError")!.Invoke(providers, new object[] { "Temporary warning" });
                Program.Pump(Task.Delay(5300));
                if (popup.IsOpen)
                    throw new Exception("Posting popup did not expire.");
                Console.WriteLine("PASS Focus notice overlays browser bottom, preserves posting controls, dismisses and expires.");
            }
            finally
            {
                providers.GetType().GetMethod("CloseBrowsers")!.Invoke(providers, null);
                parent.Close();
                if (Path.GetFullPath(folder).StartsWith(Path.GetFullPath(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase) == false)
                    throw new Exception("Fixture escaped its output directory.");
                Directory.Delete(folder, true);
            }
        }
    }
}
