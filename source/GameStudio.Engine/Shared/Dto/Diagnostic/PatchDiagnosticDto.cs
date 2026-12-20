using System;

namespace GameStudio.Engine
{
    public sealed class PatchDiagnosticDto
    {
        public string Code { get; }
        public string? Path { get; }
        public int? Block { get; }
        public int? ResponseLine { get; }
        public int? SourceLine { get; }
        public int? SourceEndLine { get; }
        public int? Column { get; }
        public int? Matches { get; }
        public int? Hunk { get; }
        public string? Section { get; }
        public int? Element { get; }

        public PatchDiagnosticDto(
            string code,
            string? path = null,
            int? block = null,
            int? responseLine = null,
            int? sourceLine = null,
            int? sourceEndLine = null,
            int? column = null,
            int? matches = null,
            int? hunk = null,
            string? section = null,
            int? element = null)
        {
            Code = code
                ?? throw new ArgumentNullException(nameof(code));

            OneBased(block, nameof(block));
            OneBased(hunk, nameof(hunk));
            OneBased(responseLine, nameof(responseLine));
            OneBased(sourceLine, nameof(sourceLine));
            OneBased(sourceEndLine, nameof(sourceEndLine));
            OneBased(column, nameof(column));
            OneBased(element, nameof(element));

            if (section != null && section != "SEARCH" && section != "REPLACE")
                throw new ArgumentException(
                    "The encoded section must be SEARCH or REPLACE.", nameof(section));

            if (matches < 0)
                throw new ArgumentOutOfRangeException(
                    nameof(matches),
                    "Match counts cannot be negative.");
            if (sourceLine.HasValue && sourceEndLine.HasValue && sourceEndLine < sourceLine)
                throw new ArgumentOutOfRangeException(nameof(sourceEndLine));

            Path = path;
            Block = block;
            ResponseLine = responseLine;
            SourceLine = sourceLine;
            SourceEndLine = sourceEndLine;
            Column = column;
            Matches = matches;
            Hunk = hunk;
            Section = section;
            Element = element;
        }

        private static void OneBased(int? value, string name)
        {
            if (value < 1)
                throw new ArgumentOutOfRangeException(name,
                    "Diagnostic locations are one-based.");
        }
    }
}
