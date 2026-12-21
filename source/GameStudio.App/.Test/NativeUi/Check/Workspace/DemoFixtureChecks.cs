using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using GameStudio.Engine;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class DemoFixtureChecks
    {
        public static void Run()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "demo-fixture-workspace");
            FixtureFolders.Use(root);
            var output = Path.Combine(AppContext.BaseDirectory, "shape-demos");
            Directory.CreateDirectory(output);

            var template = ContainerCodec.Read(File.ReadAllText(Path.Combine(FixtureFolders.Checkout,
                "source", "GameStudio.Content", "Data", "Template", "game-template.html")));

            if (FixtureFolders.SampleWorkspace is string samples)
            {
                foreach (var project in Directory.GetDirectories(Path.Combine(samples, "games")))
                {
                    var file = Path.Combine(project, "game.html");
                    if (File.Exists(file) == false)
                        continue;

                    var game = ContainerCodec.Read(File.ReadAllText(file));
                    new ModuleValidator().Validate(game.Resources);
                    Check(game.Resources.Count > 0, Path.GetFileName(project) + " passes canonical container and module validation for demo export");
                }
            }

            var browser = (Control)Program.Create("BrowserView", "DemoFixture");
            var window = new Window { Width = 960, Height = 640, Content = browser, Position = new PixelPoint(-3000, 30), ShowActivated = false };
            window.Show();

            try
            {
                Program.Pump((Task)browser.GetType().GetProperty("WhenInitialized")!.GetValue(browser)!, 40);
                var core = ((CoreWebView2Controller)Program.Field(browser, "_controller")).CoreWebView2;
                foreach (var name in new[] { "Square", "Circle", "Triangle" })
                {
                    var catalog = JsonNode.Parse(template.CatalogJson)!.AsObject();
                    catalog["gameUid"] = "uid_demo_" + name.ToLowerInvariant();

                    var shape = name switch
                    {
                        "Square" => "<rect x='48' y='48' width='160' height='160' rx='12' fill='#55c6f0'/>",
                        "Circle" => "<circle cx='128' cy='128' r='84' fill='#ecad68'/>",
                        _ => "<path d='M128 36 L224 212 L32 212 Z' stroke-linejoin='round' stroke='#a499ef' stroke-width='8' fill='#a499ef'/>"
                    };

                    Replace("host/shell.html", "<!doctype html><html><body><main><svg viewBox='0 0 256 256' role='img' aria-label='" + name
                        + "'>" + shape + "</svg><h1>" + name + "</h1><p>Game Studio demo</p></main></body></html>");
                    Replace("host/theme.css", "html,body{margin:0;min-height:100%;background:#0b1421;color:#d9e8f5;font-family:system-ui}"
                        + "body{min-height:100vh;display:grid;place-items:center}main{text-align:center}svg{width:min(42vw,256px);height:min(42vw,256px);"
                        + "filter:drop-shadow(0 14px 30px #0005)}h1{font-size:28px;font-weight:600;margin:20px 0 6px}p{font-size:13px;color:#829bb1;margin:0}");
                    Replace("host/main.js", "import {gameHost} from './lifecycle.js';\nimport {gameMode} from './mode.js';\n"
                        + "await gameMode.initialize(()=>({accepted:true}));\nawait gameHost.ready();\ndocument.body.dataset.demo='" + name + "';");
                    Replace("agents_docs/README.md", "# " + name + " demo\n\nA non-interactive template-based development fixture.\nNo Data or User saves are used.");
                    var html = ContainerCodec.Write(ContainerCodec.ReadCatalog(catalog.ToJsonString()));
                    var parsed = ContainerCodec.Read(html);
                    new ModuleValidator().Validate(parsed.Resources);
                    Check(parsed.Resources.Any(item => item.Path == "host/storage.js"),
                        name + " retains the actual template container and SDK");
                    var folder = Path.Combine(output, name);
                    Directory.CreateDirectory(folder);
                    File.WriteAllText(Path.Combine(folder, "game.html"), html);
                    core.NavigateToString(html);
                    var ready = false;
                    for (var attempt = 0; attempt < 300 && ready == false; attempt++)
                    {
                        var result = core.ExecuteScriptAsync("document.body.dataset.demo");
                        Program.Pump(result);
                        ready = result.Result == JsonSerializer.Serialize(name);
                        if (ready == false)
                            Program.Pump(Task.Delay(40));
                    }
                    Check(ready, name + " finishes actual standalone startup");
                    Program.Pump(Task.Delay(150));
                    using var image = new MemoryStream();
                    Program.Pump(core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, image));
                    File.WriteAllBytes(Path.Combine(folder, "snap.png"), image.ToArray());
                    Check(image.Length > 1000 && Directory.GetFiles(folder).Length == 2, name + " has only game.html and its rendered snap.png");

                    void Replace(string path, string text)
                    {
                        var entry = catalog["entries"]!.AsArray().Single(item => (string?)item!["path"] == path)!;
                        entry["lines"] = new JsonArray(text.Split('\n').Select(line => (JsonNode?)JsonValue.Create(line)).ToArray());
                    }
                }
            }
            finally
            {
                browser.GetType().GetMethod("CloseBrowser")!.Invoke(browser, null);
                window.Close();
                FixtureFolders.Delete(root);
            }
        }

        private static void Check(bool passed, string message)
        {
            if (passed == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
