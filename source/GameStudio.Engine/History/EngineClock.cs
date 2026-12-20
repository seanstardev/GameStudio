using System;

namespace GameStudio.Engine
{
    /// <summary>Supplies the time used to stamp Engine operations.</summary>
    public sealed class EngineClock : IEngineClock
    {
        public DateTimeOffset UtcNow
            => DateTimeOffset.UtcNow;
    }
}
