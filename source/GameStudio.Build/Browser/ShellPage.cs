using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using static GameStudio.Build.BuildFiles;

namespace GameStudio.Build
{
    /// <summary>The publishing bridge deliberately excludes the offline editor UI.</summary>
    internal static class ShellPage
    {
        private const string ModuleLoader = "const sources=JSON.parse(document.getElementById('gamestudio-shell').textContent);";

        internal static string Bridge()
        {
            var modules = new BrowserLibrary().Modules();
            modules.Add("engine-bridge.js", Read(Shell + "/engine-bridge.js"));

            return "<!doctype html><meta charset=\"utf-8\"><script type=\"application/json\" id=\"gamestudio-shell\">"
                + Quote(modules) + "</script><script>(async()=>{" + ModuleLoader + BrowserLibrary.Loader
                + "await import(await moduleUrl(\"engine-bridge.js\"));})().catch(()=>chrome.webview.postMessage(\"failed\"));</script>";
        }

        internal static string Editor(Artwork art)
        {
            var modules = new BrowserLibrary().Modules();

            string[] names = ["browser-store", "index-store", "index-session", "lifecycle-session", "game-frame",
                "game-audio", "volume-bars", "game-controls", "frame-session", "mode-values", "mode-session",
                "storage-values", "authored-data", "read-only-storage", "wrapper-theme", "host-startup", "local-services",
                "user-saves", "main"];

            foreach (var name in names)
                modules[name + ".js"] = Read(Shell + "/" + name + ".js");

            modules.Add("catalog-codec.js", Read(Runtime + "/catalog-codec.js") + "\nexport {decodeCatalog};\n");
            var page = Read(Shell + "/studio.template.html").Replace("{{header}}", Read(Shell + "/header.html"));

            // Expand only the template. Inserted code and game strings are never interpreted as placeholders.
            return Regex.Replace(page, @"\{\{([\w.:]+)\}\}", match => match.Groups[1].Value switch
            {
                "studioIcon" => Artwork.Logo,
                "css" => Artwork.SpinnerCss + Read(Shell + "/theme.css"),
                "gameWindow" => art.Mark("GameWindow").Replace("<svg ", "<svg class=\"empty-art\" "),
                "spinner" => Artwork.Spinner,
                "levels" => string.Concat(Enumerable.Range(0, 24).Select(VolumeBar)),
                "artwork.icons.Sound" => art.PathData("Sound"),
                "artwork.icons.Muted" => art.PathData("Muted"),
                "loader" => Read(Shell + "/startup.template.js").TrimEnd().Replace("{{moduleLoader}}", ModuleLoader + BrowserLibrary.Loader),
                "modules" => Quote(modules),
                var key when key.StartsWith("icon:") => art.Icon(key[5..]),
                _ => throw new InvalidDataException("Unknown shell placeholder " + match.Value)
            });
        }

        private static string VolumeBar(int index)
        {
            var level = Math.Round((index + 1) / 24d * 100, MidpointRounding.AwayFromZero);

            return $"<rect data-level=\"{level}\" x=\"{index * 4}\" y=\"0\" width=\"2\" height=\"18\"/>";
        }
    }
}
