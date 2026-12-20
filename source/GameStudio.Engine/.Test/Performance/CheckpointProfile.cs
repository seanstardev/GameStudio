using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Threading;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class CheckpointProfile
    {
        internal static void Run(string seed, string output, int repetitions)
        {
            seed = Path.GetFullPath(seed);
            output = Path.GetFullPath(output);
            if (repetitions < 1 || repetitions > 5 || Directory.Exists(output))
                throw new ArgumentException(
                    "Choose a fresh output directory and one through five runs.");
            if (output.StartsWith(seed.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException(
                    "Profiling output must be outside the read-only source checkpoint.");

            AtomicFileIO.Check(Path.GetPathRoot(output)!, output);

            var directories = new[] { "state/applied", "user" }.Select(relative => Path.Combine(seed, relative)).ToArray();
            foreach (var directory in directories)
                AtomicFileIO.Check(seed, directory);

            var paths = new[] { "game.html", "snap.png", "state/base.html" }.Select(relative => Path.Combine(seed, relative))
                .Concat(directories.Where(Directory.Exists).SelectMany(directory => Directory.GetFiles(directory)));

            var files = paths.Select(path =>
            {
                AtomicFileIO.Check(seed, path);

                return new { Path = path, Relative = Path.GetRelativePath(seed, path).Replace('\\', '/') };
            }).ToArray();

            var signature = string.Join("\n", files.OrderBy(file => file.Relative, StringComparer.Ordinal)
                .Select(file => file.Relative + ":" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file.Path)))));

            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output, "input-signature.txt"), signature);
            for (var run = 1; run <= repetitions; run++)
            {
                var root = Path.Combine(output, "run-" + run, "games", "Castle Town");
                Directory.CreateDirectory(root);
                foreach (var file in files)
                {
                    AtomicFileIO.Check(seed, file.Path);
                    var target = Path.Combine(root, file.Relative.Replace('/', Path.DirectorySeparatorChar));
                    AtomicFileIO.Check(root, target);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    if (file.Relative == "game.html")
                    {
                        var editable = GameArchive.Expand(File.ReadAllBytes(file.Path));
                        using var outputGame = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                        outputGame.Write(editable);
                    }
                    else
                    {
                        File.Copy(file.Path, target, false);
                    }
                }

                var store = new CheckpointStore(root);
                var identity = store.CaptureIdentity();
                var png = File.ReadAllBytes(Path.Combine(root, "snap.png"));
                var missing = 0;
                void Observe(object? sender, FirstChanceExceptionEventArgs args)
                {
                    if (args.Exception is FileNotFoundException or DirectoryNotFoundException)
                        Interlocked.Increment(ref missing);
                }

                var allocated = GC.GetTotalAllocatedBytes();
                var clock = Stopwatch.StartNew();
                CheckpointInfoDto checkpoint;
                AppDomain.CurrentDomain.FirstChanceException += Observe;

                try
                {
                    checkpoint = store.Create("beta", "Isolated checkpoint performance measurement", png, identity);
                }
                finally
                {
                    AppDomain.CurrentDomain.FirstChanceException -= Observe;
                }

                var createMilliseconds = clock.Elapsed.TotalMilliseconds;
                var createAllocated = GC.GetTotalAllocatedBytes() - allocated;
                var stages = store.DrainDiagnostics();
                clock.Restart();
                var entries = store.List();
                var canCreate = store.CanCreate();
                foreach (var entry in entries)
                    store.ReadPreview(entry.Folder);
                store.ReadPreview(checkpoint.Folder);
                var refreshMilliseconds = clock.Elapsed.TotalMilliseconds;
                Program.Check(canCreate == false && checkpoint.HistoryCount == files.Count(file => file.Relative.StartsWith("state/applied/", StringComparison.Ordinal)),
                    "Measured checkpoint preserves the complete source history and identical-state admission");

                var result = new
                {
                    run, inputFiles = files.Length, inputBytes = files.Sum(file => new FileInfo(file.Path).Length),
                    createMilliseconds, refreshMilliseconds, missingPathExceptions = missing, createAllocated,
                    stages = stages.Where(stage => stage.Event == "completed").Select(stage => new { stage.Stage, stage.DurationMilliseconds })
                };

                var json = JsonSerializer.Serialize(result);
                File.WriteAllText(Path.Combine(output, "run-" + run + ".json"), json);
                Console.WriteLine(json);
            }
        }
    }
}
