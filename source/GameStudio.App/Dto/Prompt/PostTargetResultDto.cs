using System;
using Avalonia;

namespace GameStudio.App
{
    internal sealed class PostTargetResultDto
    {
        public Point? Target { get; }
        public string Message { get; }
        public string Diagnostic { get; }

        public PostTargetResultDto(Point target)
        {
            if (double.IsFinite(target.X) == false || double.IsFinite(target.Y) == false
                || target.X < 0 || target.X >= 1 || target.Y < 0 || target.Y >= 1)
                throw new ArgumentOutOfRangeException(nameof(target));

            Target = target;
            Message = "";
            Diagnostic = "";
        }

        public PostTargetResultDto(string message, string diagnostic)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(message);
            ArgumentNullException.ThrowIfNull(diagnostic);
            Message = message;
            Diagnostic = diagnostic[..Math.Min(16384, diagnostic.Length)];
        }
    }
}
