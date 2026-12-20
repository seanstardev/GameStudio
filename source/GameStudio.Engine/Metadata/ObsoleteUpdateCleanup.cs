using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace GameStudio.Engine
{
    public static class ObsoleteUpdateCleanup
    {
        public static async Task RemoveAsync(IProjectStorage storage, CancellationToken cancellation = default)
        {
            if (storage == null)
                throw new ArgumentNullException(nameof(storage));
            const string directory = "state/pending";
            var names = await storage.ListAsync(directory, cancellation).ConfigureAwait(false);
            if (names.Count == 0)
                return;

            var mutation = await storage.AcquireMutationAsync(cancellation).ConfigureAwait(false);

            try
            {
                foreach (var name in names)
                {
                    if (!name.EndsWith(".xml", StringComparison.Ordinal) || Path.GetFileName(name) != name)
                        continue;
                    var path = directory + "/" + name;
                    var bytes = await storage.ReadAsync(path, cancellation).ConfigureAwait(false);
                    if (bytes != null && IsObsolete(bytes, name))
                        await mutation.DeleteAsync(path, ContentIdentity.Hash(bytes), cancellation).ConfigureAwait(false);
                }
            }
            finally
            {
                mutation.Dispose();
                await mutation.Completion.ConfigureAwait(false);
            }
        }

        private static bool IsObsolete(byte[] bytes, string name)
        {
            try
            {
                using var stream = new MemoryStream(bytes);
                using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
                return reader.MoveToContent() == XmlNodeType.Element && reader.Name == "PendingUpdate"
                    && reader.GetAttribute("version") == "1" && reader.GetAttribute("id") + ".xml" == name;
            }
            catch (XmlException)
            {
                return false;
            }
        }
    }
}
