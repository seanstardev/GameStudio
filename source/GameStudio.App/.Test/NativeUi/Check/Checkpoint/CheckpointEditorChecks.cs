using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class CheckpointEditorChecks
    {
        internal static void Exercise(CoreWebView2 core, bool threeDimensional)
        {
            Mode(core, "editor");
            var world = World(core);

            var edit = threeDimensional
                ? "const b=document.querySelector('[data-action=edit]');b.click();const entered=b.closest('[data-editing]').dataset.editing==='true';document.querySelector('[data-action=cancel]').click();return entered;"
                : "const b=document.getElementById('saveEditBtn');b.click();const entered=b.textContent.includes('Save');document.getElementById('cancelEditBtn').click();return entered;";

            Check(Probe(core, world, edit).GetBoolean(), "The real game's editor tools enter temporary editing in checkpoint preview");
            Program.Pump(Task.Delay(150));
            Mode(core, "published");
            Mode(core, "editor");
            var denied = Evaluate(core, "Promise.all(['data','user'].flatMap(kind=>['save','delete'].map(async action=>{const r=await gameStudioDesktop.request('engine',{json:JSON.stringify({channel:'test',sessionId:'preview',requestId:kind+action,action,kind,key:'checkpoint-probe',payload:{value:2}})});const v=JSON.parse(r.value);return !v.ok&&v.error.code==='read-only';}))).then(values=>values.every(Boolean))");
            Check(denied.GetBoolean(), "All four Data/User save and delete routes remain blocked");
            FreshAndEdit(core);
            Evaluate(core, "window.gameStudioShell.reloadGame().then(()=>true)");
            Until(() => Evaluate(core, "document.documentElement.dataset.checkpointPhase==='ready'").GetBoolean());
            FreshAndEdit(core);
            Console.WriteLine("PASS Wrapper reload discards temporary editor state and rebuilds from the checkpoint.");

            foreach (var mode in new[] { "published", "editor" })
            {
                foreach (var kind in new[] { "data", "user" })
                {
                    Mode(core, mode);
                    if (kind == "user")
                    {
                        CheckUserRefusal(core, mode);

                        continue;
                    }

                    var before = Evaluate(core, "document.getElementById('gameFrame').srcdoc").GetString();

                    var body = "const s=await gameStorage.ready();const d=await s.openDataDocument('denied-probe',{defaults:{value:1}});await d.edit(p=>({...p,value:2}));try{await d.save();return 'wrong-success'}catch(e){return e.code}";

                    Check(Probe(core, World(core), body).GetString() == "read-only",
                        "Actual SDK saving refuses " + kind + " in preview " + mode + " mode");
                    Until(() => Evaluate(core, "document.getElementById('gameFrame').srcdoc").GetString() != before
                        && Evaluate(core, "document.documentElement.dataset.checkpointPhase==='ready'").GetBoolean());
                    Check(true, "Refused saving returns to a playable ready game without a fatal startup error");
                }
            }
        }

        internal static void FreshAndEdit(CoreWebView2 core)
        {
            Mode(core, "editor");
            var result = Probe(core, World(core), "const fresh=typeof window.__checkpointProbeDoc==='undefined';const client=await window.gameStorage.ready();const doc=await client.openDataDocument('checkpoint-probe',{defaults:{value:1}});window.__checkpointProbeDoc=doc;const initial=doc.snapshot.value;await doc.edit(value=>({...value,value:99}));return {fresh,initial,value:doc.snapshot.value,dirty:doc.state.dirty};");
            Check(result.GetProperty("fresh").GetBoolean() && result.GetProperty("initial").GetInt32() == 1
                && result.GetProperty("value").GetInt32() == 99 && result.GetProperty("dirty").GetBoolean(),
                "A fresh preview has no previous draft; its actual editor SDK accepts a temporary in-memory change");
        }

        private static void CheckUserRefusal(CoreWebView2 core, string mode)
        {
            var world = World(core);
            var before = Evaluate(core, "document.getElementById('gameFrame').srcdoc").GetString();

            var refusal = Probe(core, world, """
                const client = await gameStorage.ready();
                const doc = await client.openDataDocument('temporary-edit', {defaults:{value:1}});
                await doc.edit(() => ({value:2}));
                window.previewEdit = doc;
                try {
                    await client.save('user', 'denied-probe', {value:2}, {expectedRevision:null});
                    return 'wrong-success';
                } catch (error) {
                    return error.code;
                }
                """);

            Check(refusal.GetString() == "read-only", "User writes are refused in checkpoint " + mode + " mode");

            var retained = Probe(core, world, """
                const doc = window.previewEdit;
                if (!doc.state.dirty || doc.snapshot.value !== 2) return false;
                await doc.edit(value => ({value:value.value + 1}));
                return doc.state.dirty && doc.snapshot.value === 3;
                """);

            Check(retained.GetBoolean()
                && Evaluate(core, "document.getElementById('gameFrame').srcdoc").GetString() == before
                && Evaluate(core, "document.documentElement.dataset.checkpointPhase==='ready'").GetBoolean(),
                "A refused User save keeps the same ready preview and editable temporary Data in " + mode + " mode");
        }

        private static void Mode(CoreWebView2 core, string mode)
        {
            Evaluate(core, "document.getElementById('" + mode + "ModeBtn').click();true");
            Until(() => Evaluate(core, "document.getElementById('" + mode + "ModeBtn').getAttribute('aria-checked')==='true'").GetBoolean());
            Check(Evaluate(core, "!document.getElementById('" + mode + "ModeBtn').hidden").GetBoolean(), "Checkpoint mode is available and confirmed: " + mode);
        }

        private static string Frame(CoreWebView2 core)
        {
            var task = core.CallDevToolsProtocolMethodAsync("Page.getFrameTree", "{}");
            Program.Pump(task);
            using var json = JsonDocument.Parse(task.Result);
            return json.RootElement.GetProperty("frameTree").GetProperty("childFrames")[0].GetProperty("frame").GetProperty("id").GetString()!;
        }

        private static int World(CoreWebView2 core)
        {
            var task = core.CallDevToolsProtocolMethodAsync("Page.createIsolatedWorld", JsonSerializer.Serialize(new { frameId = Frame(core), worldName = "checkpoint-editor-inspection" }));
            Program.Pump(task);
            using var json = JsonDocument.Parse(task.Result);
            return json.RootElement.GetProperty("executionContextId").GetInt32();
        }

        private static JsonElement Probe(CoreWebView2 core, int context, string body)
        {
            // A refused save can replace the frame before a second poll of its DOM.
            // Await the real SDK result in the surviving wrapper, scoped to this frame and probe.
            var token = Guid.NewGuid().ToString("N");
            Evaluate(core, $$"""
                (() => {
                    const frame = document.getElementById('gameFrame').contentWindow;
                    window.checkpointResult = new Promise((resolve, reject) => {
                        function receive(event) {
                            if (event.source !== frame || event.data?.probe !== '{{token}}') return;
                            clearTimeout(timeout);
                            removeEventListener('message', receive);
                            resolve(event.data);
                        }
                        const timeout = setTimeout(() => {
                            removeEventListener('message', receive);
                            reject(new Error('Editor probe timed out'));
                        }, 10000);
                        addEventListener('message', receive);
                    });
                    return true;
                })()
                """);

            var script = "(async()=>{const send=result=>parent.postMessage({probe:'" + token + "',...result},'*');"
                + "try{const value=await(async()=>{" + body + "})();send({ok:true,value});}"
                + "catch(error){send({ok:false,error:String(error)});}})();";

            Evaluate(core, "(()=>{const s=document.createElement('script');s.textContent=" + JsonSerializer.Serialize(script)
                + ";document.head.append(s);s.remove();return true;})()", context);

            var result = Evaluate(core, "window.checkpointResult");
            if (result.GetProperty("ok").GetBoolean() == false)
                throw new InvalidOperationException("Actual editor SDK probe failed: " + result.GetProperty("error").GetString());
            return result.GetProperty("value").Clone();
        }

        private static JsonElement Evaluate(CoreWebView2 core, string expression, int? context = null)
        {
            var options = new Dictionary<string, object> { ["expression"] = expression, ["awaitPromise"] = true, ["returnByValue"] = true };
            if (context != null)
                options["contextId"] = context.Value;
            var task = core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(options));
            Program.Pump(task, 30);
            using var json = JsonDocument.Parse(task.Result);
            if (json.RootElement.TryGetProperty("exceptionDetails", out var error))
                throw new InvalidOperationException("Checkpoint browser check failed: " + error);
            return json.RootElement.GetProperty("result").GetProperty("value").Clone();
        }

        private static void Until(Func<bool> predicate)
        {
            var end = DateTime.UtcNow.AddSeconds(30);
            while (predicate() == false)
            {
                if (DateTime.UtcNow > end)
                    throw new TimeoutException(
                        "Checkpoint editor readiness did not settle.");
                Program.Pump(Task.Delay(50));
            }
        }

        private static void Check(bool passed, string message)
        {
            if (passed == false)
                throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }
    }
}
