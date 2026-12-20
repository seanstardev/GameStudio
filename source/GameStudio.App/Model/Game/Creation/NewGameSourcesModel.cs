using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.App
{
    /// <summary>Tracks open games that can supply material for a new game.</summary>
    internal sealed class NewGameSourcesModel
    {
        private IReadOnlyList<string> _openGames = Array.Empty<string>();
        public IReadOnlyList<string> OpenGames
            => _openGames;

        public event Action? ChangedEvt;

        public void SetOpenGames(IEnumerable<string> names)
        {
            ArgumentNullException.ThrowIfNull(names);
            var next = names.Where(name => string.IsNullOrEmpty(name) == false).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (_openGames.SequenceEqual(next, StringComparer.OrdinalIgnoreCase))
                return;
            _openGames = Array.AsReadOnly(next);
            ChangedEvt?.Invoke();
        }
    }
}
