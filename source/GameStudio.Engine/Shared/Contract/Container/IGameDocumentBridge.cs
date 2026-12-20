using System.Threading;

namespace GameStudio.Engine
{
    /// <summary>Exposes document processing to the Engine without a dependency on a browser host.</summary>
    public interface IGameDocumentBridge
    {
        string ProcessDocument(string kind, string input, CancellationToken cancellation);
    }
}
