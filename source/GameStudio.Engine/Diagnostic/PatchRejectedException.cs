using System;

namespace GameStudio.Engine
{
    public sealed class PatchRejectedException : Exception
    {
        public PatchDiagnosticDto Diagnostic { get; }

        public PatchRejectedException(string message, PatchDiagnosticDto diagnostic)
            : base(message)
        {
            Diagnostic = diagnostic
                ?? throw new ArgumentNullException(nameof(diagnostic));
        }
    }
}
