namespace GameStudio.App
{
    // Explicit user action only. This script is independent of the native browser transport.
    /// <summary>Checks the watched page and request identity before performing an explicit response action.</summary>
    internal static class ResponsePageActionScript
    {
        public const string Script = """
            (config) => {
              const state=window['__gameStudioPendingDiff:'+config.id];
              const result=(status,extra={})=>({status,...extra});
              if(location.href!==config.url||Date.now()>config.expires)return result('page-changed');
              if(!state||state.id!==config.id||state.baselining)return result('watch-unavailable');
              if(config.mode==='inspect')return result('watch-ready',{epoch:state.nativeEpoch});
              if(state.nativeEpoch!==config.epoch)return result('watch-unavailable');
              const begin='GAMESTUDIO_DIFF_BEGIN:'+config.id,end='GAMESTUDIO_DIFF_END:'+config.id;
              const excluded='form,input,button,script,style,noscript,textarea:not([readonly]),[contenteditable]:not([contenteditable="false"]),[role="textbox"]:not([aria-readonly="true"]):not([contenteditable="false"])';
              const roots=new Set(Array.from(document.querySelectorAll('pre,code,[role="code"],textarea[readonly]'),node=>node.closest('pre')||node));
              if(roots.size>128)return result('too-many-viewers');
              let budget=8192,characters=0;
              const textOf=root=>{
                if(root.tagName==='TEXTAREA'){
                  characters+=root.value.length;
                  return characters>2097152?null:root.value;
                }
                const walk=document.createTreeWalker(root,NodeFilter.SHOW_TEXT);let node,text='';
                while((node=walk.nextNode())){
                  if(--budget<0)return null;
                  if(node.parentElement?.closest(excluded))continue;
                  characters+=node.data.length;if(characters>2097152)return null;
                  text+=node.data;
                }
                return text;
              };
              const label=button=>(button.getAttribute('aria-label')||button.getAttribute('title')||button.textContent||'').trim().replace(/\s+/g,' ');
              const enabled=button=>button.isConnected&&!button.disabled&&button.getAttribute('aria-disabled')!=='true'
                &&!button.closest('[hidden],[inert]')&&button.getClientRects().length>0
                &&getComputedStyle(button).visibility!=='hidden';
              const controls=scope=>Array.from(scope.querySelectorAll('button,[role="button"]')).filter(enabled);
              const copies=scope=>controls(scope).filter(button=>/^(copy|copy code|copy response|copy message)(?: to clipboard)?$/i.test(label(button)));
              const choices=new Map();
              for(const root of roots){
                if(root.closest(excluded)||state.initialViewers?.has(root))continue;
                const text=textOf(root);if(text===null)return result('viewer-limit');
                const at=text.indexOf(begin),after=text[at+begin.length];
                if(at<0||after&&/[a-zA-Z0-9_-]/.test(after)||text.includes(end))continue;
                let scope=root,copy=[];
                for(let depth=0;scope&&depth<12;depth++,scope=scope.parentElement){
                  if(scope.matches('body,html,main,form,[role="feed"]'))break;
                  if(scope.querySelector('input,textarea:not([readonly]),[contenteditable]:not([contenteditable="false"])'))break;
                  copy=copies(scope);
                  if(copy.length===1)break;
                  if(copy.length>1){scope=null;break;}
                }
                if(!scope||copy.length!==1)continue;
                const expanded=controls(scope).filter(button=>button.getAttribute('aria-expanded')==='false'
                  &&/^(expand(?: code| message)?|show (?:more|code|full code))$/i.test(label(button))
                  &&(button.getAttribute('aria-controls')?scope.contains(document.getElementById(button.getAttribute('aria-controls'))):scope===root||scope.matches('article,[role="article"]')));
                if(expanded.length>1)return result('ambiguous-controls');
                choices.set(copy[0],{root,scope,copy:copy[0],expand:expanded[0]});
              }
              if(choices.size!==1)return result(choices.size?'ambiguous-viewers':'no-incomplete-viewer');
              const choice=choices.values().next().value;
              if(config.mode==='probe')return result('available',{expand:!!choice.expand,copyLabel:label(choice.copy)});
              const button=config.mode==='expand'?choice.expand:config.mode==='copy'?choice.copy:null;
              if(!button)return result(config.mode==='expand'?'not-collapsed':'invalid-action');
              if(!enabled(button))return result('control-unavailable');
              button.click();
              return result(config.mode==='expand'?'expanded':'copy-requested');
            }
            """;
    }
}
