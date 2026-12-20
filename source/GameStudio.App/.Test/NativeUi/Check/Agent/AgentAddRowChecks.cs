using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class AgentAddRowChecks
    {
        internal static void Run()
        {
            var agent = Program.Create("AgentDefinitionDto", "fixture", "Fixture", "favicon", "https://agent-add.invalid/", "", false, "", Array.Empty<string>());
            var agents = Array.CreateInstance(agent.GetType(), 1);
            agents.SetValue(agent, 0);
            var manager = (Control)Program.Create("AgentManagerView", Program.Create("AgentCatalogDto", agents, Array.Empty<string>()), null!);
            var order = (Control)Program.Field(manager, "_order");
            var options = (Grid)Program.Field(order, "_options");
            var hint = (TextBlock)Program.Field(order, "_hint");
            var checkbox = (CheckBox)Program.Field(order, "_showDisabled");
            Button add;
            var window = new Window { Content = manager, Width = 1400, Height = 850, ShowActivated = false, Position = new PixelPoint(-2800, 30) };
            window.Show();

            try
            {
                add = manager.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "AgentSettingsAdd");
                Check(add.CornerRadius == new CornerRadius(8), "Moved Add action retains the shared rounded button styling");
                var checkboxCaption = (TextBlock)checkbox.Content!;
                var addCaption = ((Panel)add.Content!).Children.OfType<TextBlock>().Single();
                foreach (var width in new[] { 1400, 930, 680, 410, 930 })
                {
                    window.Width = width;
                    foreach (var feedback in new[] { "Click an agent to edit; drag its handle to reorder. Save to keep changes.", "Drop before Fixture", "Keep current position" })
                    {
                        hint.Text = feedback;
                        Program.Pump(Task.Delay(60));
                        var addAt = add.TranslatePoint(default, options)!.Value;
                        var checkAt = checkbox.TranslatePoint(default, options)!.Value;
                        Check(ReferenceEquals(add.Parent, options) && Math.Abs(addAt.X + add.Bounds.Width - options.Bounds.Width) <= 0.5,
                            "Add agent anchors to the options row's far right at " + width);
                        Check(checkAt.X == 0 && checkAt.X + checkbox.Bounds.Width <= addAt.X, "Checkbox remains on the left without overlapping Add");
                        var baselines = new[] { Baseline(checkboxCaption), Baseline(addCaption) };
                        Check(baselines.Max() - baselines.Min() <= 0.51, "Checkbox and Add captions share their rendered baseline");
                        if (Grid.GetRow(hint) == 0)
                        {
                            baselines = baselines.Append(Baseline(hint)).ToArray();
                            Check(baselines.Max() - baselines.Min() <= 0.51, "Drag instruction/feedback shares the same rendered baseline");
                        }
                        else
                            Check(hint.Bounds.Width > 0 && hint.TranslatePoint(default, options)!.Value.Y >= addAt.Y + add.Bounds.Height,
                                "Narrow layout puts complete feedback beneath the controls");
                        Check((string?)ToolTip.GetTip(hint) == feedback, "Full current feedback remains available on hover");
                    }
                    using var bitmap = new RenderTargetBitmap(new PixelSize(width, 850));
                    bitmap.Render(window);
                    bitmap.Save(Path.Combine(AppContext.BaseDirectory, "agent-add-row-" + width + ".png"));
                }
                Console.WriteLine("PASS Add agent placement and rendered baseline alignment across wide/narrow layouts and drag feedback.");
            }
            finally
            {
                ((IDisposable)manager).Dispose();
                window.Close();
            }

            double Baseline(TextBlock caption)
                => caption.TranslatePoint(new Point(0, (double)caption.GetType().GetProperty("RenderedBaseline")!.GetValue(caption)!), window)!.Value.Y;
        }

        private static void Check(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
