using System;
using System.IO;

namespace GameStudio.Engine
{
    /// <summary>Describes a recovery finding and the actions supported by the evidence collected during inspection.</summary>
    public sealed class GameRecoveryDto
    {
        internal string Root { get; }
        internal string Evidence { get; }
        internal byte[]? Disk { get; }
        internal byte[]? Local { get; }
        public GameRecoveryKindEnum Kind { get; }
        public bool CanCopy
            => Disk != null;
        public bool CanRestore
            => Local != null;
        public bool CanAdopt
            => CanRestore && Kind == GameRecoveryKindEnum.Changed;

        internal GameRecoveryDto(string root, GameRecoveryKindEnum kind, byte[]? disk = null, byte[]? local = null, string evidence = "")
        {
            Root = root;
            Kind = kind;
            Disk = disk;
            Local = local;
            Evidence = evidence;
        }

        public void Export(string destination, bool lastSave)
        {
            var bytes = (lastSave
                ? Local
                : Disk)
                ?? throw new InvalidOperationException("This version is unavailable.");

            var path = Path.GetFullPath(destination);
            var workspace = Directory.GetParent(Root)!.Parent!.FullName;
            if (path.StartsWith(workspace + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Choose a destination outside the workspace.");

            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            file.Write(bytes, 0, bytes.Length);
            file.Flush(true);
        }
    }
}
