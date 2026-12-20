import {isProtectedPath} from '../game-api.mjs';
import {entryText,refreshManifest,serializeBundle,parseBundle} from './bundle.js';

// Aider diff/diff-fenced syntax; Studio deliberately requires unique exact matches.
export const PATCH_LIMIT=2097152;
export const SOURCE_HELP='Use the source already supplied; ask for sources only if you need them.';
const SEARCH='<<<<<<< SEARCH',DIVIDER='=======',REPLACE='>>>>>>> REPLACE';
const SUMMARY='GAMESTUDIO_DIFF_SUMMARY:';
const fence=line=>/^`{3,}(?:[a-zA-Z0-9_-]+)?$/.test(line);
export function patchMetadata(text){
  const lines=text.replace(/^\uFEFF+/,'').replace(/\r\n/g,'\n').split('\n');
  let last=lines.length-1;
  while(last>=0&&(lines[last]===''||fence(lines[last])))last--;
  let before=last-1;
  while(before>=0&&(lines[before]===''||fence(lines[before])))before--;
  let summary='Source update';
  if(last>=0&&lines[last].startsWith(SUMMARY)&&(lines[before]===REPLACE||lines[before]==='*** End Patch')){
    const value=lines[last].slice(SUMMARY.length).trim();
    if(value.length>0&&value.length<=180&&!/[\x00-\x1f\x7f\u2028\u2029]/.test(value))summary=value;
    lines[last]='';
  }
  return {patch:lines.join('\n'),summary};
}
export function fail(message,path=null,block=null,code='invalid-edit',matches=null,location={}){
  const error=new Error((path?path+(block?' block '+block:'')+': ':'')+message);
  error.diffDiagnostic={code,path,block,...location,...(matches===null?{}:{matches})};throw error;
}
// Display only a bounded patch-line excerpt; never attach source text to diagnostic metadata.
export function syntaxFailure(message,path,block,location,received,code='malformed-delimiter'){
  const detail=received===undefined?'end of response':received===''?'an empty line (no prefix)':JSON.stringify(received.slice(0,120)).replaceAll('\u2028','\\u2028').replaceAll('\u2029','\\u2029')+(received.length>120?' (excerpt)':'');
  fail(message+' Received: '+detail+'.',path,block,code,null,location);
}
export function safePath(value,block=null,location={}){
  if(!value||value!==value.trim()||/[\\:\x00-\x1f\x7f]/.test(value)||value.split('/').some(p=>!p||p==='.'||p==='..'||/[. ]$/.test(p)||/^(con|prn|aux|nul|com[0-9]|lpt[0-9])(?:\.|$)/i.test(p))
    ||isProtectedPath(value)||['game.html','agent-reference.txt'].includes(value)||/^(diffs|storage|resources|source-exports)\//i.test(value))fail('Forbidden embedded document path.',value,block,'unsafe-path',null,location);
  return value;
}
export function parseSearchReplace(text){
  if(typeof text!=='string'||!text.trim()||text.length>PATCH_LIMIT)fail('Supply SEARCH/REPLACE blocks within the 2 MiB limit.');
  const lines=patchMetadata(text).patch.split('\n'),blocks=[];
  let i=0,path=null;
  while(i<lines.length){
    while(i<lines.length&&(lines[i]===''||fence(lines[i])))i++;
    if(i===lines.length)break;
    const number=blocks.length+1;
    if(/^<{3,}/.test(lines[i])&&lines[i]!==SEARCH)syntaxFailure('Malformed SEARCH delimiter at response body line '+(i+1)+'. Use exactly <<<<<<< SEARCH.',path,number,{responseLine:i+1},lines[i]);
    if(lines[i]!==SEARCH){path=safePath(lines[i],number,{responseLine:i+1});i++;while(i<lines.length&&(lines[i]===''||fence(lines[i])))i++;}
    const responseLine=i+1;
    const opening=lines[i++];
    if(!path||opening!==SEARCH)syntaxFailure('Expected a document path followed by <<<<<<< SEARCH at response body line '+responseLine+'.',path,number,{responseLine},opening);
    const search=[],replacement=[];
    while(i<lines.length&&lines[i]!==DIVIDER){
      if(lines[i]===SEARCH||lines[i]===REPLACE)syntaxFailure('Missing ======= separator at response body line '+(i+1)+'.',path,number,{responseLine:i+1},lines[i]);
      search.push(lines[i++]);
    }
    if(i===lines.length)syntaxFailure('Incomplete SEARCH block beginning at response body line '+responseLine+': missing ======= before end of response.',path,number,{responseLine},undefined,'incomplete-block');
    i++;
    while(i<lines.length&&lines[i]!==REPLACE){
      if(lines[i]===SEARCH||lines[i]===DIVIDER)syntaxFailure('Missing >>>>>>> REPLACE terminator at response body line '+(i+1)+'.',path,number,{responseLine:i+1},lines[i]);
      replacement.push(lines[i++]);
    }
    if(i===lines.length)syntaxFailure('Incomplete REPLACE block beginning at response body line '+responseLine+': missing >>>>>>> REPLACE before end of response.',path,number,{responseLine},undefined,'incomplete-block');
    i++;blocks.push({path,search,replacement,number,responseLine});
    if(blocks.length>4096)fail('Too many SEARCH/REPLACE blocks.');
  }
  if(!blocks.length)fail('Expected Aider SEARCH/REPLACE blocks.');
  return blocks;
}
export function rows(text){
  const result=[];let start=0;
  while(start<text.length){const at=text.indexOf('\n',start),end=at<0?text.length:at;let body=text.slice(start,end),eol=at<0?'':'\n';if(eol&&body.endsWith('\r')){body=body.slice(0,-1);eol='\r\n';}result.push({text:body,eol});start=at<0?text.length:at+1;}
  return result;
}
export function applySearchReplaceText(source,block){
  const current=rows(source),eol=current.find(row=>row.eol)?.eol||'\n',search=block.search;
  if(!search.length){
    if(source!=='')fail('Empty SEARCH can only create or initialise an empty document. Use exact context to insert into existing code.',block.path,block.number,'creation-conflict',null,{responseLine:block.responseLine});
    return block.replacement.length?block.replacement.join('\n')+'\n':'';
  }
  const matches=[];
  for(let at=0;at+search.length<=current.length;at++){
    if(search.every((line,j)=>current[at+j].text===line)){matches.push(at);if(matches.length>1)break;}
  }
  if(matches.length!==1){
    if(matches.length)fail('SEARCH matches more than once, at source lines '+matches.map(at=>at+1).join(' and ')+'; include more surrounding lines.',block.path,block.number,'ambiguous-match',matches.length,{responseLine:block.responseLine,sourceLine:matches[0]+1,sourceEndLine:matches[0]+search.length});
    // Diagnostic hints never change acceptance or supply replacement locations.
    const expected=search.filter(line=>line.trim()).map(line=>line.trim()),nonempty=current.map((row,i)=>({text:row.text.trim(),i})).filter(row=>row.text);
    const hints=[];
    if(expected.length&&expected.length<=4096&&nonempty.length<=200000){
      for(let at=0;at+expected.length<=nonempty.length;at++){
        if(expected.every((line,j)=>line===nonempty[at+j].text)){hints.push(at);if(hints.length>1)break;}
      }
    }
    const location={responseLine:block.responseLine};
    let detail=' '+SOURCE_HELP;
    if(hints.length===1){
      location.sourceLine=nonempty[hints[0]].i+1;location.sourceEndLine=nonempty[hints[0]+expected.length-1].i+1;
      detail=' Source lines '+location.sourceLine+'–'+location.sourceEndLine+' match only when indentation, surrounding whitespace or blank lines are ignored. Copy that region exactly; whitespace is significant.';
    }
    fail('SEARCH does not match current source.'+detail,block.path,block.number,'search-not-found',0,location);
  }
  const start=matches[0],end=start+search.length;
  const replacement=block.replacement.map(text=>({text,eol}));
  if(end===current.length&&replacement.length&&current.at(-1).eol==='')replacement.at(-1).eol='';
  const result=[...current.slice(0,start),...replacement,...current.slice(end)];
  return result.map(row=>row.text+row.eol).join('');
}
function mediaType(path){const ext=path.split('.').pop().toLowerCase();return ({js:'text/javascript',mjs:'text/javascript',json:'application/json',html:'text/html',css:'text/css',md:'text/markdown',svg:'image/svg+xml',txt:'text/plain'})[ext]||'text/plain';}
export function applySearchReplace(input,text){
  const blocks=parseSearchReplace(text),bundle=structuredClone(input),documents=new Map();
  for(const block of blocks){
    let document=documents.get(block.path);
    if(!document){
      const entry=bundle.entries.find(item=>item.path===block.path);
      if(!entry&&bundle.entries.some(item=>item.path.toLowerCase()===block.path.toLowerCase()))fail('Use the exact document-path casing.',block.path,block.number,'path-conflict',null,{responseLine:block.responseLine});
      if(!entry&&block.search.length)fail('Document does not exist. Use empty SEARCH to create it.',block.path,block.number,'document-not-found',null,{responseLine:block.responseLine});
      const original=entry?entryText(entry):'';
      document={entry,original,content:original,hadSearch:false};documents.set(block.path,document);
    }
    document.content=applySearchReplaceText(document.content,block);document.hadSearch||=block.search.length>0;
  }
  const operations=[];
  for(const [path,document]of documents){
    const {entry,original,content}=document;
    if(entry&&content===original)continue;
    const op=!entry?'add':content===''&&document.hadSearch?'delete':'modify';
    if(op==='add')bundle.entries.push({uid:'uid_'+crypto.randomUUID().replaceAll('-',''),path,mediaType:mediaType(path),lines:content.split('\n')});
    else if(op==='delete')bundle.entries=bundle.entries.filter(item=>item!==entry);
    else entry.lines=content.split('\n');
    operations.push({op,path,description:op+' '+path});
  }
  if(!operations.length)fail('SEARCH/REPLACE response makes no change.',null,null,'no-change');
  refreshManifest(bundle);const output=serializeBundle(bundle);
  if(new TextEncoder().encode(output).length>67108864)fail('Game exceeds the 64 MiB project limit.');
  parseBundle(output);return {bundle,operations,summary:patchMetadata(text).summary};
}
