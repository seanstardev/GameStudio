using System;
using System.Collections.Generic;
using System.IO;

namespace GameStudio.History
{
    /// <summary>Provides record access for the duration of an admitted history operation.</summary>
    public interface IHistoryLease : IDisposable
    {
        string GameId { get; }

        Stream? OpenRead(string path);
        IReadOnlyList<string> ListChanges();
        void Replace(string path, byte[] bytes, string? expectedSha256);
        void Delete(string path, string expectedSha256);
    }
}
