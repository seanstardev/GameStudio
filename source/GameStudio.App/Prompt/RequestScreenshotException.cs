using System;

namespace GameStudio.App
{
    // Text was already inserted; preserve any listener while the user adds the image separately.
    internal sealed class RequestScreenshotException : InvalidOperationException
    {
        public RequestScreenshotException(Exception error)
            : base("The prompt was inserted, but its snap could not be attached. Use Snap to add it separately. "
                + (error
                    ?? throw new ArgumentNullException(nameof(error))).Message, error)
        {
        }
    }
}
