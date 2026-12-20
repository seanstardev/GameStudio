using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using GameStudio.Engine;

namespace GameStudio.App.NativeUiTests
{
    internal static class MultipartUploadChecks
    {
        internal static void Run()
        {
            var first = Program.Create("AgentDefinitionDto", "first", "First", "favicon", "https://example.invalid/", "", false, "", Array.Empty<string>());
            var second = Program.Create("AgentDefinitionDto", "second", "Second", "favicon", "https://example.invalid/", "", false, "", Array.Empty<string>());
            var definitions = Array.CreateInstance(first.GetType(), 2);
            definitions.SetValue(first, 0);
            definitions.SetValue(second, 1);
            var catalog = Program.Create("AgentCatalogDto", definitions, Array.Empty<string>());
            var manager = (Control)Program.Create("AgentManagerView", catalog, null!);
            var window = new Window { Content = manager, Width = 930, Height = 850, Position = new PixelPoint(-3000, 30), ShowActivated = false };
            window.Show();

            try
            {
                var size = (Control)Program.Field(manager, "_uploadSize");
                Check(size.Parent is StackPanel { IsVisible: false },
                    "The complete project part size section, including its divider, is hidden without removing the settings control");

                var slider = size.GetVisualDescendants().OfType<Slider>().Single();
                var count = (TextBlock)Program.Field(size, "_count");
                Check(slider.Value == slider.Maximum && size.GetType().GetProperty("SelectedBytes")!.GetValue(size) == null,
                    "Every existing agent starts at the rightmost Full file position");
                Check(count.Text!.Contains("Open a game"), "No-game state does not fabricate a part count");
                Check(((Canvas)Program.Field(size, "_notches")).Children.Count == SourceUploadSize.Steps.Count,
                    "Every selectable step has a visible notch");
                var labels = ((Canvas)Program.Field(size, "_markers")).Children.OfType<TextBlock>().ToArray();
                Check(labels.Length == SourceUploadSize.Steps.Count && labels.Any(label => label.Text == "98\nKiB\nRecommended")
                    && labels.Last().Text == "Full\nfile", "Every notch labels its part size, including Recommended and Full file");
                var root = FixtureFolders.Checkout;
                var source = SourceExport.PrepareAsync(File.ReadAllBytes(Path.Combine(root, "source/GameStudio.Content/Data/Template/game-template.html")), File.ReadAllText(Path.Combine(root, "source/GameStudio.Content/Data/Agent/agent-reference.txt"))).GetAwaiter().GetResult();
                manager.GetType().GetMethod("SetUploadPreview")!.Invoke(manager, new object[] { source, "Preview game" });
                Program.Pump(Task.Delay(400));
                Check(count.Text == "Preview game · Upload: 1 project file", "Full file preview describes one prepared project file");
                slider.Value = SourceUploadSize.Steps.ToList().IndexOf(SourceUploadSize.RecommendedBytes);
                WaitFor(() => count.Text?.Contains("Calculating") == false);
                Check((int)size.GetType().GetProperty("SelectedBytes")!.GetValue(size)! == 100000,
                    "Recommended step stores exactly 100,000 bytes");
                var expected = source.ProjectAttachments(false, 100000).Count;
                Check(count.Text == "Preview game · Upload: " + expected + " project part file" + (expected == 1
                        ? ""
                        : "s"),
                    "Live preview uses the actual literal formatter result: " + count.Text);
                var format = Program.Field(manager, "_diffFormat");
                var formatType = first.GetType().Assembly.GetType("GameStudio.App.AgentDiffFormatEnum")!;
                format.GetType().GetMethod("Select")!.Invoke(format, new[] { Enum.Parse(formatType, "AiderExplicit") });
                WaitFor(() => count.Text?.Contains("Calculating") == false);
                expected = source.ProjectAttachments(true, 100000).Count;
                Check(count.Text == "Preview game · Upload: " + expected + " project part file" + (expected == 1
                        ? ""
                        : "s"),
                    "Changing patch format refreshes the count using Explicit encoding");
                foreach (var value in new[] { 0d, 4d, 1d, 2d, slider.Maximum })
                    slider.Value = value;
                WaitFor(() => count.Text?.Contains("Calculating") == false);
                Check(count.Text == "Preview game · Upload: 1 project file", "Superseded slider calculations cannot overwrite the latest Full file result");
                slider.Value = 2;
                manager.GetType().GetMethod("SelectAgent", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(manager, new object[] { "second" });
                Check(slider.Value == slider.Maximum, "Another agent retains its own default Full file preference");
                manager.GetType().GetMethod("SelectAgent", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(manager, new object[] { "first" });
                Check((int)size.GetType().GetProperty("SelectedBytes")!.GetValue(size)! == 100000,
                    "Switching agents preserves the first agent's unsaved size selection");
                WaitFor(() => count.Text?.Contains("Calculating") == false);
                ((Button)Program.Field(manager, "_integrationTab")).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                var integration = (Control)Program.Field(manager, "_integrationCard");
                integration.BringIntoView();
                Program.Pump(Task.Delay(200));
                using var image = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height));
                image.Render(window);
                image.Save(Path.Combine(AppContext.BaseDirectory, "agent-settings-multipart.png"));
                window.Width = 520;
                Program.Pump(Task.Delay(250));
                integration.BringIntoView();
                Program.Pump(Task.Delay(150));
                using var narrow = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height));
                narrow.Render(window);
                narrow.Save(Path.Combine(AppContext.BaseDirectory, "agent-settings-multipart-narrow.png"));
                manager.GetType().GetMethod("SetUploadPreview")!.Invoke(manager, new object?[] { null, null });
                Check(count.Text!.Contains("Open a game"), "Clearing the game invalidates old preview text immediately");
            }
            finally
            {
                window.Close();
                ((IDisposable)manager).Dispose();
            }

