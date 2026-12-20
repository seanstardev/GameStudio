export const sourceContract = {
  "corpusIntroduction": "# Game Studio project source\n\nThis is a readable collection of embedded documents. Edit by document path and follow the selected patch format in the matching request instructions. Copy complete source lines faithfully and include enough context to identify the intended location; the selected patch instructions define matching rules.\nProject handbook: agents_docs/README.md. Read feature guidance when relevant.\nFile text is verbatim; headings and fences are packaging. The single LF immediately before a closing fence is a separator, not file content. The shared Game Studio reference follows the documents and includes optional extraction guidance.\n\n# File inventory\n\n",
  "sourceLayout": {
    "explicitIntroduction": "# Game Studio project source\n\nEditable documents use JSON arrays of source-line strings for Aider Explicit. Each element is one complete source line; empty strings are blank lines. Leading/trailing spaces and tabs are escaped visibly. Decode JSON once; do not copy packaging or terminator metadata into patches.\nProject handbook: agents_docs/README.md. Read its decoded text and relevant feature guidance. The shared reference appendix remains ordinary read-only text. Inventory counts describe original source, not encoded attachment size.\n\n# File inventory\n\n",
    "appendixLead": "\nShared Game Studio reference: read-only appendix after the documents.\n\n# Documents\n\n",
    "appendixHeading": "# Shared Game Studio reference (read-only, not a patch target)\n\n",
    "referenceHeader": "# Game Studio reference — read-only, not a patch target\n\n"
  }
};

export function explicitSourceSection(path,text){
 const json=value=>JSON.stringify(value).replace(/[\u007f-\u00a0\u1680\u2000-\u200a\u2028\u2029\u202f\u205f\u3000\ud800-\uf8ff\ufffe\uffff]/g,c=>'\\u'+c.charCodeAt(0).toString(16).toUpperCase().padStart(4,'0')).replace(/\\\\|\\u00[0-9a-f]{2}/g,m=>m.slice(0,2)+m.slice(2).toUpperCase());
 const quote=line=>{
  const first=line.match(/^[ \t]*/)[0].length,last=Math.max(first,line.length-line.match(/[ \t]*$/)[0].length);
  const middle=json(line.slice(first,last)).slice(1,-1);
  const edge=text=>text.replaceAll(' ','\\u0020').replaceAll('\t','\\t');
  return '"'+edge(line.slice(0,first))+middle+edge(line.slice(last))+'"';
 };
 const rows=sourceRows(text);
 const endings=rows.map(line=>line.match(/(?:\r\n|[\r\n\v\f\x1c-\x1e\x85\u2028\u2029])$/)?.[0]||'');
 const lines=rows.map((line,i)=>line.slice(0,line.length-endings[i].length));
 const distinct=[...new Set(endings.filter(Boolean))];
 const metadata=json(distinct.length<=1?(distinct[0]||''):endings);
 const array='[\n'+lines.map(quote).join(',\n')+'\n]';
 const fence='`'.repeat(fenceLength(array));
 return '## File: '+path+'\n\nSource terminators (JSON): '+metadata+'; final newline: '+(endings.at(-1)?'yes':'no')+'. Metadata is not a patch element.\n\n'+fence+'json\n'+array+'\n'+fence+'\n';
}

