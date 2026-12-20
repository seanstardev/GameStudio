// Retired HTML UI: source retained for audit/legacy fixtures; not bundled by build.mjs.
import {historyRangeNames} from './history-range.js';
export class StudioPanel {
  constructor() {
    this.list = document.getElementById('diffHistoryList');
    this.details = document.getElementById('diffDetails');
    this.selected = null;
    this.detailsOpen = false;
    this.detailName = null;
    this.signature = '';
    this.rows = [];
    this.appliedNames = new Set();
    const aside = document.getElementById('studioPane');
    aside.addEventListener('keydown', event => event.stopPropagation());
    aside.addEventListener('keyup', event => event.stopPropagation());
    this.details.addEventListener('keydown', event => { if (event.key === 'Escape') { event.preventDefault(); this.showList(); } });
    this.list.addEventListener('keydown', event => {
      if(!event.target.closest('.diff-row'))return;
      const index = this.rows.findIndex(row => row.name === this.selected);
      let next = index;
      if (event.key === 'ArrowDown') next = Math.min(this.rows.length - 1, index + 1);
      else if (event.key === 'ArrowUp') next = Math.max(0, index - 1);
      else if (event.key === 'Home') next = 0;
      else if (event.key === 'End') next = this.rows.length - 1;
      else return;
      event.preventDefault();
      if (this.rows[next]) this.select(this.rows[next].name, true, true);
    });
    this.splitter('workspaceDivider', 'workspace', 'x', '--game-share', 'gamestudio-game-share', 35, 78, 65);
    this.tabs={history:document.getElementById('studioHistoryTab'),logs:document.getElementById('studioLogsTab')};
    this.panes={history:document.getElementById('historyPane'),logs:document.getElementById('logsPane')};
    for(const [name,button] of Object.entries(this.tabs)) {
      button.addEventListener('click',()=>this.showTab(name));
      button.addEventListener('keydown',event=>{
        if(!['ArrowLeft','ArrowRight','Home','End'].includes(event.key))return;
        event.preventDefault();
        const names=Object.keys(this.tabs),index=names.indexOf(name);
        const next=event.key==='Home'?names[0]:event.key==='End'?names.at(-1):names[(index+(event.key==='ArrowRight'?1:-1)+names.length)%names.length];
        this.showTab(next);this.tabs[next].focus();
      });
    }
    this.workspace=document.getElementById('workspace');
    this.rail=document.getElementById('studioRail');
    this.railButtons={history:document.getElementById('railHistory'),logs:document.getElementById('railLogs')};
    this.collapseButton=document.getElementById('collapseStudio');
    this.expandButton=document.getElementById('expandStudio');
    this.collapseButton.addEventListener('click',()=>{this.setCollapsed(true);this.expandButton.focus();});
    this.expandButton.addEventListener('click',()=>{this.setCollapsed(false);this.showTab(this.activeTab);this.tabs[this.activeTab].focus();});
    for(const [name,button]of Object.entries(this.railButtons)){
      button.addEventListener('click',()=>{this.setCollapsed(false);this.showTab(name);this.tabs[name].focus();});
      button.addEventListener('keydown',event=>{
        if(!['ArrowUp','ArrowDown','Home','End'].includes(event.key))return;
        event.preventDefault();
        const names=Object.keys(this.railButtons),index=names.indexOf(name);
        const next=event.key==='Home'?names[0]:event.key==='End'?names.at(-1):names[(index+(event.key==='ArrowDown'?1:-1)+names.length)%names.length];
        this.railButtons[next].focus();
      });
    }
    this.preferredCollapsed=true;this.compactExpanded=false;
    this.layoutObserver=new ResizeObserver(()=>this.updateCompactLayout());
    this.layoutObserver.observe(this.workspace);
    this.updateCompactLayout();
    this.showTab('history');
  }

  setCollapsed(collapsed,remember=true) {
    if(remember){this.preferredCollapsed=collapsed;this.compactExpanded=!collapsed;}
    collapsed=this.preferredCollapsed||(this.compact&&!this.compactExpanded);
    this.collapsed=collapsed;
    this.workspace.classList.toggle('studio-collapsed',collapsed);
    this.rail.hidden=!collapsed;
    this.collapseButton.setAttribute('aria-expanded',String(!collapsed));
    this.expandButton.setAttribute('aria-expanded',String(!collapsed));
    for(const pane of Object.values(this.panes))pane.inert=collapsed;
    const divider=document.getElementById('workspaceDivider');
    divider.hidden=collapsed;
  }

  updateCompactLayout(){
    const compact=this.workspace.getBoundingClientRect().width<760;
    if(this.compact!==compact)this.compactExpanded=false;
    this.compact=compact;this.setCollapsed(this.preferredCollapsed,false);
  }

