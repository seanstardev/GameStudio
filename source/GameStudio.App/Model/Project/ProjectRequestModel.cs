using System;
using System.Threading.Tasks;

namespace GameStudio.App
{
    /// <summary>Associates an outgoing packet and its completion with the browser selected for that request.</summary>
    internal sealed class ProjectRequestModel
    {
        public BrowserView Agent { get; }
        public ProjectPacketDto Packet { get; }
        public string Provider { get; }
        public Task Completion { get; set; } = Task.CompletedTask;

        public ProjectRequestModel(BrowserView agent, ProjectPacketDto packet, string provider)
        {
            Agent = agent
                ?? throw new ArgumentNullException(nameof(agent));

            Packet = packet
                ?? throw new ArgumentNullException(nameof(packet));

            Provider = provider
                ?? throw new ArgumentNullException(nameof(provider));
        }
    }
}
