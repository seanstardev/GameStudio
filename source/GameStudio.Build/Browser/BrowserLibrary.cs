using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using static GameStudio.Build.BuildFiles;

namespace GameStudio.Build
{
    /// <summary>Builds one SDK and loader from the Engine sources shared by all three browser hosts.</summary>
    internal sealed class BrowserLibrary
    {
        private const string Library = Engine + "/Library/";
        private readonly JsonObject _api = JsonNode.Parse(Read(BuildRoot + "/game-api.json"))!.AsObject();

        internal BrowserLibrary()
        {
            foreach (var item in _api)
            {
                var module = item.Value!;
                var text = Read(Shell + "/" + module["source"]);

                module["text"] = item.Key == "host/storage.js"
                    ? new StorageAdapter().Package(text)
                    : text;
            }
        }

        internal string Api
            => Json(_api);

        internal IEnumerable<string> ProtectedPaths
            => _api.Select(item => item.Key).Concat(["project-manifest.json", "host/bridge.js"]);

        internal static string Loader
            => Read(Shell + "/module-loader.js").TrimEnd();

        internal static string Worker()
        {
            const string folder = BuildRoot + "/Highlighting/";
            var prism = Verified(folder + "vendor/prism.min.js", "fb2cea7f69c70f4d1578b53da1eab9b0b00728e2f7d5d3c357becf895f4e8a64");

            return "/*! PrismJS 1.30.0\n" + Read(folder + "vendor/prism.LICENSE")
                + "\n*/\nself.Prism={disableWorkerMessageHandler:true};\n" + prism + "\n" + Read(folder + "tokenize.js");
        }

        internal Dictionary<string, string> Modules()
        {
            var modules = new Dictionary<string, string>();
            foreach (var name in new[] { "storage-values.js", "module-validation.js", "module-plan.js", "vendor/acorn.js", "vendor/module-lexer.js" })
                modules.Add(name, Read(Shell + "/" + name));

            string[] names = ["game-reader", "game-publisher", "game-html", "record-values", "request-composer",
                "project-source", "data-format", "record-plan", "user-record", "vendor/fracturedjsonjs-5.1.0"];

            foreach (var name in names)
                modules.Add(Library + name + ".mjs", Read(Library + name + ".mjs"));

            const string deflate = Library + "vendor/pako-deflate-3.0.3.mjs";
            modules.Add(deflate, Verified(deflate, "e266e30a723e83b8ffe5b1c750fa32d6004449d178de438e95c55f677765ff3d"));
            modules.Add("publishing-tools.mjs", Read(BuildRoot + "/publishing-tools.mjs").Replace("from './Shell/", "from './"));
            modules.Add("publisher-assets.js", RuntimeModule());

            string[] licenses = [Shell + "/vendor/acorn.LICENSE", Shell + "/vendor/es-module-lexer.LICENSE",
                Engine + "/ThirdParty/pako-LICENSE.txt", Engine + "/ThirdParty/FracturedJsonJs-LICENSE.txt"];

            modules.Add("licenses", string.Join('\n', licenses.Select(Read)));

            return modules;
        }

        private string RuntimeModule()
        {
            var decoder = Read(Runtime + "/catalog-codec.js");
            var template = Read(Runtime + "/loader.js");
            foreach (var marker in new[] { "/* protected-paths */", "/* catalog-decoder */" })
            {
                if (template.Split(marker).Length != 2)
                    throw new InvalidDataException("Expected one loader marker " + marker);
            }

            var loader = template.Replace("/* protected-paths */", Json(ProtectedPaths.Order(StringComparer.Ordinal)))
                .Replace("/* catalog-decoder */", decoder);

            if (loader.Contains("</script", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Unsafe script terminator in game loader.");

            return decoder + "\nexport {decodeCatalog};\nexport const loader = " + Json(loader)
                + ";\nexport const gameApi = " + Api + ";\n";
        }
    }
}
