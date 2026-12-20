using System;

namespace GameStudio.App
{
    internal sealed class GameRecycleFailedException : InvalidOperationException
    {
        internal GameRecycleFailedException(string message, Exception inner)
            : base(message
                ?? throw new ArgumentNullException(nameof(message)), inner
                ?? throw new ArgumentNullException(nameof(inner)))
        {
        }
    }
}
