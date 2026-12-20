using System;
using System.IO;
using System.Linq;
using System.Text;

namespace GameStudio.App
{
    internal static class SourceAttachmentTests
    {
        public static void Run(string root)
        {
            using var transfer = new ProjectTransfer(Path.Combine(root, "named-attachments"), root);
            foreach (var document in new[] { "host/renderer.js", "source/renderer.js", "agents_docs/README.md", "data/layout.json", "notes.txt", "CON.txt", "unsafe?name.js", new string('a', 180) + ".js" })
            {
                var bytes = Encoding.UTF8.GetBytes(ProjectSourceExport.Section(document, "Literal content\n\n"));
                var file = transfer.PrepareSourceAttachment(bytes);
                var name = Path.GetFileName(file);
                Check(File.ReadAllBytes(file).SequenceEqual(bytes), "Named source attachment preserves every byte: " + document);
                Check(name.EndsWith(".txt", StringComparison.Ordinal) && name.Length <= 144 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0,
                    "Source filename stays bounded, text-compatible and safe");
            }

            var first = transfer.PrepareSourceAttachment(Encoding.UTF8.GetBytes(ProjectSourceExport.Section("host/main.js", "first")));
            var second = transfer.PrepareSourceAttachment(Encoding.UTF8.GetBytes(ProjectSourceExport.Section("source/main.js", "second")));
            Check(Path.GetFileName(first) == "host__main.js.txt" && Path.GetFileName(second) == "source__main.js.txt",
                "Different source directories remain distinguishable in chat");
            var reference = Encoding.UTF8.GetBytes("# Game Studio reference — read-only, not a patch target\n\n" + ProjectSourceExport.Section("agent-reference.txt", "reference"));
            var referenceFile = transfer.PrepareSourceAttachment(reference);
            Check(Path.GetFileName(referenceFile) == "Game-Studio-reference.txt" && File.ReadAllBytes(referenceFile).SequenceEqual(reference), "Game Studio reference has a recognizable name and unchanged contents");
            var ordinary = transfer.PrepareSourceAttachment(Encoding.UTF8.GetBytes(ProjectSourceExport.Section("agent-reference.txt", "ordinary section")));
            Check(Path.GetFileName(ordinary) == "agent-reference.txt", "Only the actual read-only reference wrapper gets the Game Studio reference name");
            foreach (var malformed in new[] { "not a source document", ProjectSourceExport.Section("../outside.js", "x"), ProjectSourceExport.Section("C:/outside.js", "x") })
            {
                try
                {
                    transfer.PrepareSourceAttachment(Encoding.UTF8.GetBytes(malformed));
                    throw new InvalidOperationException("Malformed source metadata was accepted.");
                }
                catch (InvalidDataException)
                {
                    Console.WriteLine("PASS Invalid source heading/path is rejected without a generic-name fallback");
                }
            }

            try
            {
                transfer.PrepareAttachment("outside.exe", Array.Empty<byte>());
                throw new InvalidOperationException("Generic attachment allowlist was weakened.");
            }
            catch (ArgumentException)
            {
                Console.WriteLine("PASS Generic attachment allowlist stays unchanged");
            }
        }

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}
