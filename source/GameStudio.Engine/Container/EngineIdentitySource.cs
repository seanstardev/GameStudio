using System;

namespace GameStudio.Engine
{
    /// <summary>Supplies fresh identifiers for Engine operations.</summary>
    public sealed class EngineIdentitySource : IEngineIdentitySource
    {
        public string NewId()
            => Guid.NewGuid().ToString("N");
    }
}
