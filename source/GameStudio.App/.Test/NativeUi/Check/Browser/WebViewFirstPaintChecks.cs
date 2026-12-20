using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace GameStudio.App.NativeUiTests
{
    internal static class WebViewFirstPaintChecks
    {
        public static void Run()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "first-paint-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(root);
            var application = System.Reflection.Assembly.Load("GameStudio.App");
            var browserType = application.GetType("GameStudio.App.BrowserView")!;

            var nativeHosts = application.GetTypes().Where(type => type.IsAbstract == false
                && typeof(NativeControlHost).IsAssignableFrom(type)).ToArray();

            if (nativeHosts.Length != 1 || nativeHosts[0] != browserType)
                throw new InvalidOperationException(
                    "New native host detected. Check for a WebView bypass: reuse BrowserView or extend first-paint coverage for a new browser host.");
            Console.WriteLine("PASS BrowserView is the sole native host; new browser consumers inherit its first-paint contract.");
            var theme = application.GetType("GameStudio.App.StudioTheme")!;

            foreach (var name in new[] { "Default", "Midnight", "Forest", "Plum", "Ocean", "Copper", "Rose" })
            {
                theme.GetMethod("Select")!.Invoke(null, new object[] { name });
                var browser = (Control)Program.Create("BrowserView", "first-paint-" + name);
                var owner = new Window { Content = browser, Width = 320, Height = 240, Position = new PixelPoint(-3000, 30), ShowActivated = false };
                owner.Show();

                try
                {
                    var native = (IntPtr)Program.Field(browser, "_window");
                    if (native == IntPtr.Zero || Program.Field(browser, "_controller") != null)
                        throw new InvalidOperationException(
                            "The first-paint check must run before WebView controller creation.");
                    SetWindowPos(native, IntPtr.Zero, 0, 0, 64, 64, 0x0014);
                    InvalidateRect(native, IntPtr.Zero, true);
                    UpdateWindow(native);
                    var colour = (Color)theme.GetProperty("Background")!.GetValue(null)!;
                    var expected = (uint)(colour.R | colour.G << 8 | colour.B << 16);
                    CheckPaint(native, 0x0014, expected, name + " erase");
                    CheckPaint(native, 0x0318, expected, name + " print-client");
                    CheckPaint(native, 0x000F, expected, name + " paint");
                    theme.GetMethod("Select")!.Invoke(null, new object[] { "Ocean" });
                    colour = (Color)theme.GetProperty("Background")!.GetValue(null)!;
                    CheckPaint(native, 0x0318, (uint)(colour.R | colour.G << 8 | colour.B << 16), name + " live theme before controller");
                }
                finally
                {
                    browser.GetType().GetMethod("CloseBrowser")!.Invoke(browser, null);
                    owner.Close();
                }
            }
            theme.GetMethod("Select")!.Invoke(null, new object[] { "Default" });
            Program.Pump(Task.Delay(100));
            FixtureFolders.Delete(root);
        }

        private static void CheckPaint(IntPtr window, uint message, uint expected, string label)
        {
            var screen = GetDC(IntPtr.Zero);
            var context = CreateCompatibleDC(screen);
            var bitmap = CreateCompatibleBitmap(screen, 64, 64);
            var previous = SelectObject(context, bitmap);

            try
            {
                if (screen == IntPtr.Zero || context == IntPtr.Zero || bitmap == IntPtr.Zero || previous == IntPtr.Zero)
                    throw new InvalidOperationException(
                        "The native paint probe could not allocate its bitmap.");
                PatBlt(context, 0, 0, 64, 64, 0x00FF0062);
                SendMessage(window, message, context, new IntPtr(12));
                var actual = GetPixel(context, 32, 32);
                if (actual != expected)
                    throw new InvalidOperationException(
                        label + " painted " + actual.ToString("X6") + " instead of theme " + expected.ToString("X6"));
                Console.WriteLine("PASS First native " + label + " uses the active theme before WebView exists.");
            }
            finally
            {
                SelectObject(context, previous);
                DeleteObject(bitmap);
                DeleteDC(context);
                ReleaseDC(IntPtr.Zero, screen);
            }
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

        [DllImport("user32.dll")]
        private static extern bool InvalidateRect(IntPtr window, IntPtr bounds, bool erase);

        [DllImport("user32.dll")]
        private static extern bool UpdateWindow(IntPtr window);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr window, IntPtr context);

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr parameter, IntPtr data);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr context);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleBitmap(IntPtr context, int width, int height);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr context, IntPtr value);

        [DllImport("gdi32.dll")]
        private static extern bool PatBlt(IntPtr context, int x, int y, int width, int height, uint operation);

        [DllImport("gdi32.dll")]
        private static extern uint GetPixel(IntPtr context, int x, int y);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr value);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr context);
    }
}
