// Retired HTML UI: source retained for audit/legacy fixtures; not bundled by build.mjs.
const date=value=>value?new Date(value).toLocaleString(undefined,{dateStyle:'medium',timeStyle:'short'}):'Unavailable';
const bytes=value=>Number.isFinite(value)?(value<1024?value+' B':value<1048576?(value/1024).toFixed(1)+' KiB':(value/1048576).toFixed(2)+' MiB'):'Unavailable';

export class ProjectMenu {
  constructor(list,choose,report) {
    this.list=list;this.choose=choose;this.report=report;this.projects=[];this.loaded=new Set();this.version=0;
    this.button=document.getElementById('loadProjectBtn');this.menu=document.getElementById('projectMenu');
    this.search=document.getElementById('projectSearch');this.items=document.getElementById('projectMenuList');
    this.button.onclick=()=>this.menu.hidden?this.open():this.close(true);
    this.search.oninput=()=>this.render();
    document.addEventListener('pointerdown',event=>{if(!this.menu.hidden&&!this.menu.contains(event.target)&&!this.button.contains(event.target))this.close();});
    document.addEventListener('keydown',event=>{
      if(this.menu.hidden)return;
      if(event.key==='Escape'){event.preventDefault();event.stopPropagation();this.close(true);}
      if(['ArrowDown','ArrowUp','Home','End'].includes(event.key)){
        const rows=[...this.items.querySelectorAll('button:not(:disabled)')];if(!rows.length)return;
        event.preventDefault();const index=rows.indexOf(document.activeElement);
        const next=event.key==='Home'?0:event.key==='End'?rows.length-1:event.key==='ArrowDown'?(index+1)%rows.length:(index-1+rows.length)%rows.length;
        rows[next].focus();
      }
    });
    window.addEventListener('resize',()=>this.position());
  }
  setLoaded(names){const values=names.map(name=>name.toLowerCase()).sort(),key=JSON.stringify(values);if(key===this.loadedKey)return;this.loadedKey=key;this.loaded=new Set(values);if(!this.menu.hidden)this.render();}
  position(){if(this.menu.hidden)return;const rect=this.button.getBoundingClientRect();this.menu.style.left=Math.max(12,Math.min(rect.left,innerWidth-this.menu.offsetWidth-12))+'px';this.menu.style.top=(rect.bottom+8)+'px';this.menu.style.maxHeight=Math.max(100,innerHeight-rect.bottom-20)+'px';}
  async open(){
    const version=++this.version;this.menu.hidden=false;this.button.setAttribute('aria-expanded','true');this.search.value='';
    this.items.replaceChildren();const loading=document.createElement('p');loading.className='project-menu-loading';loading.textContent='Loading projects…';this.items.append(loading);
    this.position();this.search.focus();
    try{const projects=await this.list();if(version!==this.version)return;this.projects=[...projects].sort((a,b)=>a.name.localeCompare(b.name,undefined,{sensitivity:'base',numeric:true}));this.render();this.position();}
    catch(error){if(version!==this.version)return;loading.textContent='Could not load projects. '+error.message;}
  }
  close(focus=false){this.version++;this.menu.hidden=true;this.button.setAttribute('aria-expanded','false');if(focus)this.button.focus();}
  render(){
    this.items.replaceChildren();const query=this.search.value.trim().toLowerCase();
    for(const project of this.projects.filter(item=>item.name.toLowerCase().includes(query))){
      const button=document.createElement('button');button.type='button';button.className='project-menu-item';button.disabled=this.loaded.has(project.name.toLowerCase());
      const heading=document.createElement('span');heading.className='project-menu-name';heading.textContent=project.name;
      if(button.disabled){const badge=document.createElement('small');badge.textContent='Open';heading.append(badge);}
      const details=document.createElement('span');details.className='project-menu-details';
      for(const [label,value]of [['Modified',date(project.modifiedAt)],['Created',date(project.createdAt)],['Game size',bytes(project.size)]]){
        const item=document.createElement('span'),title=document.createElement('small');title.textContent=label;item.append(title,document.createTextNode(value));details.append(item);
      }
      button.append(heading,details);button.onclick=async()=>{this.close();try{await this.choose(project.name);}catch(error){this.report(error.message);}};this.items.append(button);
    }
    if(!this.items.childElementCount){const empty=document.createElement('p');empty.className='project-menu-loading';empty.textContent=query?'No matching projects.':'No projects yet. Create a new game to get started.';this.items.append(empty);}
  }
}
