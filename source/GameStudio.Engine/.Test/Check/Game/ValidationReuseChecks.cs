using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class ValidationReuseChecks
    {
        internal static async Task RunAsync()
        {
            ValidationReuse.Clear();
            RequiredBridge();
            FileAndProjectChanges();
            SelectiveRevalidation();
            ContextAndModeChanges();
            ImmutableAndCancelled();
            BoundedCache();
            ContainerParity();
            await ConcurrencyAsync();

            await FreshDiskGuardsAsync();
        }

        private static GameResourceDto Resource(string path, string source, string type = "text/javascript")
            => new GameResourceDto("uid_" + Guid.NewGuid().ToString("N"), path, type, source.Split('\n'));

        private static GameResourceDto[] Project(string dependency = "export const value=1;", string type = "text/javascript")
            => new[]
            {
                Resource("source/main.js", "import {value} from './dep.js';export const result=value;"),
                Resource("source/dep.js", dependency, type),
                Resource("data/layout.json", "{\"x\":1}", "application/json")
            };

        private static string Signature(IEnumerable<ModuleResourceDto> plans)
            => string.Join("\n", plans.Select(plan => plan.Path + "\0" + plan.MediaType + "\0" + plan.Source));

        private static void SameResult(GameResourceDto[] resources)
        {
            var fresh = new ModuleValidator(false).Validate(resources);
            var first = new ModuleValidator().Validate(resources);
            var second = new ModuleValidator().Validate(resources);
            Program.Check(Signature(fresh) == Signature(first) && Signature(first) == Signature(second),
                "Cold, file-reused and project-reused module plans are identical");
        }

        private static void SameFailure(GameResourceDto[] resources)
        {
            var fresh = Program.Rejected(() => new ModuleValidator(false).Validate(resources));

            for (var index = 0; index < 2; index++)
            {
                var cached = Program.Rejected(() => new ModuleValidator().Validate(resources));
                Program.Check(cached.Message == fresh.Message && cached.Diagnostic.Code == fresh.Diagnostic.Code
                    && cached.Diagnostic.Path == fresh.Diagnostic.Path && cached.Diagnostic.SourceLine == fresh.Diagnostic.SourceLine
                    && cached.Diagnostic.Column == fresh.Diagnostic.Column,
                    "Reused validation retains the exact uncached rejection and source coordinates");
            }
        }

        private static void RequiredBridge()
        {
            var previous = ContainerCodec.Bridge;

            try
            {
                ContainerCodec.Bridge = null;
                Program.Expect<IOException>(() => new ModuleValidator().Validate(Project()));
                Program.Expect<IOException>(() => DataJsonFormatter.FormatSource("{}", "data/layout.json"));
            }
            finally
            {
                ContainerCodec.Bridge = previous;
            }
        }

        private static void FileAndProjectChanges()
        {
            var original = Project();
            SameResult(original);
            var stats = ValidationReuse.Projects.Snapshot();
            Program.Check(stats.Hits > 0 && stats.Entries > 0, "Completed whole-project validation is reused");
            SameFailure(original.Where(row => row.Path != "source/dep.js").ToArray());
            SameFailure(new[] { original[0], Resource("source/renamed.js", "export const value=1;") });
            SameFailure(Project("body{}", "text/css"));
            SameFailure(Project("export const value = ;"));
            SameFailure(Project("export const value=1;fetch('https://external.invalid/data');"));
            SameResult(Project("export const value=2;"));
            SameResult(Project("{\"value\":2}", "application/json"));
            SameFailure(new[] { original[0], original[1], Resource("data/layout.json", "{broken", "application/json") });

            foreach (var type in new[] { "text/html", "text/css", "image/svg+xml" })
            {
                var text = type == "text/css"
                    ? "a{background:url(https://external.invalid/a)}"
                    : "<img src=\"https://external.invalid/a\">";

                SameResult(new[] { Resource("asset", text, "text/plain") });
                SameFailure(new[] { Resource("asset", text, type) });
            }

            var bad = Project("export const value = ;");
            var before = ValidationReuse.Projects.Snapshot().Entries;
            SameFailure(bad);
            Program.Check(ValidationReuse.Projects.Snapshot().Entries == before, "Failed project validation never publishes a successful project receipt");
        }

        private static void SelectiveRevalidation()
        {
            ValidationReuse.Clear();
            var resources = Project();
            var first = new ModuleValidator().Validate(resources);
            var stats = ValidationReuse.Projects.Snapshot();
            resources[2] = Resource("data/layout.json", "{\"x\":2}", "application/json");
            var changed = new ModuleValidator().Validate(resources);
            Program.Check(ValidationReuse.Projects.Snapshot().Misses == stats.Misses + 1,
                "Changing JSON requires a new project receipt");
            Program.Check(first[0].Source == changed[0].Source && changed.Single(row => row.Path == "data/layout.json").Source == "{\"x\":2}",
                "Unchanged code plans accompany freshly validated JSON content");
        }

        private static void ContextAndModeChanges()
        {
            SameResult(new[] { Resource("host/bridge.js", "var scope={};with(scope){}") });
            SameFailure(new[] { Resource("host/main.js", "var scope={};with(scope){}") });
            SameResult(new[] { Resource("host/main.js", "export const value=1;") });
            SameFailure(new[] { Resource("host/bridge.js", "export const value=1;") });
            SameResult(new[] { Resource("code.js", "export const value=;", "text/plain") });
            SameFailure(new[] { Resource("code.js", "export const value=;") });

            var main = Resource("main.js", "import {value} from './tests/helper.js';export {value};");
            SameResult(new[] { main, Resource("tests/helper.js", "export const value=1;") });
            SameFailure(new[] { main, Resource("tests/helper.js", "import fs from 'node:fs';export const value=1;") });
            SameResult(new[] { Resource("tests/helper.js", "import fs from 'node:fs';export const value=1;") });

            var relative = Resource("folder/main.js", "import './dep.js';");
            var dependency = Resource("folder/dep.js", "export const value=1;");
            SameResult(new[] { relative, dependency });
            SameFailure(new[] { Resource("other/main.js", relative.Text), dependency });
            Program.Check(ValidationIdentity.Text("policy-one", "same") != ValidationIdentity.Text("policy-two", "same"),
                "Validation policy domains cannot share a receipt");

            var reordered = Project();
            var reverse = Enumerable.Reverse(reordered).ToArray();
            SameResult(reverse);
            Program.Check(new ModuleValidator().Validate(reverse).First().Path == reverse.First().Path,
                "Project receipt preserves caller module-plan order");
        }

        private static void ImmutableAndCancelled()
        {
            var mutable = Project().ToList();
            var plans = new ModuleValidator().Validate(mutable);
            var original = Signature(plans);
            mutable[0] = Resource("source/main.js", "invalid syntax !!!");
            Program.Check(Signature(plans) == original, "Published plans do not follow mutable caller collections");
            Program.Expect<NotSupportedException>(() => ((IList<ModuleResourceDto>)plans).Clear());
            SameFailure(mutable.ToArray());
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            Program.Expect<OperationCanceledException>(() => new ModuleValidator().Validate(Project(), cancelled.Token));
            var container = ContainerChecks.Fixture();
            ContainerCodec.Write(container);
            Program.Expect<OperationCanceledException>(() => ContainerCodec.Write(container, cancelled.Token));
            var html = ContainerCodec.Write(container);
            var parsed = ContainerCodec.Read(html);
            var copy = parsed.CopyCatalog();
            copy["projectName"] = "changed clone";
            Program.Check(ContainerCodec.Read(html).CatalogJson == parsed.CatalogJson, "Cached containers never expose mutable catalog ownership");
            Program.Expect<NotSupportedException>(() => ((IList<GameResourceDto>)parsed.Resources).Clear());
            Program.Expect<NotSupportedException>(() => ((IList<string>)parsed.Resources[0].Lines).Clear());

            // UTF-8 replacement fallback can produce the same hash for distinct invalid UTF-16 strings.
            // Exact witnesses ensure these are never treated as the same cached input.
            var one = html + "<!--" + '\ud800' + "-->";
            var two = html + "<!--" + '\ud801' + "-->";
            Program.Check(ValidationIdentity.Text("test", one) == ValidationIdentity.Text("test", two), "Fixture exercises UTF-8 replacement aliasing");
            ContainerCodec.Read(html + "<!--" + '\ufffd' + "-->");
            Program.Expect<InvalidDataException>(() => ContainerCodec.Read(one));
            Program.Expect<InvalidDataException>(() => ContainerCodec.Read(two));
        }

        private static void BoundedCache()
        {
            var cache = new ValidationCache<string>("fixture", 2, 2048);
            cache.Store("a", "one", 100);
            cache.Store("b", "two", 100);
            Program.Check(cache.Find("a") == "one", "Fixture refreshes LRU recency");
            cache.Store("c", "three", 100);
            Program.Check(cache.Find("b") == null && cache.Find("a") == "one", "Entry bound evicts the least recently used result");
            cache.Store("large", "not stored", 4096);
            Program.Check(cache.Snapshot().Entries == 2 && cache.Snapshot().Oversized == 1, "Oversized results bypass the cache without changing accepted results");
            var bytes = new ValidationCache<string>("byte-bound", 20, 1024);
            bytes.Store("a", "one", 700);
            bytes.Store("b", "two", 700);
            Program.Check(bytes.Snapshot().Entries == 1 && bytes.Snapshot().EstimatedBytes <= 1024,
                "Retained-byte limit includes keys and entry overhead");
            bytes.Clear();
            Program.Check(bytes.Snapshot().Entries == 0 && bytes.Snapshot().EstimatedBytes == 0, "Cache clearing releases retained values");

            var html = ContainerCodec.Write(ContainerChecks.Fixture());
            var large = html + "<!--" + new string(' ', 34 * 1024 * 1024) + "-->";
            var first = ContainerCodec.Read(large);
            var second = ContainerCodec.Read(large);
            Program.Check(ReferenceEquals(first, second) == false && first.CatalogJson == second.CatalogJson
                && ValidationReuse.Containers.Snapshot().Oversized > 0, "Oversized container uses the complete original read path on every call");
        }

        private static void ContainerParity()
        {
            foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Games"), "*.html"))
            {
                var html = File.ReadAllText(file);
                var fresh = ContainerCodec.ReadUncached(html);
                var cached = ContainerCodec.Read(html);
                Program.Check(fresh.CatalogJson == cached.CatalogJson, "Frozen game structural read parity: " + Path.GetFileName(file));
                var expected = ContainerCodec.WriteUncached(fresh);
                Program.Check(ContainerCodec.Write(cached) == expected && ContainerCodec.Write(cached) == expected,
                    "Frozen game canonical output is byte-identical with reuse: " + Path.GetFileName(file));
                Program.Check(Signature(new ModuleValidator(false).Validate(fresh.Resources))
                    == Signature(new ModuleValidator().Validate(cached.Resources)), "Frozen module/import plans remain exact");
            }

            var original = ContainerChecks.Fixture();
            var htmlFixture = ContainerCodec.Write(original);
            ContainerCodec.Read(htmlFixture);
            var damaged = original.CopyCatalog();
            damaged["entries"]![0]!["uid"] = damaged["gameUid"]!.GetValue<string>();
            Program.Expect<InvalidDataException>(() => ContainerCodec.ReadCatalog(damaged.ToJsonString()));
            Program.Check(ContainerCodec.Read(htmlFixture).GameUid == original.GameUid, "Invalid catalog cannot poison an existing structural receipt");
        }

        private static async Task ConcurrencyAsync()
        {
            var html = ContainerCodec.Write(ContainerChecks.Fixture());
            var expected = ContainerCodec.WriteUncached(ContainerCodec.ReadUncached(html));

            var tasks = Enumerable.Range(0, 64).Select(index => Task.Run(() =>
            {
                var resources = Project("export const value=" + index % 4 + ";");
                var actual = Signature(new ModuleValidator().Validate(resources));
                var fresh = Signature(new ModuleValidator(false).Validate(resources));

                if (actual != fresh || ContainerCodec.Write(ContainerCodec.Read(html)) != expected)
                    throw new InvalidOperationException("Concurrent reuse changed validation output.");
            })).ToArray();

            await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(30));
            Program.Check(true, "Concurrent projects reuse immutable results without mixing source or resolution context");

            foreach (var snapshot in ValidationReuse.Snapshot())
                Program.Check(snapshot.Entries >= 0 && snapshot.EstimatedBytes >= 0, "Concurrent cache accounting stays coherent: " + snapshot.Name);
        }

        private static async Task FreshDiskGuardsAsync()
        {
            var storage = new MemoryProjectStorage();
            var original = ContainerChecks.Fixture();
            var html = ContainerCodec.Write(original);
            storage.Seed("game.html", html);
            using var session = await ProjectSession.OpenAsync(storage);
            using var prepared = await session.PreparePatchAsync("diff-cache-guard", "*** Begin Patch\n*** Update File: x.js\n@@\n-b\n+B\n*** End Patch\n");
            // The outer title is uncompressed, so this stays the same size across loader revisions.
            var external = html.Replace("<title>Game workspace</title>", "<title>Game WorkSpace</title>");
            Program.Check(external != html && external.Length == html.Length, "Stale-source fixture changes bytes at identical size");
            storage.Seed("game.html", external);

            try
            {
                await prepared.CommitAsync();
                throw new InvalidOperationException("Expected stale-source rejection.");
            }
            catch (ProjectMutationException error)
            {
                Program.Check(error.Result.Outcome == MutationOutcomeEnum.NotApplied && storage.Text("game.html") == external,
                    "Warm validation receipts cannot bypass a fresh same-size source comparison");
            }
        }
    }
}
