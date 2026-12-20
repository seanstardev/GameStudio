using System;

namespace GameStudio.Engine
{
    public sealed class AppliedEditDto
    {
        public string Operation { get; }
        public string Path { get; }
        public string Description { get; }
        public string? Uid { get; }

        internal AppliedEditDto(string operation, string path, string description, string? uid = null)
        {
            Operation = operation
                ?? throw new ArgumentNullException(nameof(operation));

            Path = path
                ?? throw new ArgumentNullException(nameof(path));

            Description = description
                ?? throw new ArgumentNullException(nameof(description));

            Uid = uid;
        }
    }
}
