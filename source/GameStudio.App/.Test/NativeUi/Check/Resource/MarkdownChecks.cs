using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using GameStudio.Engine;

namespace GameStudio.App.NativeUiTests
{
    internal static class MarkdownChecks
    {
        public static void Run()
        {
            const string initial = "# Old Harbour\n\nThe **lighthouse** guides the fleet past *Beacon Rock*.\n\n## First visit\n\n- Speak to the keeper\n- Inspect the brass key\n\n> Return here after sunset.\n\n```js\nlight.on = true;\n```\n\n| Item | Cost |\n| --- | --- |\n| Lantern | 12 |\n";
            var root = Path.Combine(AppContext.BaseDirectory, "markdown-" + Guid.NewGuid().ToString("N"));
            var library = new ResourceLibraryStore(Path.Combine(root, "Workspace"));
            var owner = new Window { Width = 1220, Height = 820, Position = new PixelPoint(-3000, 0), ShowActivated = false };
            owner.Show();

            try
            {
                foreach (var filename in new[] { "Harbour.md", "Keeper.MARKDOWN", "Story.txt" })
                {
                    var id = "resource-" + Guid.NewGuid().ToString("N");
                    var directory = library.CreateStagingAsync(id, CancellationToken.None).GetAwaiter().GetResult();
                    File.WriteAllText(Path.Combine(directory, filename), initial);
                    var draft = library.CompleteCaptureAsync(id, Path.GetFileNameWithoutExtension(filename), "Atlas", filename, CancellationToken.None).GetAwaiter().GetResult();
                    var saved = library.SaveAsync(draft, draft.Name, null, CancellationToken.None).GetAwaiter().GetResult();
                    library.DiscardAsync(id).GetAwaiter().GetResult();
                    var show = Assembly.Load("GameStudio.App").GetType("GameStudio.App.ResourcePreviewView")!.GetMethod("ShowSavedAsync")!;
                    Task Open()
                        => (Task)show.Invoke(null, new object?[] { owner, saved, null, new[] { saved.Name }, true, library })!;
                    var open = Open();
                    Window Dialog()
                        => owner.OwnedWindows.Single();
                    Control? Find(string name)
                        => owner.OwnedWindows.SelectMany(view => view.GetVisualDescendants().OfType<Control>())
                        .FirstOrDefault(control => AutomationProperties.GetAutomationId(control) == name);
                    void Click(string name)
                        => ((Button)Find(name)!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    bool Has(string text)
                        => Find("ResourceMarkdownPreview")?.GetVisualDescendants().OfType<SelectableTextBlock>()
                        .Any(item => item.Inlines!.OfType<Avalonia.Controls.Documents.Run>().Any(run => run.Text == text)) == true;

                    Wait(() => Find("ResourceTextEditor") != null, "Editor opens for " + filename);
                    Program.Pump(Task.Delay(300));
                    var input = (TextBox)Find("ResourceTextEditor")!;
                    if (filename.EndsWith(".txt", StringComparison.Ordinal))
                    {
                        Wait(() => input.IsVisible && Find("ResourcePreviewMode") == null, "Plain text stays in Edit");
                        Dialog().Close();
                        Program.Pump(open);
                        continue;
                    }

                    Program.Pump(Task.Delay(350));
                    using (var bitmap = new RenderTargetBitmap(new PixelSize((int)Dialog().ClientSize.Width, (int)Dialog().ClientSize.Height)))
                    {
                        bitmap.Render(Dialog());
                        bitmap.Save(Path.Combine(AppContext.BaseDirectory, "markdown.png"));
                    }

                    Wait(() => !input.IsVisible && Has("Old Harbour") && Has("Lantern"), "Saved Markdown opens as headings and a table");
                    var read = (Button)Find("ResourcePreviewMode")!;
                    var copy = (Button)Find("ResourceCopySource")!;
                    Wait(() => Equals(read.Content, "Read") && copy.Bounds.Height == 34 && read.Bounds.Height == 26,
                        "Markdown uses the compact Read and Edit toolbar with Copy");
                    Click("ResourceEditMode");
                    Wait(() => input.IsVisible && input.Text == initial, "Edit preserves literal source");
                    const string revised = "# Revised harbour\n\n**New** draft\n\n<script>alert(1)</script>\n";
                    input.Text = revised;
                    Click("ResourcePreviewMode");
                    Wait(() => Has("Revised harbour") && File.ReadAllText(saved.Files[0].Path) == initial, "Draft previews without a write");
                    Click("ResourceTextReset");
                    Wait(() => Has("Old Harbour") && input.Text == initial, "Undo refreshes preview");
                    Click("ResourceEditMode");
                    input.Text = revised;
                    Click("ResourcePreviewMode");
                    Click("ResourceSaveEdits");
                    Wait(() => !Find("ResourceSaveEdits")!.IsEnabled && File.ReadAllText(saved.Files[0].Path) == revised, "Save writes exact Markdown from Preview");
                    Dialog().Close();
                    Program.Pump(open);
                    open = Open();
                    Wait(() => Has("Revised harbour"), "Reopening shows the saved draft");
                    Program.Pump(Task.Delay(300));
                    Dialog().Close();
                    Program.Pump(open);
                }
            }
            finally
            {
                owner.Close();
                FixtureFolders.Delete(root);
            }
        }

        private static void Wait(Func<bool> ready, string message)
        {
            var deadline = DateTime.UtcNow.AddSeconds(12);
            while (!ready() && DateTime.UtcNow < deadline)
                Program.Pump(Task.Delay(30));

            if (!ready())
                throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }
    }
}
