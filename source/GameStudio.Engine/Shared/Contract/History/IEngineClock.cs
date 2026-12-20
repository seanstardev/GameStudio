using System;

namespace GameStudio.Engine
{
    /// <summary>Provides the time source used by Engine operations and their tests.</summary>
    public interface IEngineClock
    {
        DateTimeOffset UtcNow { get; }
    }
}
