using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using static GameStudio.Build.BuildFiles;

namespace GameStudio.Build
{
    /// <summary>Assembles the standalone viewer and the identical embedded Studio resource.</summary>
    internal static class ExplorerPage
    {
        private static string Page(string file)
            => Read(Explorer + "/" + file);
        private static string StripExports(string code)
            => Regex.Replace(code, "(?m)^export ", "");
        private static string Library(string name)
            => StripExports(Read(Engine + "/Library/" + name + ".mjs"));

        internal static string Generate()
        {
            var logo = Read(Assets + "/studio-explorer.svg").Trim();

            var palette = Regex.Matches(logo, "id=\"(disc|monogram)\"[^>]*data-theme-fill=\"(#[0-9a-fA-F]{6})\"")
                .Select(item => "--se-" + item.Groups[1].Value + ":" + item.Groups[2].Value + ";");

            string[] scripts = ["highlighting", "navigation", "connections", "projects", "diagnostics", "prompt", "preview", "sample-view"];

            var projects = "const agentIconContrast=" + Quote(new Artwork().AgentIconContrast) + ";\n"
                + "const syntaxWorkerSource=" + Quote(BrowserLibrary.Worker()) + ";\n"
                + string.Join('\n', scripts.Select(name => Page(name + ".js"))) + "\ninstallPromptResize();";

            return Page("explorer.html")
                .Replace("{{STUDIO_VERSION}}", StudioVersion())
                .Replace("<!-- STUDIO_ICONS -->", "<!-- " + Read(BuildRoot + "/Lucide-LICENSE.txt") + "-->\n" + Symbols())
                .Replace("<!-- PE_LOGO -->", logo)
                .Replace("/* EXPLORER_RUNTIME */", RuntimeCode())
                .Replace("/* EXPLORER_CHECKS */", Page("checks.js"))
                .Replace("/* EXPLORER_PICKER */", Page("picker.js"))
                .Replace("/* EXPLORER_PROJECTS */", projects)
                .Replace("<!-- LOADING_GRAPHIC -->", Artwork.Spinner)
                .Replace("/* EXPLORER_LOADING */", Page("loading.js"))
                .Replace("/* LOADING_STYLE */", Artwork.SpinnerCss)
                .Replace("/* EXPLORER_CSS */", Page("explorer.css") + "\n:root{" + string.Concat(palette) + "}");
        }

        private static string Symbols()
        {
            var art = new Artwork();
            var symbols = JsonSerializer.Deserialize<Dictionary<string, string>>(Page("symbols.json"))!;
            var lines = new List<string>();
            foreach (var (id, name) in symbols)
            {
                var paint = name is "JavaScript" or "Agent"
                    ? " fill=\"currentColor\" fill-rule=\"evenodd\" stroke=\"none\""
                    : "";

                lines.Add($"<symbol id=\"{id}\" viewBox=\"0 0 24 24\"><path{paint} d=\"{art.PathData(name)}\"/></symbol>");
            }

            return string.Join('\n', lines);
        }

        private static string RuntimeCode()
        {
            var library = new BrowserLibrary();
            var worker = "const sources=" + Json(library.Modules()) + ";\n" + BrowserLibrary.Loader + "\n" + Page("publication-worker.js");
            var defaults = Read("GameStudio.App/Agent/AgentDiffFormats.cs");
            var format = Regex.Match(defaults, "DefaultFormat\\s*\\{\\s*get;\\s*\\}\\s*=\\s*\"(aider|v4a)\"");
            if (format.Success == false)
                throw new InvalidDataException("Cannot read Studio default patch format.");

            var text = new Dictionary<string, string>
            {
                ["movement.txt"] = Page("Samples/movement.txt"),
                ["palette.json"] = Page("Samples/palette.json")
            };

            var lines = new List<string>
            {
                "const publisherWorkerSource=" + Quote(worker) + ";",
                StripExports(Page("source-icon.mjs")),
                "const sampleMedia=" + SampleMedia() + ";",
                "const sampleText=" + Quote(text) + ";",
                "const exampleGame=" + Quote(new { html = Page("Samples/three.html") }) + ";",
                "const bundledFiles=" + BundledFiles() + ";",
                "const sourceFingerprints=" + Fingerprints() + ";",
                "const {presentGame,FrameSession,ModeSession,LifecycleSession,LIFECYCLE_CHANNEL}=(()=>{"
            };

            foreach (var name in new[] { "game-audio", "game-frame", "frame-session", "mode-values", "mode-session", "lifecycle-session" })
                lines.Add(StripExports(Regex.Replace(Read(Shell + "/" + name + ".js"), "(?m)^import .*$", "")));

            lines.AddRange([
                "return {presentGame,FrameSession,ModeSession,LifecycleSession,LIFECYCLE_CHANNEL};})();",
                "/* shared-catalog-codec:start */", Read(Runtime + "/catalog-codec.js").Trim(), "/* shared-catalog-codec:end */",
                "const exportSettings=" + Quote(new { defaultFormat = format.Groups[1].Value }) + ";",
                "const protectedPaths=new Set(" + Quote(library.ProtectedPaths.Select(path => path.ToLowerInvariant())) + ");",
                "const openProjectImage=(()=>{",
                "const {hash,readPayload,dataRevision}=(()=>{", Library("record-values"), "return {hash,readPayload,dataRevision};})();",
                Regex.Replace(Library("game-reader"), @"(?m)^import .* from '\./record-values\.mjs';", ""),
                "return input=>openImage(input,decodeCatalog);})();", Library("project-source"), Library("request-composer")
            ]);

            return string.Join('\n', lines).Replace("</script", "<\\/script", StringComparison.OrdinalIgnoreCase);
        }

        // Package only the template and reference inputs listed for offline use.
        private static string BundledFiles()
        {
            var paths = JsonSerializer.Deserialize<string[]>(Page("defaults.json"))
                ?? throw new InvalidDataException("Missing Studio Explorer defaults.");

            var files = paths.ToDictionary(
                path => path,
                path => Convert.ToBase64String(Utf8.GetBytes(Read(Content + "/Data/" + path))));

            return Quote(files);
        }

        private static string Fingerprints()
        {
            string[] files = [BuildRoot + "/game-api.json", "GameStudio.App/Agent/AgentDiffFormats.cs", Runtime + "/catalog-codec.js",
                Engine + "/Library/game-reader.mjs", Engine + "/Library/record-values.mjs",
                Engine + "/Library/project-source.mjs", Engine + "/Library/request-composer.mjs"];

            return Quote(files.ToDictionary(file => "source/" + file, file => Hash(Utf8.GetBytes(Read(file).TrimStart('\uFEFF')))));
        }

        private static string SampleMedia()
        {
            var samples = new Dictionary<string, object>();

            (string, string)[] files = [("island.png", "image/png"), ("jump.wav", "audio/wav"),
                ("walk.webm", "video/webm"), ("ship.glb", "model/gltf-binary")];

            foreach (var (name, type) in files)
            {
                var bytes = File.ReadAllBytes(Explorer + "/Samples/" + name);
                var url = "data:" + type + ";base64," + Convert.ToBase64String(bytes);
                samples.Add(name, new { name, size = bytes.Length, media = type.Split('/')[0], url });
            }

            return Quote(samples);
        }
    }
}
