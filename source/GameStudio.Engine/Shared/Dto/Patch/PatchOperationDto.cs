using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.Engine
{
    public sealed class PatchOperationDto
    {
        public PatchOperationKindEnum Kind { get; }
        public string Path { get; }
        public string? MoveTo { get; }
        public int Number { get; }
        public int ResponseLine { get; }
        public IReadOnlyList<PatchHunkDto> Hunks { get; }
        public IReadOnlyList<string> AddedLines { get; }

        public PatchOperationDto(
            PatchOperationKindEnum kind,
            string path,
            int number,
            int responseLine,
            IEnumerable<PatchHunkDto> hunks,
            IEnumerable<string>? addedLines = null,
            string? moveTo = null)
        {
            Path = path
                ?? throw new ArgumentNullException(nameof(path));

            if (hunks == null)
                throw new ArgumentNullException(nameof(hunks));
            if (number < 1)
                throw new ArgumentOutOfRangeException(nameof(number));
            if (responseLine < 1)
                throw new ArgumentOutOfRangeException(nameof(responseLine));
            if (Enum.IsDefined(typeof(PatchOperationKindEnum), kind) == false)
                throw new ArgumentOutOfRangeException(nameof(kind));

            var hunkCopy = hunks.ToArray();

            var lineCopy = addedLines?.ToArray()
                ?? Array.Empty<string>();

            if (hunkCopy.Any(hunk => hunk == null) || lineCopy.Any(line => line == null))
                throw new ArgumentException(
                    "Patch content cannot contain null.");

            Kind = kind;
            Number = number;
            ResponseLine = responseLine;
            Hunks = Array.AsReadOnly(hunkCopy);
            AddedLines = Array.AsReadOnly(lineCopy);
            MoveTo = moveTo;
        }
    }
}
