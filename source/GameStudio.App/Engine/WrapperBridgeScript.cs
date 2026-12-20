namespace GameStudio.App
{
    /// <summary>Connects the trusted top-level Studio page to the native host and matches replies to pending requests.</summary>
    internal static class WrapperBridgeScript
    {
        public const string Script = """
            (() => {
              if (window !== window.top || location.origin !== EXPECTED_ORIGIN || location.pathname !== '/index.html') return;
              const pending = new Map();
              const protocol = 'gamestudio.wrapper-host/v1';
              let sequence = 0;
              let ended = false;
              chrome.webview.addEventListener('message', event => {
                const reply = event.data;
                if (reply?.channel !== 'gamestudio-project') return;
                const item = pending.get(reply.id);
                if (item) { pending.delete(reply.id); clearTimeout(item.timer); item.resolve(reply.result); }
              });
              addEventListener('pagehide', () => {
                ended = true;
                for (const item of pending.values()) { clearTimeout(item.timer); item.reject(new Error('The wrapper document closed.')); }
                pending.clear();
              });
              Object.defineProperty(window, 'gameStudioDesktop', { value: Object.freeze({
                protocol,
                request(action, options = {}) {
                  if (ended) return Promise.reject(new Error('The wrapper document closed.'));
                  return new Promise((resolve, reject) => {
                    const id = String(++sequence);
                    // The wrapper owns the slow-save indication. A delayed commit must retain its reply route.
                    const storage = action === 'engine' && options.command === 'storage' ? JSON.parse(options.json) : null;
                    const dataWrite = storage?.kind === 'data' && (storage.action === 'save' || storage.action === 'delete');
                    const timer = dataWrite ? null : setTimeout(() => {
                      pending.delete(id);
                      reject(new Error('The host did not respond. Retry the connection; standalone mode was not enabled.'));
                    }, 30000);
                    pending.set(id, { resolve, reject, timer });
                    try { chrome.webview.postMessage(JSON.stringify({channel:'gamestudio-project',id,action,options})); }
                    catch (error) { clearTimeout(timer); pending.delete(id); reject(error); }
                  });
                }
              }) });
            })();
            """;
    }
}
