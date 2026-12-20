using System;
using System.IO;

namespace GameStudio.History
{
    /// <summary>Identifies and recovers interrupted history operations.</summary>
    internal static class HistoryTransaction
    {
        internal static bool Supports(System.Xml.Linq.XName name)
            => name == "FolderPending" || name == "HistoryStep";

        internal static bool Recover(IHistoryLease lease)
        {
            using var input = lease.OpenRead("state/transition.xml");
            if (input == null)
                return false;

            input.Dispose();
            var bytes = SessionXml.Required(lease, "state/transition.xml", HistoryLimits.MetadataBytes);
            if (Supports(SessionXml.Read(bytes).Name) == false)
                throw new InvalidDataException(
                    "Unsupported history recovery format; recovery evidence was preserved.");

            return FolderTransaction.Recover(lease);
        }
    }
}
