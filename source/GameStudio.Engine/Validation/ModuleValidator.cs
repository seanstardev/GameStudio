using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace GameStudio.Engine
{
    /// <summary>Validates project modules before the Engine accepts their contents.</summary>
    public sealed class ModuleValidator
    {
        private readonly bool _reuse;

        public ModuleValidator() : this(true) { }

        internal ModuleValidator(bool reuse)
        {
            _reuse = reuse;
        }

        public IReadOnlyList<ModuleResourceDto> Validate(IEnumerable<GameResourceDto> resources, CancellationToken cancellation = default)
        {
            if (resources == null)
                throw new ArgumentNullException(nameof(resources));

            var entries = resources.ToArray();

            if (entries.Any(entry => entry == null))
                throw new ArgumentException(
                    "Resources cannot contain null.", nameof(resources));

            cancellation.ThrowIfCancellationRequested();

            ContainerCodec.RequireBridge();

            var keys = new string[_reuse
                ? entries.Length
                : 0];

            if (_reuse)
            {
                for (var index = 0; index < entries.Length; index++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    keys[index] = ValidationIdentity.Resource(entries[index]);
                }
            }

            var projectKey = _reuse
                ? ValidationIdentity.Project(keys)
                : "";

            if (_reuse && ValidationReuse.Projects.Find(projectKey) is { } known && known.Matches(entries))
            {
                cancellation.ThrowIfCancellationRequested();

                return known.Plans;
            }

            var request = JsonSerializer.Serialize(new
            {
                reuse = _reuse,
                entries = entries.Select(entry => new { path = entry.Path, mediaType = entry.MediaType, lines = entry.Lines })
            }, EngineJson.Compact);

            var result = ContainerCodec.Transform("validate", request, cancellation);
            using var document = JsonDocument.Parse(result);
            var plans = new List<ModuleResourceDto>();

            foreach (var row in document.RootElement.EnumerateArray())
            {
                plans.Add(new ModuleResourceDto(
                    row.GetProperty("path").GetString()!,
                    row.GetProperty("source").GetString()!,
                    row.GetProperty("type").GetString()!));
            }

            cancellation.ThrowIfCancellationRequested();

            if (_reuse)
                ValidationReuse.Projects.Store(projectKey, new ModuleProjectValidationDto(entries, plans),
                    512L + entries.Sum(ValidationIdentity.ResourceBytes) + plans.Sum(plan => plan.Source.Length * 2L + plan.Path.Length * 2L + 256L));

            return Array.AsReadOnly(plans.ToArray());
        }
    }
}
