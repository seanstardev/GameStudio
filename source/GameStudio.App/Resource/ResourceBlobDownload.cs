using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App
{
    /// <summary>Reads a blob in its browser frame and stages the bytes for resource capture.</summary>
    internal static class ResourceBlobDownload
    {
        private const string Script = """
            async config=>{
              const key='__gameStudioResourceBytes:'+config.id;
              if(config.mode==='stop'){const old=window[key];delete window[key];old?.controller.abort();await old?.reader?.cancel().catch(()=>{});return {ok:true};}
              if(config.mode==='begin'){
                const url=new URL(config.url,location.href);
                if(!['blob:','data:'].includes(url.protocol)||url.protocol==='blob:'&&url.origin!==location.origin)return {ok:false};
                const controller=new AbortController();
                const response=await fetch(url.href,{credentials:'omit',signal:controller.signal});
                if(!response.ok||!response.body)return {ok:false};
                window[key]={controller,reader:response.body.getReader(),bytes:0,pending:null,offset:0};return {ok:true};
              }
              const state=window[key];if(!state)return {ok:false};
              if(!state.pending||state.offset>=state.pending.length){const part=await state.reader.read();if(part.done)return {ok:true,done:true};state.pending=part.value;state.offset=0;}
              const part=state.pending.subarray(state.offset,state.offset+196608);state.offset+=part.length;state.bytes+=part.length;
              if(state.bytes>config.maximum){state.controller.abort();delete window[key];throw Error('Resource exceeds its download limit.');}
              let binary='';for(let i=0;i<part.length;i+=8192)binary+=String.fromCharCode(...part.subarray(i,i+8192));
              return {ok:true,done:false,data:btoa(binary)};
            }
            """;

        public static async Task ReadAsync(CoreWebView2 core, Uri address, string id, string destination,
            long maximum, Action ensureCurrent, CancellationToken cancellation)
        {
            ArgumentNullException.ThrowIfNull(core);
            ArgumentNullException.ThrowIfNull(address);
            ArgumentNullException.ThrowIfNull(ensureCurrent);
            var contexts = new List<int?> { null };
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromMinutes(2));
            var token = deadline.Token;
            var treeText = await core.CallDevToolsProtocolMethodAsync("Page.getFrameTree", "{}").WaitAsync(token);
            using var tree = JsonDocument.Parse(treeText);
            var frames = new Queue<JsonElement>();
            frames.Enqueue(tree.RootElement.GetProperty("frameTree"));
            var attempts = 0;
            while (frames.Count > 0 && attempts++ < 16)
            {
                var frame = frames.Dequeue();
                if (frame.TryGetProperty("childFrames", out var children))
                    foreach (var child in children.EnumerateArray())
                    {
                        if (frames.Count >= 16)
                            break;
                        frames.Enqueue(child);
                    }

                try
                {
                    var world = await core.CallDevToolsProtocolMethodAsync("Page.createIsolatedWorld", JsonSerializer.Serialize(new
                    {
                        frameId = frame.GetProperty("frame").GetProperty("id").GetString(), worldName = "GameStudioResourceReader"
                    })).WaitAsync(token);

                    using var parsed = JsonDocument.Parse(world);
                    contexts.Add(parsed.RootElement.GetProperty("executionContextId").GetInt32());
                }
                catch (Exception) when (token.IsCancellationRequested == false)
                {
                    // A removed/inaccessible frame cannot own a readable blob.
                }
            }
            foreach (var context in contexts)
            {
                ensureCurrent();
                var started = false;

                try
                {
                    var begin = await Evaluate("begin", context);
                    if (begin.GetProperty("ok").GetBoolean() == false)
                        continue;
                    started = true;
                    await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true);
                    long written = 0;
                    while (true)
                    {
                        var reply = await Evaluate("read", context);
                        ensureCurrent();
                        if (reply.GetProperty("ok").GetBoolean() == false)
                            throw new IOException(
                                "The resource blob became unavailable.");
                        if (reply.GetProperty("done").GetBoolean())
                            return;
                        var bytes = Convert.FromBase64String(reply.GetProperty("data").GetString()!);
                        written += bytes.Length;
                        if (written > maximum)
                            throw new IOException(
                                "The resource blob exceeds its download limit.");
                        await output.WriteAsync(bytes, token);
                    }
                }
                catch (Exception) when (started == false && token.IsCancellationRequested == false)
                {
                    // Try the next admitted frame's own isolated context.
                }
                finally
                {
                    if (started)
                    {
                        try { await Evaluate("stop", context, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2)); }
                        catch { /* Closing navigation already destroys its blob context. */ }
                    }
                }
            }
            throw new IOException(
                "The resource blob is not readable in this conversation. Ask the agent for a fresh downloadable link.");

            async Task<JsonElement> Evaluate(string mode, int? context, CancellationToken? selected = null)
            {
                ensureCurrent();

                var options = new Dictionary<string, object>
                {
                    ["expression"] = "(" + Script + ")(" + JsonSerializer.Serialize(new { mode, id, url = address.AbsoluteUri, maximum }) + ")",
                    ["awaitPromise"] = true, ["returnByValue"] = true
                };

                if (context.HasValue)
                    options["contextId"] = context.Value;

                var text = await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(options)).WaitAsync(selected
                    ?? token);

                using var document = JsonDocument.Parse(text);
                if (document.RootElement.TryGetProperty("exceptionDetails", out _))
                    throw new IOException(
                        "The provider could not read the resource bytes.");

                return document.RootElement.GetProperty("result").GetProperty("value").Clone();
            }
        }
    }
}