  showTab(name) {
    if(!Object.hasOwn(this.tabs,name))throw new Error('Unknown studio tab.');
    for(const [key,button] of Object.entries(this.tabs)) {
      const selected=key===name;
      button.setAttribute('aria-selected',String(selected));button.tabIndex=selected?0:-1;
      this.panes[key].hidden=!selected;
    }
    this.activeTab=name;
    for(const [key,button]of Object.entries(this.railButtons))button.setAttribute('aria-pressed',String(key===name));
  }

  renderHistory(rows) {
    const signature = JSON.stringify(rows.map(({name, record}) => [name,record.summary,record.createdAt,record.undo.state,record.undo.capturedAt,record.undo.undoneAt,record.undo.redoneAt,record.historyKind,record.operations]));
    if (signature === this.signature) return;
    const applied=rows.find(row=>row.record.undo.state==='applied'&&!this.appliedNames.has(row.name));
    this.appliedNames=new Set(rows.filter(row=>row.record.undo.state==='applied').map(row=>row.name));
    if(applied) {
      this.showTab('history');this.detailsOpen=false;this.list.hidden=false;this.details.hidden=true;this.selected=applied.name;
    }
    this.signature = signature;
    this.rows = rows;
    if (!rows.some(row => row.name === this.selected)) this.selected = rows[0]?.name || null;
    this.list.replaceChildren();
    if (!rows.length) {
      const empty = document.createElement('p');
      empty.className = 'p-3 text-xs text-slate-500';
      empty.textContent = 'No diff history yet.';
      this.list.append(empty);
    }
    for (const {name,record} of rows) {
      const button = document.createElement('button');
      button.type = 'button';
      const item=document.createElement('div');item.className='diff-history-item';item.setAttribute('role','listitem');
      button.dataset.name = name;
      button.className = 'diff-row';
      const meta = document.createElement('span');
      meta.className = 'diff-meta';
      meta.textContent = `${new Date(record.createdAt || record.undo.capturedAt).toLocaleString('en-GB')} · ${record.undo.state}`;
      const summary = document.createElement('span');
      summary.className = 'diff-summary';
      summary.textContent = (record.summary || record.diffId).replace(/\s+/g,' ');
      button.title = summary.textContent;
      const pill=document.createElement('span');pill.className='history-kind';
      const kind=['editor','data'].includes(record.historyKind)?record.historyKind:'regular';pill.dataset.kind=kind;pill.textContent=kind[0].toUpperCase()+kind.slice(1);
      meta.append(' ',pill);button.append(meta, summary);
      button.addEventListener('click', () => this.select(name,false,true));
      const info=document.createElement('button');info.type='button';info.className='diff-info';
      info.setAttribute('aria-label','Information: '+summary.textContent);info.title='View change information';
      const svg=document.createElementNS('http://www.w3.org/2000/svg','svg');
      svg.setAttribute('viewBox','0 0 24 24');svg.setAttribute('aria-hidden','true');
      const stroke=document.createElementNS(svg.namespaceURI,'path');stroke.setAttribute('d','M12 11v6m0-10v1');
      svg.append(stroke);info.append(svg);info.dataset.name=name;
      info.addEventListener('click',()=>this.openDetails(name));
      item.append(button,info);this.list.append(item);
    }
    this.select(this.selected);
    if(this.detailsOpen)this.renderDetails();
  }

  range(direction,fallback) {
    const selected=this.rows.find(row=>row.name===this.selected);
    const selectedDirection=selected&&['undone','redoing'].includes(selected.record.undo.state)?'redo':'undo';
    return historyRangeNames(this.rows,direction,selected&&selectedDirection===direction?selected.name:fallback);
  }

  select(name, focus = false, userInitiated = false) {
    this.selected = name;
    const row=this.rows.find(row=>row.name===name);
    const direction=row&&['undone','redoing'].includes(row.record.undo.state)?'redo':'undo';
    const names=new Set(historyRangeNames(this.rows,direction,name));
    for (const button of this.list.querySelectorAll('.diff-row')) {
      const anchor = button.dataset.name === name;
      button.setAttribute('aria-pressed',String(names.has(button.dataset.name)||anchor));
      button.classList.toggle('range-anchor',anchor);
      button.dataset.direction=direction;
      button.tabIndex = anchor ? 0 : -1;
      if (anchor && focus) button.focus();
    }
    this.list.dispatchEvent(new CustomEvent('historySelectionChangedEvt',{detail:{userInitiated}}));
  }

  openDetails(name) {
    this.detailName=name;
    this.detailsOpen = true;
    this.renderDetails();
    this.list.hidden = true;
    this.details.hidden = false;
    this.details.querySelector('button').focus();
  }

  showList() {
    const inspected=this.detailName;
    this.detailsOpen = false;
    this.details.hidden = true;
    this.list.hidden = false;
    this.select(this.selected);
    const button=[...this.list.querySelectorAll('.diff-info')].find(button=>button.dataset.name===inspected)
      ||[...this.list.querySelectorAll('.diff-row')].find(button=>button.dataset.name===this.selected);
    button?.focus();
  }

