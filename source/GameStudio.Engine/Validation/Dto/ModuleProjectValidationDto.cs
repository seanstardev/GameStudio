using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.Engine
{
    internal sealed class ModuleProjectValidationDto
    {
        private readonly GameResourceDto[] _resources;
        internal IReadOnlyList<ModuleResourceDto> Plans { get; }

        internal ModuleProjectValidationDto(IEnumerable<GameResourceDto> resources, IEnumerable<ModuleResourceDto> plans)
        {
            if (resources == null)
                throw new ArgumentNullException(nameof(resources));
            if (plans == null)
                throw new ArgumentNullException(nameof(plans));

            _resources = resources.ToArray();
            Plans = Array.AsReadOnly(plans.ToArray());
        }

        internal bool Matches(IReadOnlyList<GameResourceDto> resources)
        {
            if (resources.Count != _resources.Length)
                return false;

            for (var index = 0; index < _resources.Length; index++)
            {
                if (ValidationIdentity.SameResource(_resources[index], resources[index]) == false)
                    return false;
            }

            return true;
        }
    }
}
