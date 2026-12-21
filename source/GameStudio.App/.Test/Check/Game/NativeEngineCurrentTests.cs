using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace GameStudio.App
{
    internal static class NativeEngineCurrentTests
    {
        internal static async Task RunAsync(string fixtureRoot)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fixtureRoot);
            var checkout = new DirectoryInfo(AppContext.BaseDirectory);
            while (File.Exists(Path.Combine(checkout.FullName, "GameStudio.sln")) == false)
                checkout = checkout.Parent
                    ?? throw new DirectoryNotFoundException(
                        "The source checkout is unavailable.");

            var samples = Environment.GetEnvironmentVariable("GAMESTUDIO_TEST_WORKSPACE");
            if (string.IsNullOrWhiteSpace(samples) || Path.IsPathFullyQualified(samples) == false)
                throw new InvalidOperationException("Set GAMESTUDIO_TEST_WORKSPACE to a separate test workspace for the current-library check.");

            var root = Path.Combine(fixtureRoot, "current-project-copies");
            NativeProjectFixture.Directories(root);
            Directory.CreateDirectory(Path.Combine(root, "Workspace", "games"));
            File.Copy(Path.Combine(checkout.FullName, "source", "GameStudio.Content", "Data", "Agent", "agent-reference.txt"), Path.Combine(root, "Data", "Agent", "agent-reference.txt"));
            foreach (var name in new[] { "Castle Town", "Metroidvania", "Sector Zero", "Voxel Racer", "Willowmere" })
            {
                var source = Path.Combine(samples, "games", name);
                var destination = Path.Combine(root, "Workspace", "games", name);
                Directory.CreateDirectory(Path.Combine(destination, "state"));
                var original = File.ReadAllBytes(Path.Combine(source, "game.html"));
                File.WriteAllBytes(Path.Combine(destination, "game.html"), original);
                if (File.Exists(Path.Combine(source, "state/base.html")))
                {
                    Directory.CreateDirectory(Path.Combine(destination, "state/applied"));

                    foreach (var file in new[] { "state/base.html" })
                    {
                        if (File.Exists(Path.Combine(source, file)))
                            File.Copy(Path.Combine(source, file), Path.Combine(destination, file));
                    }

                    foreach (var directory in new[] { "state/applied", "state/redo" })
                    {
                        if (Directory.Exists(Path.Combine(source, directory)) == false)
                            continue;

                        Directory.CreateDirectory(Path.Combine(destination, directory));
                        foreach (var history in Directory.EnumerateFiles(Path.Combine(source, directory), "diff-*.xml"))
                            File.Copy(history, Path.Combine(destination, directory, Path.GetFileName(history)));
                    }
                }

                var metadata = Path.Combine(source, "studio", "studio-state.xml");
                if (File.Exists(metadata))
                {
                    Directory.CreateDirectory(Path.Combine(destination, "studio"));
                    File.Copy(metadata, Path.Combine(destination, "studio", "studio-state.xml"));
                }
                var engine = await NativeProjectEngine.OpenAsync(root, name);

                try
                {
                    var snapshot = await engine.Session.CaptureSourceAsync();
                    var state = await engine.Metadata.ReadAsync();
                    var export = await engine.PrepareSourceAsync();
                    if (SHA256.HashData(snapshot.CopyHtml()).AsSpan().SequenceEqual(SHA256.HashData(original)) == false)
                        throw new InvalidOperationException(
                            "Opening a copied game altered its authoritative bytes.");
                    if (export.Documents.Count == 0)
                        throw new InvalidOperationException(
                            "A current game exported no documents.");
                    Console.WriteLine("PASS Copied current " + name + ": " + engine.CurrentHistory.Entries.Count
                        + " XML history records, " + state.Bindings.Count + " retained bindings, " + export.Documents.Count + " source documents; exact game bytes.");
                }
                finally
                {
                    await engine.CloseAsync();
                }
                if (SHA256.HashData(File.ReadAllBytes(Path.Combine(source, "game.html"))).AsSpan().SequenceEqual(SHA256.HashData(original)) == false)
                    throw new InvalidOperationException(
                        "The live source changed during the read-only copy probe; this evidence is not a stable snapshot.");
            }
        }
    }
}
