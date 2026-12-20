using System;
using System.IO;
using System.Linq;
using System.Text;
using GameStudio.Engine;

namespace GameStudio.App.NativeUiTests
{
    internal static class BrandingChecks
    {
        public static void Run()
        {
            var root = Path.Combine(FixtureFolders.Checkout, "source", "GameStudio.Content");
            var reference = File.ReadAllText(Path.Combine(root, "Data", "Agent", "agent-reference.txt"));
            var exporting = SourceExport.PrepareAsync(File.ReadAllBytes(Path.Combine(root, "Data", "Template", "game-template.html")), reference);
            Program.Pump(exporting);
            var export = exporting.Result;
            if (export.Corpus.StartsWith("# Game Studio project source", StringComparison.Ordinal) == false
                || export.Corpus.Contains("Shared Game Studio reference:", StringComparison.Ordinal) == false
                || reference.StartsWith("# Game Studio reference", StringComparison.Ordinal) == false)
                throw new InvalidOperationException(
                    "Live corpus and shared reference must use Game Studio branding.");

            using var transfer = (IDisposable)Program.Create("ProjectTransfer", Path.Combine(AppContext.BaseDirectory, "branding-handoff"), root);
            var method = transfer.GetType().GetMethod("PrepareSourceAttachment")!;
            foreach (var heading in new[] { "Game Studio", "SCG" })
            {
                var bytes = Encoding.UTF8.GetBytes(export.ReferenceSection.Replace("# Game Studio reference", "# " + heading + " reference", StringComparison.Ordinal));
                var file = (string)method.Invoke(transfer, new object[] { bytes })!;
                if (Path.GetFileName(file) != "Game-Studio-reference.txt" || File.ReadAllBytes(file).SequenceEqual(bytes) == false)
                    throw new InvalidOperationException(
                        "Current and legacy reference headings must retain their payload bytes and use the new attachment name.");
            }

            var packet = transfer.GetType().GetMethod("Prepare")!.Invoke(transfer, new object?[]
            {
                Encoding.UTF8.GetBytes(export.Corpus), null, "Branding check", "Fixture", "diff-0123456789abcdef0123456789abcdef"
            })!;

            var instruction = File.ReadAllText((string)packet.GetType().GetProperty("InstructionFile")!.GetValue(packet)!);
            if (instruction.StartsWith("# Game Studio game development request", StringComparison.Ordinal) == false
                || instruction.Contains("GAMESTUDIO_DIFF_BEGIN:diff-0123456789abcdef0123456789abcdef", StringComparison.Ordinal) == false
                || instruction.Contains("SCG", StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "Fresh launch instructions must use Game Studio without changing routing markers.");

            Console.WriteLine("PASS Live Game Studio source/reference branding, current/legacy attachment byte preservation and freshly generated instruction routing.");
        }
    }
}
