using System.IO;

namespace GameStudio.History
{
    /// <summary>Creates and reads the starting image used to replay project history.</summary>
    internal static class HistoryBaseline
    {
        internal static void Create(IHistoryLease lease, string gameId, byte[] game)
        {
            if (gameId != lease.GameId)
                throw new InvalidDataException(
                    "Baseline game identity does not match the storage owner.");

            using var existing = lease.OpenRead("state/base.html");

            if (existing != null)
            {
                existing.Dispose();
                Verify(SessionXml.Required(lease, "state/base.html", HistoryLimits.ImageBytes), HistoryIdentity.Sha256(game));

                return;
            }

            lease.Replace("state/base.html", game, null);
            Verify(SessionXml.Required(lease, "state/base.html", HistoryLimits.ImageBytes), HistoryIdentity.Sha256(game));
        }

        internal static byte[] Read(IHistoryLease lease, WorkspaceStateDto state)
        {
            if (lease.GameId != state.GameId)
                throw new InvalidDataException(
                    "Baseline game identity does not match the history owner.");

            var game = SessionXml.Required(lease, "state/base.html", HistoryLimits.ImageBytes);
            Verify(game, state.BaseSha256);

            return game;
        }

        private static void Verify(byte[] game, string hash)
        {
            if (HistoryIdentity.Sha256(game) != hash)
                throw new InvalidDataException(
                    "Original history baseline does not match the verified image identity.");
        }
    }
}
