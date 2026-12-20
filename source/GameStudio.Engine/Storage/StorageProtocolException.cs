using System;

namespace GameStudio.Engine
{
    public sealed class StorageProtocolException : Exception
    {
        public string Code { get; }

        internal StorageProtocolException(string code, string message)
            : base(message)
        {
            Code = code
                ?? throw new ArgumentNullException(nameof(code));
        }
    }
}