function fenceLength(text) {
 let length=3;
 for(const match of text.matchAll(/`+/g))length=Math.max(length,match[0].length+1);
 return length;
}

export function sourceSection(path,text){
 const fence='`'.repeat(fenceLength(text));
 return '## File: '+path+'\n\n'+fence+'text\n'+text+'\n'+fence+'\n';
}

export function projectInventory(documents){
 const encoder=new TextEncoder();
 return documents.map(({path,text})=>{
  const lines=text.length===0?0:text.split('\n').length-Number(text.endsWith('\n'));
  return '- '+path+' | '+lines+' lines | '+encoder.encode(text).length+' UTF-8 bytes\n';
 }).join('');
}

export function projectSource(documents,reference,format){
 if(!['aider','aider-explicit','v4a'].includes(format))throw new Error('Unknown patch format.');
 const explicit=format==='aider-explicit';
 const section=explicit?explicitSourceSection:sourceSection;
 const {corpusIntroduction,sourceLayout}=sourceContract;
 const sorted=[...documents].sort((a,b)=>a.path<b.path?-1:a.path>b.path?1:0);
 return (explicit?sourceLayout.explicitIntroduction:corpusIntroduction)+projectInventory(sorted)
  +sourceLayout.appendixLead+sorted.map(doc=>section(doc.path,doc.text)+'\n').join('')
  // The extractor uses this boundary. Only omit the redundant standalone title here.
  +sourceLayout.appendixHeading+reference.replace(/^# Game Studio reference \u2014 read-only\r?\n\r?\n/,'');
}

function sourceRows(text) {
  return (text.match(/[^\r\n\v\f\x1c-\x1e\x85\u2028\u2029]*(?:\r\n|[\r\n\v\f\x1c-\x1e\x85\u2028\u2029]|$)/g)||[]).filter(Boolean);
}

// Size the index and source using fixed-width names. Substituting the final
// part numbers must never change these byte counts.
export function projectParts(input, reference, format, maxBytes, uploadSet) {
  if (!['aider','v4a','aider-explicit'].includes(format)) throw new Error('Unknown patch format.');
  if (!Number.isInteger(maxBytes) || maxBytes < 4096 || maxBytes > 67108864 ||
      !/^[a-f0-9]{32}$/.test(uploadSet)) throw new Error('Invalid upload settings.');
  const encode = new TextEncoder();
  const size = text => encode.encode(text).length;
  const pad = value => String(value).padStart(4, '0');
  const name = (index, total) => 'project-' + uploadSet.slice(0,12) + '-' + pad(index) + '-of-' + pad(total) + '.txt';
  const placeholder = name(9999,9999);
  const header = filename => '# Game Studio multipart project source\nPart: ' + filename + '\nUpload set: ' + uploadSet + '\n\n'
    + 'Read the complete numbered set in ascending filename order. The first parts contain the source index. '
    + 'Edit original source paths using the selected patch format, never these attachment names. '
    + 'A part boundary is not file EOF. Read relevant continuations and callers; prefer separate valid edits across parts. '
    + 'Headings, fences and source-part metadata are packaging, not patch content.\n\n';
  const capacity = maxBytes - size(header(placeholder));
  const sorted = [...input].sort((a,b)=>a.path<b.path?-1:a.path>b.path?1:0);
  const docs = sorted.map(({path,text})=>({path,text,readOnly:false}));
  docs.push({path:'agent-reference.txt',text:reference,readOnly:true});
  const inventory = '# File inventory\n\n' + projectInventory(sorted) + '\n# Source part index\n\n';
  const span = (doc,total) => total ? [name(doc.first,total),name(doc.last,total)] : [placeholder,placeholder];
  function indexParts(total) {
    const index = inventory + docs.map(doc=>{
      const [first,last] = span(doc,total);
      return '- ' + doc.path + ' | start: ' + first + ' | end: ' + last + (doc.readOnly?' | read-only':'') + '\n';
    }).join('');
    const parts = [''];
    let used = 0;
    for (const row of sourceRows(index)) {
      const bytes = size(row);
      if (used && used + bytes > capacity) { parts.push(''); used = 0; }
      parts[parts.length-1] += row;
      used += bytes;
    }
    return parts;
  }
  function section(doc,text,total) {
    const [start,end] = span(doc,total);
    const {path,readOnly} = doc;
    const metadata = JSON.stringify({path,readOnly,start,end}).replace(/[\u007f-\uffff<>&'+`]/g,
      c=>'\\u'+c.charCodeAt(0).toString(16).toUpperCase().padStart(4,'0'));
    const write = !readOnly && format==='aider-explicit' ? explicitSourceSection : sourceSection;
    return 'Source part (JSON): ' + metadata + '\n' + write(path,text) + '\n';
  }
  const index = indexParts(0);
  const parts = index.map(()=>[]);
  let left = capacity - size(index.at(-1));
  function nextPart() {
    if (parts.length >= 9999) throw new RangeError('Too many upload parts. Increase the selected part size.');
    parts.push([]);
    left = capacity;
  }
  for (const doc of docs) {
    const rows = sourceRows(doc.text);
    if (!rows.length) rows.push('');
    for (let offset = 0; offset < rows.length;) {
      // Bound the search by raw bytes before formatting. Keep indivisible lines intact.
      let high = 0, bytes = 0;
      while (offset + high < rows.length && (bytes += size(rows[offset+high])) <= left) high++;
      let low = 1, take = 0;
      while (low <= high) {
        const mid = Math.floor((low + high)/2);
        const text = rows.slice(offset,offset+mid).join('');
        if (size(section(doc,text,0)) <= left) { take = mid; low = mid + 1; }
        else high = mid - 1;
      }
      if (!take && left !== capacity) { nextPart(); continue; }
      take = Math.max(1,take);
      const text = rows.slice(offset,offset+take).join('');
      doc.first ??= parts.length;
      doc.last = parts.length;
      parts.at(-1).push({doc,text});
      left -= size(section(doc,text,0));
      offset += take;
      if (offset < rows.length) nextPart();
    }
  }
  const finalIndex = indexParts(parts.length);
  if (finalIndex.length !== index.length) throw new Error('Upload index changed size.');
  return parts.map((chunks,i)=>{
    const filename = name(i+1,parts.length);
    const text = header(filename) + (finalIndex[i] || '') + chunks.map(c=>section(c.doc,c.text,parts.length)).join('');
    return {filename,text,readOnly:!chunks.length};
  });
}

export function exportSource({action,documents,reference,explicitLines,path,text,maxBytes,uploadSet}) {
  const format = explicitLines ? 'aider-explicit' : 'aider';
  switch (action) {
    case 'prepare':
      return {inventory:projectInventory(documents),corpus:projectSource(documents,reference,format),
        referenceSection:sourceContract.sourceLayout.referenceHeader+sourceSection('agent-reference.txt',reference)};
    case 'corpus': return projectSource(documents,reference,format);
    case 'section': return (explicitLines ? explicitSourceSection : sourceSection)(path,text);
    case 'parts': return projectParts(documents,reference,format,maxBytes,uploadSet);
    default: throw new Error('Unknown source operation.');
  }
}
