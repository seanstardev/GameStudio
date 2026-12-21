using System;
using System.IO;

namespace GameStudio.Content
{
    /// <summary>Carries resolved locations for the selected installation and its private workspace.</summary>
    public sealed class StudioFoldersDto
    {
        public string Root { get; }
        public string Data { get; }
        public string Workspace { get; }
        public string BrowserData { get; }
        public string Logs { get; }
        public string Temp { get; }

        public StudioFoldersDto(string root)
            : this(root, null)
        {
        }

        internal StudioFoldersDto(string root, string? authoredData)
        {
            if (root == null)
                throw new ArgumentNullException(nameof(root));
            if (PortableSession.IsFullyQualified(root) == false)
                throw new ArgumentException(
                    "The Game Studio folder must be fully qualified.", nameof(root));

            Root = Path.GetFullPath(root);
            if (authoredData != null && PortableSession.IsFullyQualified(authoredData) == false)
                throw new ArgumentException("The authored Data folder must be fully qualified.", nameof(authoredData));

            Data = authoredData == null
                ? Path.Combine(Root, "Data")
                : Path.GetFullPath(authoredData);

            Workspace = Path.Combine(Root, "Workspace");
            BrowserData = Path.Combine(Workspace, "browser-data");
            Logs = Path.Combine(Workspace, "logs");
            Temp = Path.Combine(Workspace, "temp");
        }
    }
}
