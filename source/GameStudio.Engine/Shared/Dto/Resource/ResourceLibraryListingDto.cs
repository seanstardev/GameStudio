using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.Engine
{
    public sealed class ResourceLibraryListingDto
    {
        public IReadOnlyList<ResourceBundleDto> Bundles { get; }
        public IReadOnlyList<ResourceBundleDto> GameBundles { get; }
        public IReadOnlyList<ResourceBundleDto> GlobalBundles { get; }
        public bool GameLimited { get; }
        public bool GlobalLimited { get; }

        internal ResourceLibraryListingDto(IEnumerable<ResourceBundleDto> game, IEnumerable<ResourceBundleDto> global, bool gameLimited, bool globalLimited)
        {
            if (game == null)
                throw new ArgumentNullException(nameof(game));
            if (global == null)
                throw new ArgumentNullException(nameof(global));

            GameBundles = Array.AsReadOnly(game.OrderByDescending(bundle => bundle.CreatedAt).ThenBy(bundle => bundle.Id, StringComparer.Ordinal).ToArray());
            GlobalBundles = Array.AsReadOnly(global.OrderByDescending(bundle => bundle.CreatedAt).ThenBy(bundle => bundle.Id, StringComparer.Ordinal).ToArray());
            Bundles = Array.AsReadOnly(GameBundles.Concat(GlobalBundles).ToArray());
            GameLimited = gameLimited;
            GlobalLimited = globalLimited;
        }
    }
}
