using System;
using System.Threading.Tasks;

namespace GameStudio.App
{
    // One admitted local file, served by its owning WebView2 without a network listener.
    /// <summary>Serves the local Studio entry page to its owning WebView without a network listener.</summary>
    internal sealed class StudioContent
    {
        private readonly GameStudio.Content.ContentStore _content;
        public Uri IndexUri { get; }

        public StudioContent(string folder)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(folder);
            _content = StudioRuntime.Create(folder);

            IndexUri = new Uri("https://studio-" + Guid.NewGuid().ToString("N") + ".invalid/index.html");
        }

        public static Task<StudioContent> CreateAsync(string folder)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(folder);

            return Task.Run(() => new StudioContent(folder));
        }

        public Task<byte[]> ReadAsync()
            => Task.Run(() => _content.ReadBytes("index.html"));
    }
}
