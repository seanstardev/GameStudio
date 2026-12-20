using System;

namespace GameStudio.Engine
{
    public sealed class WorkspaceProjectInUseException : InvalidOperationException
    {
        public string Name { get; }

        internal WorkspaceProjectInUseException(string name, Exception inner)
            : base("Close and drain this project's open handles before renaming it: " + name, inner)
        {
            Name = name
                ?? throw new ArgumentNullException(nameof(name));
        }
    }
}
