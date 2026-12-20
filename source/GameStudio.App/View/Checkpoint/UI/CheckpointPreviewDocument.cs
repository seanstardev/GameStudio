using System;
using System.Linq;
using System.Text;
using System.Text.Json;
using GameStudio.Engine;

namespace GameStudio.App
{
    // An in-memory host implemented wholly inside the isolated sandbox. There is no native write bridge.
    internal static class CheckpointPreviewDocument
    {
        internal static string Create(string shell, CheckpointStore store, CheckpointInfoDto checkpoint)
        {
            ArgumentNullException.ThrowIfNull(shell);
            ArgumentNullException.ThrowIfNull(store);
            ArgumentNullException.ThrowIfNull(checkpoint);
            var game = Encoding.UTF8.GetString(store.ReadGame(checkpoint.Folder));
            var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, MaxDepth = 128 };
            var records = store.ReadRecords(checkpoint.Folder).Select(record => JsonSerializer.Deserialize<JsonElement>(record.EnvelopeJson, options)).ToArray();

            var payload = JsonSerializer.Serialize(new { name = checkpoint.GameName, game, records, theme = StudioTheme.Wrapper },
                options);

            var script = "<script>(()=>{const p=" + payload + ";const session='checkpoint-preview';const status={version:1,canSave:false,changesAtRisk:false};"
                + "window.gameStudioDesktop=Object.freeze({protocol:'gamestudio.wrapper-host/v1',async request(action,o={}){let value={};"
                + "if(action==='host-startup')value={protocol:this.protocol,hostSessionId:session,host:{name:'Game Studio',kind:'checkpoint-preview'},theme:p.theme,"
                + "game:{id:'checkpoint',title:p.name},modes:{allowed:['editor','published'],initial:'published'},storage:{owner:'host',access:{data:'read-only',user:'read-only'}},"
                + "controls:{reload:true,audio:true,fullscreen:'disabled'},audio:{muted:true,volume:0.7},ui:{studioWarnings:'wrapper'}};"
                + "else if(action==='game-startup-state'){document.documentElement.dataset.checkpointPhase=o.phase;document.documentElement.dataset.checkpointReason=o.reason||'';}"
                + "else if(action==='game-source')value={hostSessionId:session,gameId:'checkpoint',loadId:'checkpoint-'+Date.now(),name:p.name,html:p.game};"
                + "else if(action==='engine'){const r=JSON.parse(o.json);let result;const reply={channel:r.channel,sessionId:r.sessionId,requestId:r.requestId,ok:true};"
                + "switch(r.action){case 'ready':{const records=[],deferred=[];let bytes=0;for(const item of p.records){const size=new TextEncoder().encode(JSON.stringify(item)).length;"
                + "if(bytes+size>262144)deferred.push({kind:item.kind,key:item.key});else{records.push(item);bytes+=size;}}"
                + "result={available:true,records,deferred,capabilities:{kinds:['data','user'],maxRecordBytes:2097152,historyKinds:[]},status};break;}"
                + "case 'read':result=p.records.find(x=>x.kind===r.kind&&x.key===r.key)||null;break;"
                + "case 'list':result=p.records.filter(x=>x.kind===r.kind).map(({kind,key,revision,updatedAt})=>({kind,key,revision,updatedAt}));break;"
                + "case 'authoring-status':result=status;break;case 'ack':result={acknowledged:true};break;case 'discard':result={reloading:true};break;"
                + "default:reply.ok=false;reply.error={code:'read-only',message:'This record is read-only. Nothing was saved.'};}"
                + "if(reply.ok)reply.result=result;value=JSON.stringify(reply);}return {ok:true,value};}});})();</script>";

            return shell.Replace("<head>", "<head>" + script, StringComparison.Ordinal);
        }
    }
}
