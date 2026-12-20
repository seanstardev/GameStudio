using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class ContainerChecks
    {
        internal static void Run()
        {
            var baseline = Fixture();
            var html = ContainerCodec.Write(baseline);
            var reopened = ContainerCodec.Read(html);

            Program.Check(reopened.GameUid == baseline.GameUid, "Container identity round-trip");
            Program.Check(reopened.Resources.Single(resource => resource.Path == "x.js").Text == "a\nb\nc\n", "Source bytes round-trip");
            Program.Check(html.Contains("connect-src 'none'") && html.Contains("img-src data: blob:"), "Offline policy embedded");
            Program.Check(html.Contains("Acornima") == false && html.Contains("node_modules") == false, "No .NET/parser dependencies in published game");

            var planner = new PatchPlanner();
            var aider = "x.js\n<<<<<<< SEARCH\nb\n=======\nB\n>>>>>>> REPLACE\n";
            var v4a = "*** Begin Patch\n*** Update File: x.js\n@@\n-b\n+B\n*** End Patch\n";

            foreach (var body in new[] { aider, v4a })
            {
                var plan = planner.Plan(reopened, body);

                Program.Check(plan.Container.GameUid == reopened.GameUid, "Patches retain the game UID");
                Program.Check(plan.Container.Resources.Single(resource => resource.Path == "x.js").Text == "a\nB\nc\n", "Both formats apply to container");
                Program.Check(reopened.Resources.Single(resource => resource.Path == "x.js").Text == "a\nb\nc\n", "Input container unchanged");
                Program.Check(plan.Operations.Single().Operation == "modify", "Typed edit plan");
            }

            var added = planner.Plan(reopened, "*** Begin Patch\n*** Add File: lib/new.js\n+export const x=1;\n*** Add File: empty.txt\n*** End Patch\n");

            Program.Check(added.Container.Resources.Single(resource => resource.Path == "lib/new.js").Text == "export const x=1;\n", "New module content");
            Program.Check(added.Container.Resources.Single(resource => resource.Path == "empty.txt").Text.Length == 0, "Empty document permitted");

            var moved = planner.Plan(reopened, "*** Begin Patch\n*** Update File: x.js\n*** Move to: moved.js\n@@\n-b\n+B\n*** End Patch\n");

            Program.Check(moved.Container.Resources.Single(resource => resource.Path == "moved.js").Uid == reopened.Resources.Single(resource => resource.Path == "x.js").Uid, "Move retains UID");
            Program.Check(moved.Operations.Select(edit => edit.Operation).SequenceEqual(new[] { "delete", "add" }), "Move operation projection");

            Program.Rejected(() => planner.Plan(reopened, "*** Begin Patch\n*** Add File: X.js\n+conflict\n*** End Patch\n"));
            Program.Expect<InvalidDataException>(() => planner.Plan(reopened, "*** Begin Patch\n*** Delete File: host/main.js\n*** End Patch\n"));

            var moduleError = Program.Rejected(() => planner.Plan(reopened, "*** Begin Patch\n*** Update File: x.js\n@@\n-a\n-b\n-c\n+const broken = ;\n*** End Patch\n"));

            Program.Check(moduleError.Diagnostic.Code == "module-invalid" && moduleError.Diagnostic.SourceLine == 1, "Syntax validation runs before commit");
            Program.Check(moduleError.Message.Contains("Validation stopped"), "Truthful first-error coverage retained");

            ModuleChecks();
            RealContainerChecks();
        }

        internal static GameContainerDto Fixture()
        {
            var paths = new[]
            {
                "project-manifest.json", "host/bridge.js", "host/shell.html",
                "host/main.js", "host/theme.css", "host/utilities.css", "x.js"
            };

            var entries = new JsonArray();

            for (var index = 0; index < paths.Length; index++)
            {
                var text = paths[index] == "x.js"
                    ? "a\nb\nc\n"
                    : "";

                var mediaType = paths[index].EndsWith(".js", StringComparison.Ordinal)
                    ? "text/javascript"
                    : "text/plain";

                entries.Add(new JsonObject
                {
                    ["uid"] = "uid_" + index,
                    ["path"] = paths[index],
                    ["mediaType"] = mediaType,
                    ["lines"] = JsonSerializer.SerializeToNode(text.Split('\n'))
                });
            }

            var root = new JsonObject
            {
                ["format"] = ContainerCodec.Format,
                ["gameUid"] = "uid_root",
                ["entries"] = entries
            };

            return ContainerCodec.ReadCatalog(root.ToJsonString());
        }

        private static void ModuleChecks()
        {
            var resources = new List<GameResourceDto>
            {
                Resource("lib/a.js", "import {\n x\n} from './b.js';\nimport './effect.js';\nexport {x} from './b.js';\nexport const load=()=>import('./b.js');\nexport const chosen=p=>import(p);"),
                Resource("lib/b.js", "export const x=1;"),
                Resource("lib/effect.js", "globalThis.effect=true;")
            };

            var validator = new ModuleValidator();
            var modules = validator.Validate(resources);
            var source = modules.Single(module => module.Path == "lib/a.js").Source;

            Program.Check(source.Contains("scg:/lib/b.js") && source.Contains("importRelative"), "Multiline/side-effect/re-export and dynamic imports resolve");
            Program.Check(resources[0].Text.Contains("scg:/") == false, "Import planning never changes authored source");

            validator.Validate(new[]
            {
                Resource("a.js", "import {b} from './b.js';export const a=()=>b;"),
                Resource("b.js", "import {a} from './a.js';export const b=()=>a;")
            });

            Program.Rejected(() => validator.Validate(new[] { Resource("a.js", "import 'https://example.invalid/a.js';") }));
            Program.Rejected(() => validator.Validate(new[] { Resource("a.js", "import './missing.js';") }));
            Program.Rejected(() => validator.Validate(new[] { Resource("a.js", "fetch('https://example.invalid/a');") }));

            var error = Program.Rejected(() => validator.Validate(new[] { Resource("a.js", "export const ok=1;\nconst broken=;") }));

            Program.Check(error.Diagnostic.SourceLine == 2 && error.Diagnostic.Column > 0, "Module syntax coordinates");

            var css = new GameResourceDto("uid_css", "bad.css", "text/css", new[] { "body{background:url(https://example.invalid/a.png)}" });
            Program.Rejected(() => validator.Validate(new[] { css }));

            var svg = new GameResourceDto("uid_svg", "asset.svg", "image/svg+xml", new[] { "<svg xmlns=\"http://www.w3.org/2000/svg\"></svg>" });
            validator.Validate(new[] { svg });

            var computed = validator.Validate(new[] { Resource("a.js", "export const run=p=>import /* (inside comment) */ (p);") });

            Program.Check(computed[0].Source.Contains("importRelative.bind(null,\"a.js\")(p)"), "Computed import preserves comments before opening parenthesis");
        }

        private static GameResourceDto Resource(string path, string text)
            => new GameResourceDto("uid_" + path.Replace('/', '_').Replace('.', '_'), path, "text/javascript", text.Split('\n'));

        private static void RealContainerChecks()
        {
            var folder = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Games");
            var emitted = Path.Combine(AppContext.BaseDirectory, "Emitted");
            Directory.CreateDirectory(emitted);

            foreach (var file in Directory.GetFiles(folder, "*.html"))
            {
                var original = ContainerCodec.Read(File.ReadAllText(file));
                var rewritten = ContainerCodec.Write(original);
                var restored = ContainerCodec.Read(rewritten);

                foreach (var resource in original.Resources.Where(resource => resource.Path != "host/bridge.js" && resource.Path != "project-manifest.json"))
                {
                    var match = restored.Resources.Single(item => item.Path == resource.Path);

                    Program.Check(match.Text == resource.Text && match.Uid == resource.Uid, "Frozen game source preserved: " + Path.GetFileName(file) + " " + resource.Path);
                }

                Program.Check(ContainerCodec.Write(restored) == rewritten, "Deterministic game container rebuild: " + Path.GetFileName(file));

                var probe = new PatchPlanner().Plan(restored,
                    "*** Begin Patch\n*** Add File: lib/engine-probe.js\n+export const label='café';\n+export const late=()=>import('./engine-late.js');\n*** Add File: lib/engine-late.js\n+export const answer=42;\n*** End Patch\n");

                File.WriteAllText(Path.Combine(emitted, Path.GetFileName(file)), probe.Html, new System.Text.UTF8Encoding(false));
            }
        }
    }
}
