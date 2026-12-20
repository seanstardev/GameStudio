using System;
using System.Globalization;
using System.Text;

namespace GameStudio.Engine
{
    /// <summary>Derives request-specific attachment names from one upload identity.</summary>
    public sealed class ProjectUpload
    {
        public Guid RequestId { get; }
        public bool HasScreenshot { get; }
        public string? PrototypeExtension { get; }

        public ProjectUpload(Guid requestId, bool hasScreenshot = false, string? prototypeExtension = null)
        {
            if (requestId == Guid.Empty)
                throw new ArgumentException("An upload requires a request ID.", nameof(requestId));
            if (prototypeExtension != null && prototypeExtension != "html" && prototypeExtension != "zip")
                throw new ArgumentException("Invalid prototype type.", nameof(prototypeExtension));

            RequestId = requestId;
            HasScreenshot = hasScreenshot;
            PrototypeExtension = prototypeExtension;
        }

        public string Id
            => RequestId.ToString("N").Substring(0, 12);

        public string InstructionName
            => "instruction-" + Id + ".txt";

        public string ProjectName
            => "project-" + Id + ".txt";

        // Stamp the handoff copy only. The source inventory, file fences and cached export stay unchanged.
        private string Identity
            => "Upload ID: " + Id + "\n\n";

        public string IdentifyProject(string source)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));

            var boundary = source.IndexOf("\n\n", StringComparison.Ordinal);

            return source.Insert(boundary < 0
                ? 0
                : boundary + 2, Identity);
        }

        public byte[] IdentifyProject(byte[] source)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));

            var boundary = source.AsSpan().IndexOf("\n\n"u8);

            var offset = boundary < 0
                ? 0
                : boundary + 2;

            var label = Encoding.UTF8.GetBytes(Identity);
            var result = new byte[source.Length + label.Length];
            source.AsSpan(0, offset).CopyTo(result);
            label.CopyTo(result, offset);
            source.AsSpan(offset).CopyTo(result.AsSpan(offset + label.Length));

            return result;
        }

        public string ScreenshotName
            => "screenshot-" + Id + ".png";

        public string PrototypeName
            => PrototypeExtension == null
                ? throw new InvalidOperationException("This upload has no starting point.")
                : "starting-point-" + Id + "." + PrototypeExtension;

        public string PartName(int index, int count)
            => "project-" + Id + "-" + index.ToString("D4", CultureInfo.InvariantCulture)
                + "-of-" + count.ToString("D4", CultureInfo.InvariantCulture) + ".txt";

        public string SourceLabel(int? count)
            => count.HasValue
                ? PartName(1, count.Value) + (count.Value == 1
                    ? ""
                    : " through " + PartName(count.Value, count.Value))
                : ProjectName;
    }
}