            CheckProductionExport();
        }

        private static void CheckProductionExport()
        {
            var folder = Path.Combine(AppContext.BaseDirectory, "source-bridge-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(folder);
            var app = System.Reflection.Assembly.Load("GameStudio.App");
            var service = app.GetType("GameStudio.App.EngineBridgeService")!;
            var log = Program.Create("AppLog", Path.Combine(folder, "Workspace"));
            app.GetType("GameStudio.App.Program")!.GetProperty("ErrorLog")!.SetValue(null, log);
            var previous = ContainerCodec.Bridge;
            service.GetMethod("Start")!.Invoke(null, null);

            try
            {
                var work = Task.Run(async () =>
                {
                    var root = Path.Combine(FixtureFolders.Checkout, "source", "GameStudio.Content", "Data");
                    var game = File.ReadAllBytes(Path.Combine(root, "Template", "game-template.html"));
                    var reference = File.ReadAllText(Path.Combine(root, "Agent", "agent-reference.txt"));
                    var export = await SourceExport.PrepareAsync(game, reference);
                    var parts = export.ProjectAttachments(true, 4096);

                    var request = SourceExport.ComposeRequest(new
                    {
                        mode = "project", task = "Example task", format = "v4a", id = "diff-example",
                        uploadId = "0123456789ab", template = File.ReadAllText(Path.Combine(root, "Agent", "Prompt", "project-prompt.txt")),
                        syntax = File.ReadAllText(Path.Combine(root, "Agent", "Patch", "v4a.txt")), inventory = export.Inventory,
                        sources = new[] { new { name = "project-0123456789ab.txt", bytes = System.Text.Encoding.UTF8.GetByteCount(export.Corpus) } }
                    });

                    return request.GetProperty("launch").GetString()!.Contains("Example task", StringComparison.Ordinal)
                        && request.GetProperty("instructions").GetString()!.Contains("diff-example", StringComparison.Ordinal)
                        && parts.Count > 1 && parts.Last().Text.Contains("agent-reference.txt", StringComparison.Ordinal)
                        && export.Corpus.EndsWith(reference, StringComparison.Ordinal)
                        && export.Attachment(explicitLines: true).Text.Contains("Source terminators (JSON)", StringComparison.Ordinal);
                });

                Program.Pump(work, 60);
                Check(work.GetAwaiter().GetResult(), "Dedicated WebView produces full and multipart project exports");
            }
            finally
            {
                service.GetMethod("Stop")!.Invoke(null, null);
                ContainerCodec.Bridge = previous;
            }
        }

        private static void WaitFor(Func<bool> ready)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (ready() == false && clock.Elapsed < TimeSpan.FromSeconds(8))
                Program.Pump(Task.Delay(30));
        }

        private static void Check(bool value, string description)
        {
            if (value == false)
                throw new InvalidOperationException(description);

            Console.WriteLine("PASS " + description);
        }
    }
}
