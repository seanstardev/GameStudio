using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.Engine
{
    public sealed class StorageInitialDto
    {
        public IReadOnlyList<GameRecordDto> Records { get; }
        public IReadOnlyList<RecordReferenceDto> Deferred { get; }

        internal StorageInitialDto(IEnumerable<GameRecordDto> records, IEnumerable<RecordReferenceDto> deferred)
        {
            if (records == null)
                throw new ArgumentNullException(nameof(records));
            if (deferred == null)
                throw new ArgumentNullException(nameof(deferred));

            Records = Array.AsReadOnly(records.ToArray());
            Deferred = Array.AsReadOnly(deferred.ToArray());
        }
    }
}
