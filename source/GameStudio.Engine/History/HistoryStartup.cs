using System;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.History;

namespace GameStudio.Engine
{
    /// <summary>Prepares the project history before the session accepts changes.</summary>
    internal sealed class HistoryStartup
    {
        private readonly IProjectStorage _storage;
        private readonly string _gameId;

        internal HistoryStartup(IProjectStorage storage, string gameId)
        {
            _storage = storage
                ?? throw new ArgumentNullException(nameof(storage));

            _gameId = gameId
                ?? throw new ArgumentNullException(nameof(gameId));
        }

        internal async Task<string?> EnsureAsync(IProjectMutation mutation, bool recover, CancellationToken cancellation)
        {
            var session = new HistorySession(new EngineHistoryStorage(_storage, mutation, cancellation, _gameId));
            if (await _storage.InspectAsync("state/base.html", cancellation).ConfigureAwait(false) == null)
            {
                if ((await _storage.ListAsync("state/applied", cancellation).ConfigureAwait(false)).Count != 0
                    || (await _storage.ListAsync("state/redo", cancellation).ConfigureAwait(false)).Count != 0
                    || await _storage.InspectAsync("state/transition.xml", cancellation).ConfigureAwait(false) != null
                    || await _storage.InspectAsync("state/stage.xml", cancellation).ConfigureAwait(false) != null)
                    throw new System.IO.InvalidDataException("History is missing its baseline.");

                await Task.Run(() => session.Initialize(_gameId, cancellation), cancellation).ConfigureAwait(false);
            }

            if (recover)
            {
                return await Task.Run(() => session.Recover(cancellation)
                    ? session.ReadPosition(cancellation).CurrentSha256
                    : null, cancellation).ConfigureAwait(false);
            }

            return null;
        }
    }
}
