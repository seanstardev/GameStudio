using System;

namespace GameStudio.Engine
{
    /// <summary>Signals that a record changed after the caller obtained its expected revision.</summary>
    public sealed class RecordConflictException : InvalidOperationException
    {
        public string? CurrentRevision { get; }

        internal RecordConflictException(string? currentRevision)
            : base(
                "This record changed after it was loaded. Read its current revision before saving.")
        {
            CurrentRevision = currentRevision;
        }
    }
}
