// Rows are latest-first. These queries never mutate history or its snapshots.
export function redoRow(rows) {
  if(rows.some(row=>['applying','undoing'].includes(row.record.undo.state)))return null;
  const interrupted=rows.find(row=>row.record.undo.state==='redoing');
  if(interrupted)return interrupted;
  const next=rows.filter(row=>row.record.undo.state==='undone').sort((a,b)=>
    (b.record.undo.undoneAt||'').localeCompare(a.record.undo.undoneAt||'')||b.name.localeCompare(a.name))[0];
  if(!next||rows.some(row=>row.record.undo.state==='applied'&&
    (row.record.undo.capturedAt>next.record.undo.capturedAt||
      row.record.undo.capturedAt===next.record.undo.capturedAt&&row.name>next.name)))return null;
  return next;
}

export function historyRangeNames(rows,direction,target) {
  if(direction==='undo') {
    const eligible=rows.filter(row=>row.record.undo.state!=='undone');
    const index=eligible.findIndex(row=>row.name===target);
    if(index<0)return Object.freeze([]);
    const range=eligible.slice(0,index+1);
    if(range.length>1&&range.some(row=>row.record.undo.state!=='applied'))return Object.freeze([]);
    return Object.freeze(range.map(row=>row.name));
  }
  if(direction!=='redo')throw new TypeError('Unknown history direction.');
  const first=redoRow(rows);
  if(!first)return Object.freeze([]);
  if(first.record.undo.state==='redoing')return Object.freeze(first.name===target?[first.name]:[]);
  const ordered=rows.filter(row=>row.record.undo.state==='undone').sort((a,b)=>
    (b.record.undo.undoneAt||'').localeCompare(a.record.undo.undoneAt||'')||b.name.localeCompare(a.name));
  let latestApplied=rows.find(row=>row.record.undo.state==='applied');
  const names=[];
  for(const row of ordered) {
    if(latestApplied&&(latestApplied.record.undo.capturedAt>row.record.undo.capturedAt||
      latestApplied.record.undo.capturedAt===row.record.undo.capturedAt&&latestApplied.name>row.name))return Object.freeze([]);
    names.push(row.name);
    if(row.name===target)return Object.freeze(names);
    latestApplied=row;
  }
  return Object.freeze([]);
}
