namespace GameStudio.App
{
    /// <summary>Locates the intended editable field using standard page semantics before Studio posts a message.</summary>
    internal static class ComposerFocusScript
    {
        // Standard editing semantics only; no provider IDs, custom tags or placeholder conventions.
        public const string FocusComposer = """
            async (options) => {
              const diagnostic={mode:options.mode,selection:'none',candidates:0,scannedNodes:0,yields:0,pointsTested:0,blockedTags:{},pointerFiltering:options.requireUsableCandidates===true,rejectedCandidates:{}};
              const fail=reason=>({found:false,diagnostic:{...diagnostic,reason}});
              const active=root=>{
                let value=root.activeElement;
                while(value?.shadowRoot?.activeElement)value=value.shadowRoot.activeElement;
                return value;
              };
              const editable=e=>e&&(e.isContentEditable||e.tagName==='TEXTAREA'||(e.tagName==='INPUT'&&['text','search','url','tel',''].includes(e.type)))
                &&e.isConnected!==false&&!e.disabled&&!e.readOnly&&e.getAttribute('aria-disabled')!=='true'
                &&e.getAttribute('aria-readonly')!=='true'&&e.getClientRects().length>0;
              const outer=e=>{
                if(!editable(e))return null;
                while(e.parentElement?.isContentEditable)e=e.parentElement;
                return e;
              };
              const exposedPoint=async editor=>{
                const rect=editor.getBoundingClientRect(),width=window.innerWidth,height=window.innerHeight;
                const left=Math.max(0,rect.left),right=Math.min(width,rect.right),top=Math.max(0,rect.top),bottom=Math.min(height,rect.bottom);
                if(right<=left||bottom<=top)return {reason:'editor-outside-viewport'};
                const usable=(x,y)=>{
                  diagnostic.pointsTested++;
                  let hit=document.elementFromPoint(x,y);
                  while(hit?.shadowRoot){const inner=hit.shadowRoot.elementFromPoint(x,y);if(!inner||inner===hit)break;hit=inner;}
                  if(hit&&(hit===editor||editor.contains(hit))){
                    let blocked=false;
                    for(let node=hit;node&&node!==editor;node=node.parentElement)
                      if(node.matches('button,a,input,select,[role="button"],[contenteditable="false"]')){blocked=true;break;}
                    if(!blocked)return true;
                  }
                  const tag=hit?.tagName||'none';diagnostic.blockedTags[tag]=(diagnostic.blockedTags[tag]||0)+1;
                  return false;
                };
                const result=(x,y)=>({x,y,width,height});
                const x=(left+right)/2,y=(top+bottom)/2;
                if(usable(x,y))return result(x,y);
                // Search the visible rectangle at <=16px intervals; yield, never discard unfinished work.
                const columns=Math.max(1,Math.ceil((right-left)/16)),rows=Math.max(1,Math.ceil((bottom-top)/16));
                let slice=performance.now(),points=0;
                for(let row=0;row<rows;row++)for(let column=0;column<columns;column++){
                  if(!editable(editor))return {reason:'editor-detached-or-disabled'};
                  const px=left+(column+0.5)*(right-left)/columns,py=top+(row+0.5)*(bottom-top)/rows;
                  if(usable(px,py)){
                    return result(px,py);
                  }
                  if(++points>=128||performance.now()-slice>=6){
                    await new Promise(resolve=>setTimeout(resolve,0));
                    diagnostic.yields++;points=0;slice=performance.now();
                  }
                }
                return {reason:'no-exposed-drop-point-on-16px-grid'};
              };
              let editor=outer(active(document));
              if(editor)diagnostic.selection='focused';
              if(!editor&&options.mode!=='focused') {
                let hit=Number.isFinite(options.x)&&Number.isFinite(options.y)?document.elementFromPoint(options.x,options.y):null;
                while(hit?.shadowRoot){const inner=hit.shadowRoot.elementFromPoint(options.x,options.y);if(!inner||inner===hit)break;hit=inner;}
                for(let e=hit;e&&!editor;e=e.parentElement)editor=outer(e);
                if(editor)diagnostic.selection='pointed';
                if(!editor) {
                  const scope=hit?.closest('form')||document;
                  const candidates=new Set();
                  const walkers=[document.createTreeWalker(scope,1)];
                  let slice=performance.now(),nodes=0;
                  while(walkers.length){
                    const e=walkers[walkers.length-1].nextNode();
                    if(!e){walkers.pop();continue;}
                    diagnostic.scannedNodes++;
                    if(e.shadowRoot)walkers.push(document.createTreeWalker(e.shadowRoot,1));
                    if(e.tagName==='TEXTAREA'||e.tagName==='INPUT'||e.getAttribute('contenteditable')!==null){
                      const candidate=outer(e);if(candidate)candidates.add(candidate);
                    }
                    if(++nodes>=400||performance.now()-slice>=6){
                      await new Promise(resolve=>setTimeout(resolve,0));
                      diagnostic.yields++;
                      nodes=0;slice=performance.now();
                    }
                  }
                  diagnostic.unfilteredCandidates=candidates.size;
                  for(const candidate of candidates){
                    if(!editable(candidate)){candidates.delete(candidate);continue;}
                    if(options.requireUsableCandidates){
                      const point=await exposedPoint(candidate);
                      if(point.reason){
                        candidates.delete(candidate);
                        diagnostic.rejectedCandidates[point.reason]=(diagnostic.rejectedCandidates[point.reason]||0)+1;
                      }
                    }
                  }
                  const focused=outer(active(document));
                  diagnostic.candidates=candidates.size;
                  if(focused){editor=focused;diagnostic.selection='focused-after-scan';}
                  else if(candidates.size===1){editor=[...candidates][0];diagnostic.selection='unique';}
                  else {
                    // Prefer an unambiguous multiline composer over unrelated single-line fields.
                    // A rich editor must declare multiline semantics; its size is not evidence.
                    const multiline=[...candidates].filter(candidate=>candidate.tagName==='TEXTAREA'
                      ||candidate.isContentEditable&&candidate.getAttribute('aria-multiline')==='true');
                    if(multiline.length===1){editor=multiline[0];diagnostic.selection='unique-multiline';}
                  }
                }
              }
              if(!editor)return fail(diagnostic.candidates>1?'ambiguous-editors':diagnostic.unfilteredCandidates>0&&options.requireUsableCandidates?'no-exposed-editor-candidate':'no-editable-field');
              diagnostic.editorTag=editor.tagName;
              const hasText=!!(editor.value??editor.textContent??'').trim();
              editor.focus();
              if(editor.tagName==='TEXTAREA'||editor.tagName==='INPUT')editor.setSelectionRange(options.mode==='replace'?0:editor.value.length,editor.value.length);
              else {
                const range=document.createRange();range.selectNodeContents(editor);if(options.mode!=='replace')range.collapse(false);
                const selection=editor.getRootNode().getSelection?.()||window.getSelection();
                selection.removeAllRanges();selection.addRange(range);
              }
              const focused=active(document);
              if(options.mode==='locate') {
                editor.scrollIntoView({block:'nearest',inline:'nearest'});
                const rect=editor.getBoundingClientRect(),width=window.innerWidth,height=window.innerHeight;
                const left=Math.max(0,rect.left),right=Math.min(width,rect.right),top=Math.max(0,rect.top),bottom=Math.min(height,rect.bottom);
                if(right<=left||bottom<=top)return fail('editor-outside-viewport');
                if(focused!==editor&&!editor.contains(focused))return fail('editor-focus-refused');
                diagnostic.visibleWidth=Math.round(right-left);diagnostic.visibleHeight=Math.round(bottom-top);
                const point=await exposedPoint(editor);
                if(point.reason)return fail(point.reason);
                if(outer(active(document))!==editor)return fail('editor-focus-lost-during-search');
                return {found:true,xFraction:point.x/point.width,yFraction:point.y/point.height,diagnostic:{...diagnostic,reason:'usable-drop-point'}};
              }
              return {found:focused===editor||editor.contains(focused),hasText};
            }
            """;
    }
}
