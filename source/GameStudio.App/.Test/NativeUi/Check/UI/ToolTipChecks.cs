using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Diagnostics;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace GameStudio.App.NativeUiTests
{
    internal static class ToolTipChecks
    {
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        public static void Run()
        {
            var button = new Button { Content = "Underlying action", Width = 250, Height = 70 };
            var parent = new Window { Width = 450, Height = 240, Position = new PixelPoint(40, 40), ShowActivated = false, Content = button };
            var ordinary = new Popup { PlacementTarget = button, Placement = PlacementMode.Center, Child = new Border { Width = 180, Height = 40, Background = Brushes.DarkBlue } };
            parent.Show();
            Program.Pump(Task.Delay(100));

            try
            {
                foreach (var content in new object[] { "A normal tooltip", new TextBlock { Text = "Rich tooltip content" } })
                {
                    ToolTip.SetTip(button, content);
                    ToolTip.SetPlacement(button, PlacementMode.Center);
                    ToolTip.SetIsOpen(button, true);
                    Program.Pump(Task.Delay(100));

                    var tip = button.GetValue(ToolTipDiagnostics.ToolTipProperty) as ToolTip
                        ?? throw new Exception("Tooltip did not open.");

                    var host = ((IPopupHostProvider)tip).PopupHost
                        ?? throw new Exception("Tooltip has no native popup host.");

                    if (tip.IsVisible == false || tip.IsHitTestVisible || host.IsHitTestVisible)
                        throw new Exception("A visible tooltip or its host still participates in hit testing.");
                    var root = (PopupRoot)host;
                    var point = tip.PointToScreen(new Point(tip.Bounds.Width / 2, tip.Bounds.Height / 2));
                    var packed = new IntPtr((point.X & 0xffff) | ((point.Y & 0xffff) << 16));
                    var result = SendMessage(root.TryGetPlatformHandle()!.Handle, 0x84, IntPtr.Zero, packed);
                    if (result.ToInt64() != -1)
                        throw new Exception("Native tooltip window is not HTTRANSPARENT.");
                    var local = parent.PointToClient(point);
                    if (button.Bounds.Contains(local) == false)
                        throw new Exception("Fixture did not overlap the underlying action.");
                    ToolTip.SetIsOpen(button, false);
                    Program.Pump(Task.Delay(30));
                }
                ordinary.IsOpen = true;
                Program.Pump(Task.Delay(100));
                if (ordinary.Host?.IsHitTestVisible != true)
                    throw new Exception("An ordinary interactive popup lost hit testing.");
                Console.WriteLine("PASS String/rich tooltips remain visible but their native HWNDs return HTTRANSPARENT over the underlying button; ordinary popups remain interactive.");
            }
            finally
            {
                ToolTip.SetIsOpen(button, false);
                ordinary.IsOpen = false;
                parent.Close();
            }
        }
    }
}
