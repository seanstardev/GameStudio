using System;

namespace GameStudio.Engine
{
    public sealed class StorageRequestContextDto
    {
        internal StorageProtocolSession Owner { get; }
        internal long Generation { get; }
        internal string SessionId { get; }
        public StorageRequestDto Request { get; }

        internal StorageRequestContextDto(StorageProtocolSession owner, long generation, string sessionId, StorageRequestDto request)
        {
            Owner = owner
                ?? throw new ArgumentNullException(nameof(owner));

            Generation = generation;

            SessionId = sessionId
                ?? throw new ArgumentNullException(nameof(sessionId));

            Request = request
                ?? throw new ArgumentNullException(nameof(request));
        }
    }
}