  renderDetails() {
    this.details.replaceChildren();
    const back = document.createElement('button');
    back.type = 'button'; back.className = 'diff-back';
    const arrow=document.createElementNS('http://www.w3.org/2000/svg','svg'),stroke=document.createElementNS('http://www.w3.org/2000/svg','path');
    arrow.setAttribute('viewBox','0 0 24 24');arrow.setAttribute('width','17');arrow.setAttribute('height','17');arrow.setAttribute('aria-hidden','true');arrow.setAttribute('fill','none');arrow.setAttribute('stroke','currentColor');arrow.setAttribute('stroke-width','1.8');arrow.setAttribute('stroke-linecap','round');arrow.setAttribute('stroke-linejoin','round');stroke.setAttribute('d','M20 12 L4 12 M10 6 L4 12 L10 18');arrow.append(stroke);back.append(arrow,document.createTextNode('Back to history'));
    back.addEventListener('click', () => this.showList());
    this.details.append(back);
    const row = this.rows.find(row => row.name === this.detailName);
    if (!row) { this.showList(); return; }
    const heading = document.createElement('p');
    heading.className = 'text-xs font-semibold text-slate-200 mb-2';
    heading.textContent = row.record.summary || row.record.diffId;
    const list = document.createElement('ul');
    list.className = 'space-y-2 text-xs';
    for (const op of row.record.operations) {
      const item = document.createElement('li');
      const path = document.createElement('div');
      path.className = 'font-mono text-sky-300 break-all';
      path.textContent = `${op.op.toUpperCase()}  ${op.path}`;
      const description = document.createElement('div');
      description.className = 'text-slate-400';
      description.textContent = op.description || ({add:'Add file',modify:'Update file contents',patch:'Edit matching text',delete:'Delete file',mkdir:'Create folder',rmdir:'Delete folder and its contents'}[op.op]);
      item.append(path, description);
      list.append(item);
    }
    const pill=document.createElement('span');pill.className='history-kind';
    const kind=['editor','data'].includes(row.record.historyKind)?row.record.historyKind:'regular';pill.dataset.kind=kind;pill.textContent=kind[0].toUpperCase()+kind.slice(1);
    heading.append(' ',pill);this.details.append(heading,list);
  }

  splitter(id, containerId, axis, variable, storageKey, min, max, initial) {
    const divider = document.getElementById(id);
    const container = document.getElementById(containerId);
    let share = initial;
    try { const saved = localStorage.getItem(storageKey); if (saved !== null && Number.isFinite(Number(saved))) share = Number(saved); } catch (_) {}
    const set = (value, persist = false) => {
      const bounds = container.getBoundingClientRect();
      const extent = axis === 'x' ? bounds.width : bounds.height;
      const low = extent > 0 ? Math.max(min, (axis === 'x' ? 250 : 280) / extent * 100) : min;
      const high = extent > 0 ? Math.min(max, 100 - (axis === 'x' ? 300 : 110) / extent * 100) : max;
      share = Math.max(Math.min(low, high), Math.min(high, value));
      container.style.setProperty(variable, `${share}%`);
      divider.setAttribute('aria-valuenow', String(Math.round(share)));
      if (persist) { try { localStorage.setItem(storageKey, String(share)); } catch (_) {} }
    };
    set(share);
    window.addEventListener('resize', () => set(share));
    let pointer = null;
    divider.addEventListener('pointerdown', event => {
      if (event.button !== 0 || this.collapsed) return;
      event.preventDefault(); pointer = event.pointerId;
      divider.setPointerCapture(pointer);
      divider.classList.add('dragging');
    });
    divider.addEventListener('pointermove', event => {
      if (event.pointerId !== pointer) return;
      const bounds = container.getBoundingClientRect();
      const extent = axis === 'x' ? bounds.width : bounds.height;
      if (extent > 0) set(((axis === 'x' ? event.clientX - bounds.left : event.clientY - bounds.top) / extent) * 100);
    });
    const finish = event => {
      if (event.pointerId !== pointer) return;
      pointer = null; divider.classList.remove('dragging');set(share,true);
    };
    divider.addEventListener('pointerup', finish);
    divider.addEventListener('pointercancel', finish);
    divider.addEventListener('lostpointercapture', finish);
    divider.addEventListener('keydown', event => {
      const decrease = axis === 'x' ? 'ArrowLeft' : 'ArrowUp';
      const increase = axis === 'x' ? 'ArrowRight' : 'ArrowDown';
      if (![decrease,increase,'Home','End'].includes(event.key)) return;
      event.preventDefault();event.stopPropagation();
      set(event.key === 'Home' ? min : event.key === 'End' ? max : share + (event.key === decrease ? -2 : 2),true);
    });
  }
}

