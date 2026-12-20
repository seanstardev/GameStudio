using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class AgentDisabledFilterChecks
    {
        internal static void Run()
        {
            var definitions = new[] { Agent("hidden-first", true), Agent("alpha", false), Agent("hidden-middle", true), Agent("bravo", false) };
            var array = Array.CreateInstance(definitions[0].GetType(), definitions.Length);
            for (var i = 0; i < definitions.Length; i++)
                array.SetValue(definitions[i], i);
            var catalog = Program.Create("AgentCatalogDto", array, Array.Empty<string>());
            var manager = (Control)Program.Create("AgentManagerView", catalog, null!);
            var window = new Window { Content = manager, Width = 930, Height = 800, Position = new PixelPoint(-2700, 30), ShowActivated = false };
            window.Show();

            try
            {
                Program.Pump(Task.Delay(90));
                var order = (Control)Program.Field(manager, "_order");
                var checkbox = (CheckBox)Program.Field(order, "_showDisabled");
                var panel = (Panel)Program.Field(order, "_buttons");
                var hint = (TextBlock)Program.Field(order, "_hint");
                var name = (TextBox)Program.Field(manager, "_name");
                Check(checkbox.IsChecked == false && Visible() == "alpha,bravo", "Fresh sessions hide disabled agents without removing catalog entries");
                Check(name.Text == "alpha", "Initial selection chooses the first visible enabled agent");
                name.Text = "Unsaved alpha";
                checkbox.Focus();
                checkbox.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Space });
                checkbox.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Space });
                Check(checkbox.IsChecked == true && Visible() == "hidden-first,alpha,hidden-middle,bravo", "Native Space interaction reveals disabled agents");
                Check(name.Text == "Unsaved alpha", "Filtering preserves unsaved editor text");
                checkbox.IsChecked = false;
                order.GetType().GetMethod("SetDisabled")!.Invoke(order, new object[] { "alpha", true });
                Check(Visible() == "bravo", "Disabling immediately hides an agent when the filter is off");
                order.GetType().GetMethod("SetDisabled")!.Invoke(order, new object[] { "alpha", false });
                Check(Visible() == "alpha,bravo", "Re-enabling immediately restores the agent");

                var bravo = panel.Children.OfType<Button>().Single(button => Equals(button.Tag, "bravo"));
                Program.Pump(Task.Delay(40));
                order.GetType().GetMethod("Preview", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(order, new object[] { bravo.Bounds.Center });
                Check((int)Program.Field(order, "_target") >= 3, "Filtered drag targets retain full catalog indices across hidden agents");
                Program.Pump(Task.Delay(25));
                Check(Math.Abs(hint.Bounds.Center.X - order.Bounds.Width / 2) < 0.51,
                    "Dynamic drag feedback stays centred across the complete row");
                order.GetType().GetMethod("CancelDrag", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(order, null);
                var alpha = panel.Children.OfType<Button>().Single(button => Equals(button.Tag, "alpha"));
                var handle = alpha.GetVisualDescendants().OfType<Button>().Single();
                var pointer = new Avalonia.Input.Pointer(91, PointerType.Mouse, true);
                var start = handle.TranslatePoint(new Point(10, 10), window)!.Value;
                var end = bravo.TranslatePoint(new Point(bravo.Bounds.Width - 1, bravo.Bounds.Height / 2), window)!.Value;
                var pressed = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
                handle.RaiseEvent(new PointerPressedEventArgs(handle, pointer, window, start, 0, pressed, KeyModifiers.None, 1));
                handle.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, handle, pointer, window, end, 1, pressed, KeyModifiers.None));
                handle.RaiseEvent(new PointerReleasedEventArgs(handle, pointer, window, end, 2,
                    new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
                Program.Pump(Task.Delay(240));

                var ids = ((System.Collections.IEnumerable)Program.Field(manager, "_agents")).Cast<object>()
                    .Select(agent => (string)agent.GetType().GetProperty("Id")!.GetValue(agent)!);

                Check(string.Join(",", ids) == "hidden-first,hidden-middle,bravo,alpha" && Visible() == "bravo,alpha",
                    "A real filtered drag moves the chosen agent past hidden neighbors without losing their order");
                Check(name.Text == "Unsaved alpha", "Filtered reordering retains the selected draft");

                foreach (var theme in new[] { "Default", "Midnight", "Forest", "Plum", "Ocean", "Copper", "Rose" })
                {
                    Assembly.Load("GameStudio.App").GetType("GameStudio.App.StudioTheme")!.GetMethod("Select")!.Invoke(null, new object[] { theme });
                    foreach (var width in new[] { 410, 930 })
                    {
                        window.Width = width;
                        checkbox.IsChecked = width == 930;
                        Program.Pump(Task.Delay(35));
                        var label = (Control)checkbox.Content!;
                        var indicator = checkbox.GetVisualDescendants().OfType<Border>().Single(border => border.Width == 16);
                        var labelCentre = label.TranslatePoint(new Point(0, label.Bounds.Height / 2), window)!.Value.Y;
                        var boxCentre = indicator.TranslatePoint(new Point(0, 8), window)!.Value.Y;
                        Check(Math.Abs(labelCentre - boxCentre) < 0.51, theme + " checkbox and caption share a vertical centre at " + width);
                        Check(Math.Abs(hint.Bounds.Center.X - order.Bounds.Width / 2) < 0.51,
                            theme + " hint stays centred across the full available width at " + width);
                        Check(width == 410
                            ? checkbox.Bounds.Bottom <= hint.Bounds.Top
                            : checkbox.Bounds.Right + 12 <= hint.Bounds.Left,
                            theme + " checkbox and centred hint never overlap at " + width
                                + "; checkbox=" + checkbox.Bounds + "; hint=" + hint.Bounds);
                        if (width == 930)
                        {
                            var baseline = (double)label.GetType().GetProperty("RenderedBaseline")!.GetValue(label)!;
                            var hintBaseline = (double)hint.GetType().GetProperty("RenderedBaseline")!.GetValue(hint)!;
                            Check(Math.Abs(label.TranslatePoint(new Point(0, baseline), window)!.Value.Y
                                - hint.TranslatePoint(new Point(0, hintBaseline), window)!.Value.Y) < 0.51,
                                theme + " checkbox caption and single-line hint share a baseline");
                        }
                        using var bitmap = new RenderTargetBitmap(new PixelSize(width, 800));
                        bitmap.Render(manager);
                        bitmap.Save(Path.Combine(AppContext.BaseDirectory, "agent-filter-" + theme.ToLowerInvariant() + "-" + width + ".png"));
                    }
                }
                checkbox.IsChecked = true;

                string Visible()
                    => string.Join(",", panel.Children.OfType<Button>().Where(button => button.IsVisible).Select(button => button.Tag));
            }
            finally
            {
                window.Close();
                ((IDisposable)manager).Dispose();
            }
            var reopened = (Control)Program.Create("AgentManagerView", catalog, null!);
            var reopenedOrder = Program.Field(reopened, "_order");
            Check(((CheckBox)Program.Field(reopenedOrder, "_showDisabled")).IsChecked == true,
                "Reopening settings retains the in-process checkbox preference");
            ((CheckBox)Program.Field(reopenedOrder, "_showDisabled")).IsChecked = false;
            ((IDisposable)reopened).Dispose();
            Assembly.Load("GameStudio.App").GetType("GameStudio.App.StudioTheme")!.GetMethod("Select")!.Invoke(null, new object[] { "Default" });
        }

        private static object Agent(string id, bool disabled)
            => Program.Create("AgentDefinitionDto", id, id, "favicon", "https://example.invalid/", "", disabled, "", Array.Empty<string>());

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }
    }
}
