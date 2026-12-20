namespace GameStudio.App
{
    // Structural attachment lookup: no provider names, custom tags or CSS class contracts.
    internal static class ResourceAttachmentScript
    {
        public const string Script = """
            async config=>{
              const key='__gameStudioAttachment:'+config.id;
              const begin='GAMESTUDIO_RESOURCE_BEGIN:'+config.id,end='GAMESTUDIO_RESOURCE_END:'+config.id;
              const excluded=node=>!!node.closest('[data-message-author-role="user"],[data-role="user"],textarea,[contenteditable="true"]');
              const live=node=>node?.isConnected&&!excluded(node)&&!node.closest('[hidden],[inert],[aria-hidden="true"]');
              const usable=node=>{
                if(!live(node)||node.disabled||node.getAttribute('aria-disabled')==='true')return false;
                const style=getComputedStyle(node),box=node.getBoundingClientRect();
                return style.display!=='none'&&style.visibility!=='hidden'&&style.opacity!=='0'&&box.width>0&&box.height>0;
              };
              const completed=node=>{
                const text=node.textContent||'';
                return live(node)&&text.includes(begin)&&text.includes(end);
              };
              const download=button=>usable(button)&&(button.hasAttribute('download')||
                /^download(?:\s|:|$)/i.test(button.getAttribute('aria-label')||button.getAttribute('title')||button.textContent.trim()));
              const named=node=>[node.getAttribute('title'),node.getAttribute('download'),node.getAttribute('data-filename')].includes(config.filename)||
                (node.children.length===0&&node.textContent.trim()===config.filename);
              if(config.mode==='stop'){delete window[key];return {ok:true};}
              if(config.mode==='click'){
                const selected=window[key];delete window[key];
                if(!selected||selected.filename!==config.filename||!completed(selected.response)||!download(selected.button)||!selected.response.contains(selected.button)||!live(selected.label)||!named(selected.label))
                  return {ok:false,error:'The chat attachment changed before its download could start. Retry this delivery.'};
                selected.button.click();return {ok:true};
              }
              const matches=new Map(),walker=document.createTreeWalker(document.body,NodeFilter.SHOW_ELEMENT);
              let node,count=0;
              // Yield, never truncate: old responses and large pages must be fully inspected.
              while(node=walker.nextNode()){
                if(++count%128===0)await new Promise(resolve=>setTimeout(resolve,0));
                if(!live(node)||!named(node))continue;
                let response=node.parentElement;
                while(response&&response!==document.body&&!completed(response))response=response.parentElement;
                if(!response||response===document.body)continue;
                let card=node.matches('a[download]')?node:node.parentElement;
                while(card&&response.contains(card)){
                  const buttons=[...(card.matches('a[download]')?[card]:[]),...card.querySelectorAll('button,[role="button"],a[download]')].filter(download);
                  if(buttons.length){
                    if(buttons.length===1)matches.set(buttons[0],{button:buttons[0],response,label:node,filename:config.filename});
                    break;
                  }
                  if(card===response)break;
                  card=card.parentElement;
                }
              }
              if(matches.size!==1)return {ok:false,error:matches.size>1
                ?'More than one matching chat attachment was found. Ask for a uniquely named file and retry.'
                :'Studio could not find a unique download control for this named attachment in the completed response. Keep the attachment visible and retry, or ask for a direct download link.'};
              window[key]=matches.values().next().value;
              return {ok:true};
            }
            """;
    }
}
