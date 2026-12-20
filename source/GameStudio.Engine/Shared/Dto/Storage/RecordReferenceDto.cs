using System;

namespace GameStudio.Engine
{
    public sealed class RecordReferenceDto
    {
        public string Kind { get; }
        public string Key { get; }

        internal RecordReferenceDto(string kind, string key)
        {
            Kind = kind
                ?? throw new ArgumentNullException(nameof(kind));

            Key = key
                ?? throw new ArgumentNullException(nameof(key));
        }
    }
}
