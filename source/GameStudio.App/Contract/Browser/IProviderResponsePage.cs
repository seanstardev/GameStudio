using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GameStudio.App
{
    /// <summary>Only the operations available to a provider reader. The host retains the controller and origin checks.</summary>
    internal interface IProviderResponsePage
    {
        int Version { get; }
        int? FrameVersion { get; }
        string? Source { get; }
        bool CanInteract { get; }
        Task<JsonElement> ReadResponseAsync(object options, CancellationToken cancellation);
        Task<JsonElement> PerformActionAsync(string mode, string diffId, string address, string? epoch,
            Func<bool> current, CancellationToken cancellation);
        IDiffDownloadSource BindDownloads(ProjectPacketDto packet, int version, string source);
        void StopReading(string diffId);
    }
}
