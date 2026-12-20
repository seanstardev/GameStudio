using System;
using System.Threading;

namespace GameStudio.App
{
    /// <summary>Owns one request's evidence and linked downloads for the current document.</summary>
    internal sealed class ProviderResponseWatch : IDisposable
    {
        private CancellationTokenSource _lifetime = new();

        public ProviderResponseWatch(ProjectPacketDto packet)
        {
            Packet = packet
                ?? throw new ArgumentNullException(nameof(packet));

            Downloads = new DiffDownloadSessionModel(packet.DiffId);
        }

        public ProjectPacketDto Packet { get; }
        public DiffReadContextDto? Context { get; set; }
        public DiffDownloadSessionModel Downloads { get; private set; }
        public CancellationToken Token
            => _lifetime.Token;

        public void PageChanged()
        {
            var previous = _lifetime;
            var downloads = Downloads;
            _lifetime = new CancellationTokenSource();
            Downloads = new DiffDownloadSessionModel(Packet.DiffId);
            Context = null;
            previous.Cancel();
            previous.Dispose();
            downloads.Dispose();
        }

        public void Dispose()
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
            Downloads.Dispose();
        }
    }
}
