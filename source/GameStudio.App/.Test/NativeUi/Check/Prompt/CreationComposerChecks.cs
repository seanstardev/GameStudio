using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using GameStudio.Engine;

namespace GameStudio.App.NativeUiTests
{
    internal static class CreationComposerChecks
    {
        internal static void Run()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "creation-composer-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(root);
            var library = new ResourceLibraryStore(Path.Combine(root, "Workspace"));
            var importing = library.ImportHtmlAsync("sector-zero-industrial-prototype.html", System.Text.Encoding.UTF8.GetBytes("<!doctype html><title>Pinball prototype</title>"));
            Program.Pump(importing);
            var resource = importing.Result;
            var input = new TextBox { Text = "Keep the prototype and this draft.", AcceptsReturn = true };
            var composer = (Control)Program.Create("CreationComposerView", input);
            Call(composer, "SetResource", resource, true);

            var window = new Window { Content = composer, Width = 760, Height = 300, Position = new PixelPoint(-3000, 30), ShowActivated = false,
                Background = Brushes.DarkSlateGray };

            try
            {
                window.Show();
                input.Focus();
                input.SelectionStart = 5;
                input.SelectionEnd = 14;
                foreach (var scenario in new[] { (760, 300, "Attached preview"), (760, 210, "Attached preview"), (330, 300, "Short preview"), (760, 110, "Short preview"), (330, 110, "Short preview"), (220, 110, "Short preview"), (220, 300, "Short preview") })
                {
                    window.Width = scenario.Item1;
                    window.Height = scenario.Item2;
                    Program.Pump(Task.Delay(120));
                    var layout = (string)composer.GetType().GetProperty("Presentation")!.GetValue(composer)!;
                    Check(layout == scenario.Item3, "Measured composer dimensions select " + scenario.Item3);
                    Check(input.IsFocused && input.Text == "Keep the prototype and this draft." && input.SelectionStart == 5 && input.SelectionEnd == 14,
                        "Responsive reflow retains the attached input, text, focus and selection");
                    var card = composer.GetVisualDescendants().OfType<Border>().Single(control => AutomationProperties.GetAutomationId(control) == "StartingPointCard");
                    Check(card.Bounds.Right <= composer.Bounds.Width && card.Bounds.Bottom <= composer.Bounds.Height && input.Bounds.Height >= 30,
                        "The resource card and usable input stay inside the composer");
                    var icon = composer.GetVisualDescendants().Single(control => AutomationProperties.GetAutomationId(control) == "StartingPointHtmlIcon");
                    var name = composer.GetVisualDescendants().OfType<TextBlock>().Single(control => control.Text == resource.Name);
                    Check(icon.IsVisible && icon.TranslatePoint(new Point(), composer)!.Value.X < name.TranslatePoint(new Point(), composer)!.Value.X,
                        "Both long presentations place the HTML file icon immediately before the resource name");
                    Check(card.Bounds.Width > composer.Bounds.Width - 20 && input.Bounds.Width == composer.Bounds.Width,
                        "Both starting-point presentations and input retain the full available width");

                    if (layout == "Short preview" && scenario.Item1 >= 340)
                    {
                        var captions = new[] { name }.Concat(card.GetVisualDescendants().OfType<TextBlock>()
                            .Where(text => text.Text is "Starting point" or "View")).ToArray();

                        var baselines = captions.Select(text => text.TranslatePoint(new Point(0, (double)text.GetType().GetProperty("RenderedBaseline")!.GetValue(text)!), composer)!.Value.Y).ToArray();
                        Check(baselines.Length == 2 && baselines.Max() - baselines.Min() < 0.1,
                            "Short-row name and Starting point have the same rendered text baseline");
                        var preview = card.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "StartingPointView");
                        Check(preview.Content is Viewbox && preview.IsEffectivelyVisible
                            && Math.Abs(preview.TranslatePoint(new Point(0, preview.Bounds.Height / 2), name)!.Value.Y - name.Bounds.Height / 2) <= 1,
                            "The icon-only preview stays centred beside the short-row name");
                    }

                    if (scenario.Item1 < 340)
                    {
                        Check(card.GetVisualDescendants().OfType<TextBlock>().All(text => text.Text != "Starting point")
                            && card.GetVisualDescendants().OfType<Button>().All(button => AutomationProperties.GetAutomationId(button) != "StartingPointView"),
                            "Narrow rows drop the role pill and View action so the name gets the available width");
                        Check(name.TextTrimming == TextTrimming.CharacterEllipsis && name.Bounds.Width > card.Bounds.Width - 70
                            && Equals(ToolTip.GetTip(name), resource.Name),
                            "Narrow rows retain the name, ellipsis trimming and full-name tooltip");
                        if (scenario.Item1 == 220)
                        {
                            Check(name.TextLayout.TextLines[0].HasCollapsed,
                                "The long starting-point name actually renders an ellipsis at the narrowest width");
                            var nameRight = name.TranslatePoint(new Point(name.Bounds.Width, 0), composer)!.Value.X;
                            Check(nameRight <= card.Bounds.Right - 9 && card.ClipToBounds,
                                "The name and its ellipsis stay inside the card's padded boundary");
                        }
                    }

                    using var image = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height));
                    image.Render(window);
                    image.Save(Path.Combine(AppContext.BaseDirectory, "creation-composer-" + scenario.Item1 + "-" + scenario.Item2 + ".png"));
                }
                window.Width = 760;
                window.Height = 110;
                Program.Pump(Task.Delay(120));
                Check(composer.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Starting point"),
                    "Widening the composer restores its role pill and View action");
                var previews = 0;
                composer.GetType().GetEvent("PreviewRequestedEvt")!.AddEventHandler(composer, (Action<ResourceBundleDto>)(bundle => { if (ReferenceEquals(resource, bundle)) previews++; }));
                composer.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "StartingPointView")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(previews == 1, "Every presentation shares the same bound-resource View action");
                Call(composer, "SetResource", resource, false);
                Program.Pump(Task.Delay(40));
                Check(composer.GetVisualDescendants().OfType<Border>().Single(control => AutomationProperties.GetAutomationId(control) == "StartingPointCard").IsVisible == false,
                    "The resource presentation can hide without replacing the input");

                window.Content = null;
                var draft = new TextBox();
                var history = Program.Create("PromptHistoryView", draft);
                var workspace = (Control)Program.Create("PromptWorkspaceView", draft, history);
                window.Content = workspace;
                window.Width = 860;
                window.Height = 400;
                var bar = (Control)Program.Create("PostingBarView", Program.Create("SourceContextView"), Program.Create("StudioCheckBoxUI"));
                Call(bar, "AttachWorkspace", workspace);
                Call(workspace, "SetCreation", true, true, resource);
                Program.Pump(Task.Delay(80));
                var projectTab = (Button)Program.Field(bar, "_project");
                Check(AutomationProperties.GetName(draft) == "Port game" && AutomationProperties.GetName(projectTab) == "Port game"
                    && projectTab.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Port game"),
                    "The bound starting point labels both the editor and the project action Port game");
                var createPath = (string)workspace.GetType().Assembly.GetType("GameStudio.App.StudioIcons")!.GetField("CreateGame")!.GetRawConstantValue()!;
                var expectedGeometry = Geometry.Parse(createPath).ToString();
                Check(projectTab.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Any(path => path.Data?.ToString() == expectedGeometry),
                    "The port action uses the New game glyph");
                var mode = workspace.GetType().GetProperty("SelectedMode")!.PropertyType;
                Call(workspace, "SelectMode", Enum.Parse(mode, "PromptOnly"));
                Check(workspace.GetVisualDescendants().OfType<Border>().Single(control => AutomationProperties.GetAutomationId(control) == "StartingPointCard").IsVisible == false,
                    "Ask agent does not automatically include the prototype");
                Call(workspace, "SelectMode", Enum.Parse(mode, "Project"));
                Call(workspace, "SetCreation", false, true, resource);
                Check(AutomationProperties.GetName(draft) == "Request changes" && AutomationProperties.GetName(projectTab) == "Request changes",
                    "Applied creation state restores Request changes");
                Call(bar, "AttachWorkspace", (object)null!);
                Call(workspace, "SetCreation", true, true, resource);
                Call(bar, "SetCreation", true);
                Call(bar, "AttachWorkspace", workspace);
                window.Content = workspace;
                window.Height = 300;
                Program.Pump(Task.Delay(80));
                var upload = (Control)Program.Field(bar, "_project");
                Check(AutomationProperties.GetName(upload) == "Port game"
                    && upload.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Any(),
                    "Reattaching a loaded starting-point project restores Port game with its existing upload vector");
                using (var iconPreview = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height)))
                {
                    iconPreview.Render(window);
                    iconPreview.Save(Path.Combine(AppContext.BaseDirectory, "create-game-upload-icon.png"));
                }

            }
            finally
            {
                window.Close();
                Program.Pump(library.DiscardAsync(resource.Id));
                FixtureFolders.Delete(root);
            }
        }

        private static void Call(object target, string method, params object[] arguments)
            => target.GetType().GetMethod(method)!.Invoke(target, arguments);

        private static void Check(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }
    }
}
