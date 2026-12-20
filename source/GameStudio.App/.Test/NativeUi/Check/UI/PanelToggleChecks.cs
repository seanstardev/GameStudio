using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class PanelToggleChecks
    {
        internal static void Run(bool headingsOnly = false)
        {
            var mode = System.Reflection.Assembly.Load("GameStudio.App").GetType("GameStudio.App.ActivityPresentationEnum")!;
            var activities = (Control)Program.Create("ActivitiesView", Enum.Parse(mode, "Board"));
            var panels = (Control)Program.Create("ProjectPanelsView", activities, Program.Create("HistoryView"));
            panels.GetType().GetMethod("SetWorkspaceAvailable")!.Invoke(panels, new object[] { true });
            var owner = new Window { FontFamily = new FontFamily("Segoe UI"), Width = 760, Height = 330, Content = panels, Position = new PixelPoint(-3000, 40), ShowActivated = false };
            owner.Show();

            try
            {
                var failures = 0;
                foreach (var vertical in new[] { false, true })
                {
                    panels.GetType().GetMethod("SetVertical")!.Invoke(panels, new object[] { vertical });
                    foreach (var width in new[] { 760, 340 })
                    {
                        owner.Width = width;
                        Program.Pump(Task.Delay(80));
                        var button = panels.GetVisualDescendants().OfType<Button>().Single(item => AutomationProperties.GetAutomationId(item) == "ProjectPanelsDock");
                        var header = button.GetVisualParent()!;
                        var position = button.TranslatePoint(default, header)!.Value;
                        var glyph = (Control)button.Content!;
                        var glyphCentre = glyph.TranslatePoint(new Point(glyph.Bounds.Width / 2, glyph.Bounds.Height / 2), button)!.Value;
                        Check(button.Bounds.Size == new Size(26, 26), "Toggle remains 26 DIP in both panel layouts and pane widths");
                        Check(Math.Abs(position.Y + 13 - header.Bounds.Height / 2) < 0.1,
                            "Smaller button remains vertically centered on the tab-heading row");
                        Check(Math.Abs(glyphCentre.X - 13) < 0.1 && Math.Abs(glyphCentre.Y - 13) < 0.1,
                            "Chevron stays centered within the smaller circle");
                        if (headingsOnly)
                        {
                            if (width == 760)
                            {
                                failures += ComposedAlignmentChecks.Audit((Control)header, "panel-headings");
                                using var render = new RenderTargetBitmap(new PixelSize(760, 60));
                                render.Render(owner);
                                render.Save(Path.Combine(AppContext.BaseDirectory, $"headings-{vertical}.png"));
                            }

                            continue;
                        }
                        foreach (var point in new[] { new Point(13, 13), new Point(13, 1.5), new Point(24.5, 13), new Point(1.5, 13), new Point(13, 24.5) })
                            Check(Hits(point), "Center and full inner rim remain clickable with a hand cursor");
                        foreach (var point in new[] { new Point(0.5, 0.5), new Point(25.5, 0.5), new Point(0.5, 25.5), new Point(25.5, 25.5), new Point(-1, 13), new Point(27, 13) })
                            Check(Hits(point) == false, "Transparent corners and outside pixels do not target the toggle");
                        if (width == 760)
                        {
                            using var image = new RenderTargetBitmap(new PixelSize((int)owner.ClientSize.Width, (int)owner.ClientSize.Height));
                            image.Render(owner);
                            image.Save(Path.Combine(AppContext.BaseDirectory, vertical
                                ? "panel-toggle-vertical.png"
                                : "panel-toggle-horizontal.png"));
                        }

                        bool Hits(Point local)
                        {
                            var point = button.TranslatePoint(local, owner)!.Value;
                            var hit = owner.InputHitTest(point) as Visual;

                            var targeted = hit != null && (ReferenceEquals(hit, button) || button.IsVisualAncestorOf(hit));
                            if (targeted)
                            {
                                var input = hit as InputElement;
                                while (input != null && input.Cursor == null)
                                    input = input.GetVisualParent() as InputElement;
                                Check(input?.Cursor?.ToString() == StandardCursorType.Hand.ToString(),
                                    "The actual pointer target inherits the hand cursor, including glyph and rim");
                            }

                            return targeted;
                        }
                    }
                }
                if (!headingsOnly)
                {
                    Console.WriteLine("PASS Panel toggle size, alignment and circular pointer hit testing.");

                    return;
                }

                var titles = new StackPanel { Spacing = 8 };
                var icons = mode.Assembly.GetType("GameStudio.App.StudioIcons")!;
                foreach (var (text, glyph, size) in new[]
                {
                    ("Activity details", "Change", 22d), ("Agents", "Gear", 23d), ("Resource", "ResourceTiles", 22d),
                    ("Checkpoints", "Checkpoint", 22d), ("Delete resource?", "Bin", 22d), ("Open game", "OpenFolder", 22d),
                    ("Delete game?", "Bin", 22d), ("Delete checkpoint permanently?", "Bin", 22d),
                    ("Activity fault #1", "ActivityFault", 22d), ("Update details", "Change", 22d),
                    ("Rename resource", "EditorChange", 22d)
                })
                {
                    var path = icons.GetField(glyph)!.GetRawConstantValue()!;
                    titles.Children.Add(size == 23
                        ? (Control)icons.GetMethod("Title")!.Invoke(null, new[] { text, path, size })!
                        : (Control)icons.GetMethod("OverlayTitle")!.Invoke(null, new object?[] { text, path, null })!);
                }
                titles.Children.Add((Control)Program.Create("StudioDropdownHeadingView", "Recent prompts", icons.GetField("RecentPrompts")!.GetRawConstantValue()!));
                owner.Width = 440;
                owner.Height = 530;
                owner.Content = titles;
                Program.Pump(Task.Delay(80));
                failures += ComposedAlignmentChecks.Audit(titles, "overlay-headings");
                using var sample = new RenderTargetBitmap(new PixelSize(440, 530));
                sample.Render(owner);
                sample.Save(Path.Combine(AppContext.BaseDirectory, "overlay-headings.png"));
                Check(failures == 0, "Panel and overlay heading ink aligns");
                CheckDisplayHeadings(owner, icons);
            }
            finally
            {
                ((IDisposable)activities).Dispose();
                owner.Close();
            }
            GameTabChecks.Run(true);
            Console.WriteLine("PASS Panel and overlay heading checks.");
        }

        private static void CheckDisplayHeadings(Window owner, Type icons)
        {
            var manager = AlignmentViewerChecks.Agents();
            using var lifetime = (IDisposable)manager;
            var identity = (Grid)Program.Field(manager, "_identity");
            ((Panel)identity.Parent!).Children.Remove(identity);
            var editor = (TextBlock)Program.Field(manager, "_editorTitle");
            var landing = (Control)Program.Create("LandingPageView");
            var rows = new StackPanel { Spacing = 10 };
            rows.Children.Add(landing);
            foreach (var (text, glyph) in new[] { ("User saves", "User"), ("Rename game", "EditorChange"),
                ("City lights", "Joystick"), ("Sector Zero", "Joystick") })
            {
                var path = icons.GetField(glyph)!.GetRawConstantValue()!;
                rows.Children.Add((Control)icons.GetMethod("Title")!.Invoke(null, new object[] { text, path, 16d })!);
            }
            rows.Children.Add(identity);
            owner.Content = rows;
            Program.Pump(Task.Delay(100));
            var logo = landing.GetVisualDescendants().OfType<Image>().Single();
            var brand = landing.GetVisualDescendants().OfType<TextBlock>().Single(item => item.Text == "Game Studio");
            ComposedAlignmentChecks.CheckOverlayTitle(owner, logo, brand);
            foreach (var row in rows.Children.OfType<Grid>().Where(row => row != identity))
                ComposedAlignmentChecks.CheckOverlayTitle(owner, (Viewbox)row.Children[0], (TextBlock)row.Children[1]);

            var original = ComposedAlignmentChecks.HeadingBaseline(editor, owner);
            foreach (var name in new[] { "Alpha", "Claude" })
            {
                editor.Text = name;
                Program.Pump(Task.Delay(80));
                ComposedAlignmentChecks.CheckOverlayTitle(owner, (Control)Program.Field(manager, "_editorIcon"), editor);
                Check(Math.Abs(ComposedAlignmentChecks.HeadingBaseline(editor, owner) - original) <= 0.5,
                    "Agent name changes preserve the editor baseline");
                using var sample = new RenderTargetBitmap(new PixelSize(440, 530));
                sample.Render(owner);
                sample.Save(Path.Combine(AppContext.BaseDirectory, $"display-headings-{name}.png"));
            }
            owner.Content = null;
        }

        private static void Check(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }
    }
}
