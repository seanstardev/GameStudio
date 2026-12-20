using System;
using System.IO;
using System.Linq;
using GameStudio.Core.Response;

namespace GameStudio.Core.Tests
{
    internal static class ResourceChecks
    {
        public static void Run()
        {
            var id = "resource-0123456789abcdef0123456789abcdef";
            var body = "NAME: Shore\nDESCRIPTION: A playable game.\nPAYLOAD: DOWNLOAD\nFILE: game.html\nURL: https://example.invalid/game?token=a%7Cb\nFILE: music.ogg\nURL: blob:https://example.invalid/abc\n";
            var marked = "GAMESTUDIO_RESOURCE_BEGIN:" + id + "\n" + body + "GAMESTUDIO_RESOURCE_END:" + id;
            Check(ResourceResponse.Marked(marked, id).Single() == body, "Resource bookends preserve their exact body");
            Check(ResourceResponse.Marked(marked, id.Replace("0123", "4321")).Count == 0, "Other resource identities cannot capture the delivery");
            Check(ResourceResponse.Marked(marked.Replace("GAMESTUDIO_RESOURCE_END", "GAMESTUDIO_DIFF_END"), id).Count == 0, "Diff and resource markers cannot mix");
            Check(PatchResponse.Marked(marked, id).Count == 0, "Resource replies never enter the patch wrapper parser");
            Check(ResourceResponse.Marked(marked + "\n" + marked, id).Count == 1, "Repeated resource bodies are deduplicated");
            var reply = ResourceResponse.Parse(body);
            Check(reply.Files.Count == 2 && reply.Files[0].Download!.Query == "?token=a%7Cb", "Multiple downloads retain literal signed URL values");
            var attachment = ResourceResponse.Parse("NAME: Maps\nDESCRIPTION: Images\nPAYLOAD: DOWNLOAD\nFILE: Maps.zip\nURL: attachment://Maps.zip\n");
            Check(ResourceResponse.AttachmentFilename(attachment.Files.Single().Download!) == "Maps.zip",
                "Attachment references retain exact filename case instead of URI host normalization");
            foreach (var address in new[] { "attachment:///private.zip", "attachment://../private.zip", "attachment://a%2Fb.zip", "attachment://a.zip?x=1", "attachment://a.zip#fragment", "attachment://CON.zip", "attachment://user@Maps.zip" })
                Expect<InvalidDataException>(() => ResourceResponse.Parse(body.Replace("https://example.invalid/game?token=a%7Cb", address)));
            Expect<ArgumentNullException>(() => ResourceResponse.AttachmentFilename(null!));
            var literal = "<html>\r\n  + literal();\r\n</html>\r\n";
            var inline = ResourceResponse.Parse("NAME: Game\nDESCRIPTION: Small game\nPAYLOAD: INLINE\nFILENAME: game.html\nCONTENT:\n" + literal);
            Check(inline.Files.Single().Content == literal, "Inline file whitespace and CRLF remain literal");
            Check(ResourceResponse.Render("{{TASK}} {{RESOURCE_ID}}", "{{RESOURCE_ID}} stays literal", id) == "{{RESOURCE_ID}} stays literal " + id, "Task placeholder-like text is never expanded recursively");
            foreach (var name in new[] { "../x", "a/b", "a\\b", "CON.txt", "nul", "a.", ".resource.json", "x:y" })
                Expect<InvalidDataException>(() => ResourceResponse.ValidateFilename(name));
            Expect<InvalidDataException>(() => ResourceResponse.Parse(body.Replace("music.ogg", "GAME.HTML")));
            Expect<InvalidDataException>(() => ResourceResponse.Parse(body.Replace("https://example.invalid/game?token=a%7Cb", "file:///C:/private.txt")));
            Expect<InvalidDataException>(() => ResourceResponse.Parse(body.Replace("https://example.invalid/game?token=a%7Cb", "https://user:secret@example.invalid/x")));
            Expect<InvalidDataException>(() => ResourceResponse.Parse("NAME: No file\nDESCRIPTION: Nothing\nPAYLOAD: DOWNLOAD\n"));
            Expect<InvalidDataException>(() => ResourceResponse.Parse(new string('x', ResourceResponse.MaximumCharacters + 1)));
            Expect<ArgumentNullException>(() => ResourceResponse.Parse(null!));

            var resourceFiles = "NAME: Files\nDESCRIPTION: Bounded resource delivery\nPAYLOAD: DOWNLOAD\n"
                + string.Concat(Enumerable.Range(0, 16).Select(index => "FILE: file-" + index + ".txt\nURL: https://example.invalid/file-" + index + ".txt\n"));

            Check(ResourceResponse.Parse(resourceFiles).Files.Count == 16, "Sixteen-file resource deliveries remain accepted");
            Expect<InvalidDataException>(() => ResourceResponse.Parse(resourceFiles + "FILE: extra.txt\nURL: https://example.invalid/extra.txt\n"));
            Console.WriteLine("PASS Resource routing, literal inline content, download metadata, filename guards and template substitution.");
        }

        private static void Check(bool success, string message)
        {
            if (success == false)
                throw new InvalidOperationException(message);
        }

        private static void Expect<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (T) { return; }

            throw new InvalidOperationException(
                "Expected " + typeof(T).Name);
        }
    }
}
