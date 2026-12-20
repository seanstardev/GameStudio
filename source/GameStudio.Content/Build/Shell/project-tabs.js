// Retired HTML UI: source retained for audit/legacy fixtures; not bundled by build.mjs.
const WAITING_ICON_PATH='M20 12a8 8 0 1 1-8-8';

export class ProjectTabs {
  constructor(native, onChange, rename, choose, report) {
    this.native=native;this.onChange=onChange;this.rename=rename;this.choose=choose;this.report=report;this.sessionId=null;this.rows=new Map();this.renameLocked=true;
    this.strip=document.getElementById('projectTabs');
    this.toolbar=this.strip.closest('.shell-toolbar');
    this.layoutObserver=new ResizeObserver(()=>this.updateDivider());
    this.layoutObserver.observe(this.strip);this.layoutObserver.observe(this.toolbar);
    this.strip.addEventListener('scroll',()=>this.updateDivider(),{passive:true});
    window.addEventListener('gamestudio-tabs',event=>this.render(event.detail));
  }
  render(state) {
    if(!state?.sessionId||!Array.isArray(state.tabs))return;
    this.sessionId=state.sessionId;this.strip.hidden=false;
    const ids=new Set(state.tabs.map(tab=>tab.id));
    for(const [id,row]of this.rows)if(!ids.has(id)){row.item.remove();this.rows.delete(id);}
    for(const tab of state.tabs){
      let row=this.rows.get(tab.id);
      if(!row){
        const item=document.createElement('div');item.className='project-tab';
        item.dataset.id=tab.id;
        const open=document.createElement('button');open.type='button';
        const name=document.createElement('span');name.className='project-tab-name';
        const attention=document.createElement('span');attention.className='project-tab-attention';attention.textContent='NEW';attention.setAttribute('aria-hidden','true');
        const spinner=document.createElement('span');spinner.className='project-tab-spinner';spinner.hidden=true;spinner.setAttribute('aria-hidden','true');
        spinner.innerHTML='<svg viewBox="0 0 24 24"><path d="'+WAITING_ICON_PATH+'"/></svg>';
        open.append(name,spinner,attention);
        const settings=document.createElement('button');settings.type='button';settings.className='project-tab-settings';
        settings.innerHTML='<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M19.47 10.14 L21.85 10.26 L21.85 13.74 L19.47 13.86 L18.60 15.97 L20.19 17.74 L17.74 20.19 L15.97 18.60 L13.86 19.47 L13.74 21.85 L10.26 21.85 L10.14 19.47 L8.03 18.60 L6.26 20.19 L3.81 17.74 L5.40 15.97 L4.53 13.86 L2.15 13.74 L2.15 10.26 L4.53 10.14 L5.40 8.03 L3.81 6.26 L6.26 3.81 L8.03 5.40 L10.14 4.53 L10.26 2.15 L13.74 2.15 L13.86 4.53 L15.97 5.40 L17.74 3.81 L20.19 6.26 L18.60 8.03 Z M15.3 12 A3.3 3.3 0 1 1 8.7 12 A3.3 3.3 0 1 1 15.3 12"/></svg>';
        const close=document.createElement('button');close.type='button';close.className='project-tab-close';
        close.innerHTML='<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M5 5 L19 19 M5 19 L19 5"/></svg>';
        item.append(open,settings,close);this.strip.append(item);row={item,open,label:name,spinner,settings,close,name:tab.name};this.rows.set(tab.id,row);
        open.onclick=()=>this.native?this.request('project-open',{name:row.name}):this.choose(row.name);
        settings.onclick=()=>this.native?this.request('project-configure',{id:tab.id}):this.rename();
        close.onclick=()=>this.request('project-close',{id:tab.id});
      }
      row.name=tab.name;row.label.textContent=tab.name;row.open.title=tab.name+(tab.unread?' · New activity updates':'');row.open.setAttribute('aria-label',row.open.title);row.close.setAttribute('aria-label','Close '+tab.name);
      row.settings.title='Game settings for '+tab.name;row.settings.setAttribute('aria-label','Project settings for '+tab.name);row.busy=!!tab.busy;
      row.settings.disabled=row.busy||(tab.id===state.sessionId&&this.renameLocked);row.close.hidden=!this.native;
      row.item.classList.toggle('selected',tab.id===state.sessionId);
      row.item.classList.toggle('unread',!!tab.unread);row.item.classList.toggle('working',!!tab.busy);
      row.spinner.hidden=!tab.busy;
      row.open.title=tab.name+(tab.busy?' · Active AI tasks':'')+(tab.unread?' · New activity updates':'');row.open.setAttribute('aria-label',row.open.title);
      row.open.setAttribute('aria-current',tab.id===state.sessionId?'page':'false');
    }
    this.onChange(state);
    requestAnimationFrame(()=>{
      if(state.reveal||this.lastSelected!==state.sessionId){this.lastSelected=state.sessionId;this.rows.get(state.sessionId)?.item.scrollIntoView({block:'nearest',inline:'nearest'});}
      this.updateDivider();
    });
  }
  updateDivider(){
    const rows=[...this.rows.values()].map(row=>row.item);
    const wrapped=rows.some(row=>row.offsetTop!==rows[0]?.offsetTop);
    const changed=this.strip.classList.contains('wrapped')!==wrapped;
    this.strip.classList.toggle('wrapped',wrapped);
    if(changed&&wrapped)this.rows.get(this.sessionId)?.item.scrollIntoView({block:'nearest',inline:'nearest'});
    const selected=this.rows.get(this.sessionId)?.item;
    const bar=this.toolbar.getBoundingClientRect(),strip=this.strip.getBoundingClientRect(),tab=selected?.getBoundingClientRect();
    const start=tab?Math.max(0,strip.left-bar.left,tab.left-bar.left+1):0;
    const end=tab?Math.min(bar.width,strip.right-bar.left,tab.right-bar.left-1):0;
    this.toolbar.style.setProperty('--tab-gap-start',Math.max(0,start)+'px');
    this.toolbar.style.setProperty('--tab-gap-end',Math.max(start,end,0)+'px');
  }
  setRenameLocked(locked){this.renameLocked=locked;const current=this.rows.get(this.sessionId);if(current)current.settings.disabled=current.busy||locked;}
  async request(action,options){
    try{const reply=await this.native.request(action,options);if(!reply?.ok)throw new Error(reply?.error?.message||'Project operation failed.');}
    catch(error){this.report(error.message);}
  }
}
