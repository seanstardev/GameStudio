namespace GameStudio.App
{
    /// <summary>Supplies the provider-independent page script that scans for marked replies.</summary>
    internal static class DiffResponseReader
    {
        // Fixed, provider-independent DOM reader. No observer, page screenshots or network hooks.
        public const string Script = """
            (config) => {
              const key=(config.nativeFrame?'__gameStudioFrameDiff:':'__gameStudioPendingDiff:')+config.id;
              if(config.mode==='stop') {
                if(window[key]?.id===config.id)delete window[key];
                return {status:'stopped'};
              }
              if(!document.body)return {status:'waiting'};
              let state=window[key];
              if(state?.nativeEpoch!==config.nativeEpoch||config.mode==='retry'&&state?.id!==config.id)state=null;
              if(config.mode!=='begin'&&state&&state.id!==config.id)return {status:'lost'};
              if(config.mode!=='begin'&&!state&&!config.recover)return {status:'lost'};
              if(config.mode==='begin'||!state) {
                state={id:config.id,nativeEpoch:config.nativeEpoch,baseline:new WeakMap(),baselining:config.mode==='begin',observedArtifacts:new WeakMap(),observedBodies:new Map(),observedBodyCharacters:0,initialArtifacts:new WeakMap(),initialViewers:new WeakSet(),snapshotSlices:0,linkBaseline:new WeakMap(),observedLinks:new WeakMap(),prompt:config.prompt||'',buffer:'',tail:''};
                window[key]=state;
              }
              if(config.mode==='retry'){state.baselining=false;state.walkers=null;return {status:'waiting'};}
              const kind=config.id.startsWith('resource-')?'RESOURCE':'DIFF';
              const begin='GAMESTUDIO_'+kind+'_BEGIN:'+config.id,end='GAMESTUDIO_'+kind+'_END:'+config.id;
              const prompt=state.prompt.replace(/\s+/g,'');
              const dataCarrier=text=>{
                if(text.length>2097152||!text.includes(begin))return '';
                try{
                  const pending=[JSON.parse(text)],parts=[];let count=0;
                  while(pending.length&&count++<2048){
                    const value=pending.pop();
                    if(typeof value==='string'&&value.includes(begin)&&value.includes(end))parts.push(value);
                    else if(value&&typeof value==='object'){
                      const values=Object.values(value);
                      if(values.length+pending.length>2048)return '';
                      pending.push(...values);
                    }
                  }
                  return parts.join('\n');
                }catch{return '';}
              };
              const baseline=state.baselining;
              const candidateLimit=Number.isSafeInteger(config.candidateLimit)?Math.max(0,Math.min(4194304,config.candidateLimit)):4194304;
              const candidateCountLimit=Number.isSafeInteger(config.candidateCountLimit)?Math.max(0,Math.min(16,config.candidateCountLimit)):16;
              const mask=NodeFilter.SHOW_TEXT|NodeFilter.SHOW_ELEMENT;
              if(!state.walkers) {
                state.walkers=[{walker:document.createTreeWalker(document.body,mask),doc:document,frame:null,parent:null,depth:0}];
                state.documents=new WeakSet([document]);state.context=null;state.candidateContexts=new Map();state.newCandidates=new Set();state.linkContexts=new Map();state.frameAttempts=0;state.passIncomplete=false;
                state.links=[];state.frameHints=[];state.linkOverflow=false;state.nestedCode=new WeakMap();
                state.scan={nodes:0,eligible:0,changed:0,excluded:0,editable:0,complete:0,prose:0,prompt:0,malformed:0,downloadExact:0,downloadGeneric:0,downloadBaseline:0,downloadOmitted:0,downloadNewLinks:0,artifactContainers:0,artifactChanged:0,artifactBaseline:0,artifactIncomplete:0,artifactMalformed:0,artifactWrongId:0,artifactUnsupported:0,artifactPrompt:0,artifactCandidates:0,artifactExcluded:0,collapsedCodeTextNodes:0,artifactOversize:0,artifactOmitted:0,artifactCharacters:0,artifactNumericNodes:0,artifactNewResponses:0,artifactChangedResponses:0,artifactUnchangedResponses:0,snapshotNodes:0,snapshotSlices:0,snapshotNodeYields:0,snapshotTimeYields:0,frames:0,frameDocuments:0,frameInaccessible:0,frameNotReady:0,frameExcluded:0,frameLimit:0,frameDepth:0,frameChanged:0};
                state.artifact=null;state.artifactBudget=0;state.candidateOverflow=false;state.buffer='';state.tail='';state.collecting=false;state.candidateNodes=0;state.numericNodes=0;state.candidates=[];state.candidateBytes=0;state.passOversize=false;
              }
              const contextLive=context=>{
                for(let current=context;current;current=current.parent){
                  if(!current.frame)continue;
                  try{if(current.frame.isConnected===false||current.frame.contentDocument!==current.doc)return false;}catch{return false;}
                }
                return true;
              };
              const report=(status,extra={})=>({status,baselineComplete:!state.baselining,snapshotPhase:baseline?'initial':'monitoring',frameHints:state.frameHints,links:state.links.filter(value=>contextLive(state.linkContexts.get(value.href))),newCandidates:state.candidates.map((patch,index)=>state.newCandidates.has(patch)?index:-1).filter(index=>index>=0),scan:{...state.scan,links:state.links.length,incomplete:!!(state.collecting||state.passIncomplete),candidates:state.candidates.length,candidateCharacters:state.candidateBytes},...extra});
              const closest=(element,selector)=>{
                while(element){const match=element.closest?.(selector);if(match)return match;element=element.getRootNode?.().host;}
                return null;
              };
              const codeBodySelector='code,[role="code"],textarea[readonly],[role="textbox"][aria-readonly="true"],[role="textbox"][contenteditable="false"]';
              const hasCodeBody=pre=>{
                if(!state.nestedCode.has(pre))state.nestedCode.set(pre,!!pre.querySelector(codeBodySelector));
                return state.nestedCode.get(pre);
              };
              const collapsedCode=(parent,root)=>{
                if(!root||closest(parent,'textarea:not([readonly]),[contenteditable]:not([contenteditable="false"]),[role="textbox"]:not([aria-readonly="true"]):not([contenteditable="false"])'))return false;
                let hidden=closest(parent,'[hidden]'),count=0;
                while(hidden&&count++<16){
                  const internal=hidden===root||root.contains?.(hidden);
                  const wrapper=['DIV','SPAN'].includes(hidden.tagName)&&root.parentElement===hidden&&hidden.childElementCount===1;
                  if(!internal&&!wrapper)return false;
                  hidden=closest(hidden.parentElement||hidden.getRootNode?.().host,'[hidden]');
                }
                return !hidden;
              };
              const markerLine=(text,marker,at)=>{
                if(at<0||(at>0&&text[at-1]!=='\n'))return false;
                let tail=at+marker.length;while(text[tail]===' '||text[tail]==='\t')tail++;
                return tail===text.length||text[tail]==='\n'||text.slice(tail,tail+2)==='\r\n';
              };
              const markerIndex=(text,marker,start=0)=>{
                let at=text.indexOf(marker,start);
                while(at>=0){if(markerLine(text,marker,at))return at;at=text.indexOf(marker,at+marker.length);}
                return -1;
              };
              const decode=value=>{for(let pass=0;pass<3;pass++){try{const next=decodeURIComponent(value);if(next===value)break;value=next;}catch{break;}}return value;};
              const link=(node,href,name='',text='',download=false)=>{
                if(typeof href!=='string'||!href||href.length>32768)return;
                if(node.ownerDocument&&(config.nativeFrame||node.ownerDocument!==document)){try{href=new URL(href,node.ownerDocument.baseURI).href;}catch{return;}}
                name=String(name).slice(0,1024);text=String(text).slice(0,1024);
                const label=decode(href+' '+name+' '+text).toLowerCase();
                const exact=new RegExp('(^|[^a-z0-9_.-])'+config.id+'(?:\\.patch)?(?=$|[^a-z0-9_.-])','i').test(label);
                if(!exact&&!download&&!/\.patch(?:$|[?&#\s"'<>])|\bdownload\b/i.test(label))return;
                state.scan[exact?'downloadExact':'downloadGeneric']++;
                const signature=href+'\n'+name+'\n'+text+'\n'+download;
                if(baseline){state.linkBaseline.set(node,signature);state.observedLinks.set(node,signature);return;}
                if(state.linkBaseline.get(node)===signature){state.scan.downloadBaseline++;return;}
                if(node.nodeType===1&&state.observedLinks.get(node)!==signature){state.observedLinks.set(node,signature);state.scan.downloadNewLinks++;}
                if(state.links.some(value=>value.href===href))return;
                if(state.links.length>=16){
                  const replace=exact?state.links.findLastIndex(value=>!value.exact):-1;
                  if(replace>=0)state.links.splice(replace,1);
                  else{if(exact)state.linkOverflow=true;state.scan.downloadOmitted++;return;}
                }
                state.linkContexts.set(href,state.context);state.links.push({href,name,text,download,exact});
                state.links.sort((a,b)=>Number(b.exact)-Number(a.exact));
              };
              // Exact bounded content history classifies remounted nodes; it never skips validation candidates.
              const rememberBody=body=>{
                if(state.observedBodies.has(body))return false;
                while(state.observedBodies.size&&(state.observedBodies.size>=128||state.observedBodyCharacters+body.length>4194304)){
                  const oldest=state.observedBodies.keys().next().value;
                  state.observedBodies.delete(oldest);state.observedBodyCharacters-=oldest.length;
                }
                state.observedBodies.set(body,true);state.observedBodyCharacters+=body.length;return true;
              };
              const addCandidate=(json,context=state.context,newResponse=false)=>{
                const firstObservation=rememberBody(json);
                if(newResponse&&firstObservation)state.newCandidates.add(json);
                if(state.candidates.includes(json)){state.candidateContexts.set(json,context);return true;}
                if(state.candidates.length>=candidateCountLimit||state.candidateBytes+json.length>candidateLimit){state.candidateOverflow=true;return false;}
                state.candidateContexts.set(json,context);state.candidateBytes+=json.length;state.candidates.push(json);return true;
              };
              // Collect only one semantic code container at a time, using the existing bounded walk.
              // Do not use whole-page textContent, strip line numbers, repair JSON or join separate artifacts.
              const finishArtifact=()=>{
                const item=state.artifact;state.artifact=null;if(!item)return;
                state.scan.artifactContainers++;
                if(!baseline&&!item.changed){state.scan.artifactBaseline++;return;}
                state.scan.artifactChanged++;
                if(item.oversize){state.scan.artifactOversize++;return;}
                if(item.omitted){state.scan.artifactOmitted++;return;}
                const text=item.parts.join(''),a=markerIndex(text,begin),b=markerIndex(text,end,a+begin.length);
                if(a<0||b<0){state.scan.artifactIncomplete++;return;}
                if(prompt&&prompt.includes(text.slice(a,b+end.length).replace(/\s+/g,''))){state.scan.artifactPrompt++;return;}
                const patch=text.slice(a+begin.length,b).replace(/^\r?\n/,'');
                const previous=state.observedArtifacts.get(item.root);
                if(baseline){rememberBody(patch);state.initialArtifacts.set(item.root,patch);state.observedArtifacts.set(item.root,patch);state.scan.artifactBaseline++;return;}
                if(state.initialArtifacts.get(item.root)===patch){state.scan.artifactBaseline++;return;}
                if(previous===patch){state.scan.artifactUnchangedResponses++;addCandidate(patch,item.context);return;}
                const newlyObserved=!state.observedBodies.has(patch);
                if(addCandidate(patch,item.context,newlyObserved)){
                  state.observedArtifacts.set(item.root,patch);
                  state.scan[newlyObserved?(previous===undefined?'artifactNewResponses':'artifactChangedResponses'):'artifactUnchangedResponses']++;
                  state.scan.artifactCandidates++;
                }
              };
              const collectArtifact=(root,text,changed)=>{
                if(baseline&&root){state.initialViewers.add(root);const pre=root.closest?.('pre');if(pre)state.initialViewers.add(pre);}
                if(state.artifact?.root!==root){finishArtifact();if(root)state.artifact={root,context:state.context,parts:[],characters:0,changed:false,oversize:false,omitted:false};}
                const item=state.artifact;if(!item||typeof text!=='string')return;
                item.changed||=changed;item.characters+=text.length;
                if(/^\s*\d{1,8}\s*$/.test(text))state.scan.artifactNumericNodes++;
                if(item.characters>2097152){item.oversize=true;item.parts=[];return;}
                if(state.artifactBudget+text.length>4194304){item.omitted=true;item.parts=[];return;}
                state.artifactBudget+=text.length;state.scan.artifactCharacters+=text.length;
                if(!item.oversize&&!item.omitted)item.parts.push(text);
              };
              const next=()=>{
                while(state.walkers.length){
                  const context=state.walkers[state.walkers.length-1];
                  if(!contextLive(context)){state.scan.frameChanged++;state.walkers.pop();continue;}
                  const value=context.walker.nextNode();
                  if(value){
                    if(state.context?.doc!==context.doc){
                      finishArtifact();state.passIncomplete||=state.collecting;state.buffer='';state.tail='';state.collecting=false;state.candidateNodes=0;state.numericNodes=0;
                    }
                    state.context=context;return value;
                  }
                  state.walkers.pop();
                }
                return null;
              };
              const start=performance.now();let nodes=0,node;
              if(baseline){state.snapshotSlices++;state.scan.snapshotSlices=state.snapshotSlices;}
              while((node=next())) {
                state.scan.nodes++;if(baseline)state.scan.snapshotNodes++;
                const element=node.nodeType===1;
                if(baseline&&element&&node.matches?.('pre,code,[role="code"],textarea[readonly]'))state.initialViewers.add(node);
                if(element&&node.shadowRoot)state.walkers.push({...state.context,walker:state.context.doc.createTreeWalker(node.shadowRoot,mask)});
                if(element&&node.tagName==='IFRAME'&&config.nativeFrames){
                  state.scan.frames++;
                  const excluded=!!closest(node,'[hidden],textarea,[contenteditable]:not([contenteditable="false"]),[role="textbox"]:not([aria-readonly="true"]):not([contenteditable="false"])');
                  if(state.frameHints.length<16){
                    try{
                      const src=node.hasAttribute('srcdoc')?'about:srcdoc':new URL(node.getAttribute('src')||'about:blank',node.ownerDocument.baseURI).href;
                      if(src.length<=2048)state.frameHints.push({src,name:(node.getAttribute('name')||'').slice(0,256),excluded});
                    }catch{/* Unresolvable frame sources cannot admit a native frame. */}
                  }
                }
                if(element&&node.tagName==='IFRAME'&&!config.nativeFrames){
                  state.scan.frames++;
                  const excluded=closest(node,'[hidden],textarea,[contenteditable]:not([contenteditable="false"]),[role="textbox"]:not([aria-readonly="true"]):not([contenteditable="false"])');
                  if(excluded)state.scan.frameExcluded++;
                  else if(state.context.depth>=4)state.scan.frameDepth++;
                  else if(state.scan.frameDocuments>=16||state.frameAttempts>=64)state.scan.frameLimit++;
                  else{
                    state.frameAttempts++;
                    try{
                      const child=node.contentDocument;
                      if(!child)state.scan.frameInaccessible++;
                      else if(!child.body)state.scan.frameNotReady++;
                      else if(node.isConnected===false)state.scan.frameChanged++;
                      else if(!state.documents.has(child)){
                        state.documents.add(child);state.scan.frameDocuments++;
                        state.walkers.push({walker:child.createTreeWalker(child.body,mask),doc:child,frame:node,parent:state.context,depth:state.context.depth+1});
                      }
                    }catch{state.scan.frameInaccessible++;}
                  }
                }
                let text=element?(node.tagName==='TEXTAREA'&&node.readOnly?node.value:null):node.data;
                if(element&&node.tagName==='BR')text='\n';
                // Grouping elements are not source characters. Preserve the code's own
                // literal newlines instead of adding one for every nested DIV/P/LI.
                const parent=element?node:(node.parentElement||node.getRootNode?.().host);
                // A textarea's current value is authoritative; its child text is only the default value.
                if(!element&&parent?.tagName==='TEXTAREA')text=null;
                const carrier=parent?.tagName==='SCRIPT'&&parent.type==='application/json'&&typeof text==='string';
                if(carrier)text=dataCarrier(text);
                // A nested code body is an independent artifact; its viewer's toolbar is not source.
                // Plain PRE viewers remain a fallback, and retain the existing collapsed visibility boundary.
                const preRoot=parent&&closest(parent,'pre');
                const artifactRoot=parent&&closest(parent,codeBodySelector+',pre');
                const viewerChrome=artifactRoot?.tagName==='PRE'&&hasCodeBody(artifactRoot);
                const hidden=parent&&closest(parent,'[hidden]');
                // aria-hidden controls accessibility exposure, not visual rendering.
                // Read-only code viewers can use textbox roles and hide their rendered lines from AT.
                let eligible=typeof text==='string'&&parent&&(carrier||(!viewerChrome&&!closest(parent,'script,style,noscript,input,button,[role="button"]')&&(!hidden||collapsedCode(parent,preRoot||artifactRoot))));
                if(eligible&&hidden&&!carrier)state.scan.collapsedCodeTextNodes++;
                if(eligible&&!carrier) {
                  const editor=closest(parent,'textarea,[role="textbox"],[contenteditable]:not([contenteditable="false"])');
                  if(editor&&editor.readOnly!==true&&editor.getAttribute('aria-readonly')!=='true'&&editor.getAttribute('contenteditable')!=='false')state.scan.editable++;
                  eligible=!editor||editor.readOnly===true||editor.getAttribute('aria-readonly')==='true'
                    ||editor.getAttribute('contenteditable')==='false';
                }
                if(element&&typeof node.getAttribute==='function'&&!closest(node,'script,style,noscript,[hidden],textarea,[contenteditable]:not([contenteditable="false"])')){
                  const href=node.getAttribute('href');
                  if(href)link(node,href,node.getAttribute('download')||'',node.textContent||'',node.hasAttribute('download'));
                }
                if(eligible&&!hidden&&!element&&!carrier&&text.length<=32768){
                  for(const match of text.matchAll(/https?:\/\/[^\s<>"'\])]+/gi))link(node,match[0]);
                }
                if(typeof text==='string'&&!carrier){
                  if(artifactRoot&&!eligible)state.scan.artifactExcluded++;
                  collectArtifact(eligible?artifactRoot:null,text,state.baseline.get(node)!==text);
                }
                if(typeof text==='string'&&!eligible)state.scan.excluded++;
                if(eligible) {
                  state.scan.eligible++;
                  if(baseline)state.baseline.set(node,text);
                  else if(state.baseline.get(node)!==text) {
                    state.scan.changed++;
                    // Collapsed text is admitted only through its own semantic code container.
                    if((!hidden||carrier)&&(!artifactRoot||carrier)){
                    if(state.collecting||text.includes(begin)){state.candidateNodes++;if(/^\s*\d{1,8}\s*$/.test(text))state.numericNodes++;}
                    state.buffer+=text;
                    if(!state.collecting) {
                      const a=state.buffer.indexOf(begin);
                      if(a<0)state.buffer=state.buffer.slice(-(begin.length-1));
                      else {state.buffer=state.buffer.slice(a);state.collecting=true;}
                    }
                    if(state.collecting&&(state.tail+text).includes(end)) {
                      let offset=0;
                      while(offset<state.buffer.length) {
                        const a=state.buffer.indexOf(begin,offset);if(a<0)break;
                        const b=state.buffer.indexOf(end,a+begin.length);if(b<0)break;
                        const nested=state.buffer.indexOf(begin,a+begin.length);
                        if(nested>=0&&nested<b){offset=nested;continue;}
                        offset=b+end.length;
                        if(b-a-begin.length>2097154){state.passOversize=true;continue;}
                        if(!markerLine(state.buffer,begin,a)||!markerLine(state.buffer,end,b))continue;
                        state.scan.complete++;
                        let patch=state.buffer.slice(a+begin.length,b).replace(/^\r?\n/,'');
                        if(prompt.includes(state.buffer.slice(a,offset).replace(/\s+/g,''))){state.scan.prompt++;continue;}
                        if(patch.length>2097152){state.passOversize=true;continue;}
                        if(!addCandidate(patch))return report('oversize');
                      }
                      state.buffer=state.buffer.slice(offset);state.collecting=state.buffer.includes(begin);
                    }
                    if(state.collecting&&state.buffer.length>2097152){state.passOversize=true;state.buffer=state.buffer.slice(-(end.length+begin.length));state.collecting=false;}
                    state.tail=(state.tail+text).slice(-(end.length-1));
                    }
                  }
                }
                if(++nodes>=2500||performance.now()-start>=8) {
                  if(baseline){state.scan[nodes>=2500?'snapshotNodeYields':'snapshotTimeYields']++;return report('scanning',{baselinePartial:true});}
                  return report('scanning');
                }
              }
              finishArtifact();
              if(baseline)state.baselining=false;
              state.walkers=null;state.buffer='';state.tail='';
              if(!baseline&&(state.linkOverflow||state.candidateOverflow))return report('oversize');
              state.candidates=state.candidates.filter(json=>contextLive(state.candidateContexts.get(json)));
              if(!baseline&&state.candidates.length)return report('candidate',{patch:config.nativeTransfer?undefined:state.candidates[0],patches:state.candidates});
              if(!baseline&&state.passOversize)return report('oversize');
              if(!baseline&&(state.collecting||state.passIncomplete||state.scan.artifactIncomplete))return report('partial');
              if(!baseline&&state.scan.prose)return report('prose');
              return report('waiting');
            }
            """;
    }
}
