using System.Threading;

namespace GameStudio.History
{
    // Borrowed by a HistorySession. All reads and writes participate in one exclusive lease.
    /// <summary>Grants the lease used to read or change one history store.</summary>
    public interface IHistoryStorage
    {
        IHistoryLease Acquire(CancellationToken cancellation = default);
    }
}
