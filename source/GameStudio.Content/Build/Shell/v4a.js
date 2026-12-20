import {v4aContextFeedback} from './v4a-context-feedback.js';
import {entryText,refreshManifest,serializeBundle,parseBundle} from './bundle.js';
import {PATCH_LIMIT,SOURCE_HELP,patchMetadata,safePath,rows,fail,syntaxFailure} from './search-replace.js';

// V4A framing and line prefixes, with Studio's exact, unique context policy.
export function parseV4a(text){
  if(typeof text!=='string'||!text.trim()||text.length>PATCH_LIMIT)fail('Supply a complete V4A patch within the 2 MiB limit.');
  const lines=patchMetadata(text).patch.split('\n');
  while(lines.at(-1)==='')lines.pop();
  if(lines[0]!=='*** Begin Patch')syntaxFailure('V4A must start with *** Begin Patch.',null,null,{responseLine:1},lines[0]);
  if(lines.at(-1)!=='*** End Patch'){
    const end=lines.indexOf('*** End Patch');
    const after=end<0?-1:lines.findIndex((line,index)=>index>end&&line!=='');
    const message=end<0?'Missing *** End Patch after the file edits.':'Unexpected text after *** End Patch. Use GAMESTUDIO_DIFF_SUMMARY:, not ordinary prose such as Summary:.';
    syntaxFailure(message+' The optional summary goes after *** End Patch and, in an inline reply, before GAMESTUDIO_DIFF_END (inside the outer routing markers).',null,null,{responseLine:after<0?Math.max(1,lines.length):after+1},after<0?undefined:lines[after]);
  }
  let i=1,hunkCount=0,activeHunk=null;const operations=[];
  const bad=(message,path,number,at=i)=>{
    const detail=message+' Detected at response body line '+(at+1)+'.';
    const location={responseLine:at+1,...(activeHunk===null?{}:{hunk:activeHunk})};
    if(/^(Expected|Every new-file|Each nonblank)/.test(message))syntaxFailure(detail,path,number,location,lines[at]);
    fail(detail,path,number,'malformed-delimiter',null,location);
  };
  const boundary=line=>/^\*\*\* (?:Add|Update|Delete) File: /.test(line)||line==='*** End Patch'||line==='*** End of File'||/^@@(?: |$)/.test(line);
  function framingEnd(at){
    let next=at;
    while(lines[next]==='')next++;
    return next>at&&boundary(lines[next])?next:at;
  }
  while(i<lines.length-1){
    while(lines[i]==='')i++;
    if(i===lines.length-1)break;
    activeHunk=null;
    const match=/^\*\*\* (Add|Update|Delete) File: (.+)$/.exec(lines[i]);
    const number=operations.length+1,responseLine=i+1;
    if(!match)bad('Expected *** Add File:, *** Update File: or *** Delete File:.',null,number);
    const operation={kind:match[1].toLowerCase(),path:safePath(match[2],number,{responseLine}),number,responseLine,chunks:[]};i++;
    if(operation.kind==='add'){
      operation.lines=[];
      while(i<lines.length-1&&!lines[i].startsWith('*** ')){
        const next=framingEnd(i);if(next!==i){i=next;break;}
        if(!lines[i].startsWith('+'))bad('Every new-file content line must start with +, including blank lines.',operation.path,number);
        operation.lines.push(lines[i++].slice(1));
      }
    }else if(operation.kind==='update'){
      if(lines[i]?.startsWith('*** Move to: ')){operation.move=safePath(lines[i].slice(13),number,{responseLine:i+1});i++;}
      while(i<lines.length-1&&!lines[i].startsWith('*** ')){
        while(lines[i]==='')i++;
        if(i===lines.length-1||lines[i].startsWith('*** '))break;
        activeHunk=operation.chunks.length+1;
        const headingLine=i;
        const heading=lines[i++];
        if(heading!=='@@'&&!/^@@ .+/.test(heading)||/^@@ -\d/.test(heading))bad('Expected @@ or @@ followed by an exact source-line anchor; do not use line-number ranges.',operation.path,number,headingLine);
        const chunk={anchor:heading==='@@'?null:heading.slice(3),search:[],searchResponseLines:[],replacement:[],responseLine:i,eof:false};
        while(i<lines.length-1&&!lines[i].startsWith('*** ')&&!lines[i].startsWith('@@')){
          const next=framingEnd(i);if(next!==i){i=next;break;}
          const sourceLine=i,line=lines[i++],prefix=line===''?' ':line[0],content=line===''?'':line.slice(1);
          if(![' ','-','+'].includes(prefix))bad('Each nonblank hunk line needs one leading space (unchanged), - (remove) or + (add). Use a space for an actual unchanged blank source line.',operation.path,number,sourceLine);
          if(prefix!=='+'){chunk.search.push(content);chunk.searchResponseLines.push(sourceLine+1);}
          if(prefix!=='-')chunk.replacement.push(content);
        }
        if(lines[i]==='*** End of File'){chunk.eof=true;i++;}
        if(!chunk.search.length&&!chunk.replacement.length)bad('A hunk must contain source lines.',operation.path,number);
        operation.chunks.push(chunk);
        i=framingEnd(i);
        if(chunk.eof&&lines[i]?.startsWith('@@'))bad('*** End of File must finish this file update.',operation.path,number);
        if(++hunkCount>4096)bad('Too many hunks across this response.',operation.path,number,headingLine);
      }
      if(!operation.chunks.length)bad('An update requires at least one @@ hunk.',operation.path,number);
    }
    operations.push(operation);
    if(operations.length>4096)bad('Too many file operations.',operation.path,number,responseLine-1);
  }
  if(!operations.length)fail('V4A patch has no file operations.');
  return operations;
}

// A verified occurrence is a hint only, not a uniqueness claim or application location.
// Cap failed-comparison work; omit the hint if its occurrence cannot be proved cheaply.
function earlierContext(current,search,cursor){
  let comparisons=0,characters=0;
  for(let at=0;at<cursor&&at+search.length<=current.length;at++){
    let exact=true;
    for(let index=0;index<search.length;index++){
      if(++comparisons>200000||(characters+=search[index].length+current[at+index].text.length)>2097152)return null;
      if(search[index]!==current[at+index].text){exact=false;break;}
    }
    if(exact)return at;
  }
  return null;
}

export function applyV4aText(source,operation){
  let current=rows(source),cursor=0;
  const eol=current.find(row=>row.eol)?.eol||'\n';
  for(const [index,chunk] of operation.chunks.entries()){
    const location={responseLine:chunk.responseLine,hunk:index+1};
    const reference='File operation '+operation.number+', hunk '+(index+1)+'. ';
    if(chunk.anchor!==null){
      const anchors=current.map((row,index)=>row.text===chunk.anchor&&index>=cursor?index:-1).filter(index=>index>=0);
      if(anchors.length!==1)fail('The @@ anchor must match exactly one current source line. '+SOURCE_HELP,operation.path,operation.number,anchors.length?'ambiguous-match':'search-not-found',anchors.length,location);
      cursor=anchors[0]+1;
    }
    const matches=[];
    if(chunk.search.length){
      for(let at=cursor;at+chunk.search.length<=current.length;at++){
        if(chunk.eof&&at+chunk.search.length!==current.length)continue;
        if(chunk.search.every((line,index)=>line===current[at+index].text)){matches.push(at);if(matches.length>1)break;}
      }
    }else matches.push(chunk.anchor===null?current.length:cursor);
    if(matches.length!==1){
      let earlierFound=false;
      let detail=matches.length?'Hunk context matches more than once; include more surrounding lines.':'Hunk context does not match current source at or after the current search position. '+SOURCE_HELP;
      if(!matches.length&&chunk.anchor===null&&!chunk.eof&&chunk.search.length){
        const earlier=earlierContext(current,chunk.search,cursor);
        if(earlier!==null){
          earlierFound=true;
          detail='This hunk’s exact context occurs at working-file line '+(earlier+1)+', above the current search position (working-file line '+(cursor+1)+'). Studio applies this file’s hunks in their listed order, moving from top to bottom. Check hunk order or overlapping edits. Working-file locations include preceding edits; they are not patch-response line numbers.';
        }
      }
      if(!matches.length&&!earlierFound){
        const comparison=v4aContextFeedback(current,chunk,cursor);
        if(comparison!==null)detail='Hunk context does not match current source. '+comparison;
      }
      fail(reference+detail,operation.path,operation.number,matches.length?'ambiguous-match':'search-not-found',earlierFound?null:matches.length,location);
    }
    const at=matches[0],end=at+chunk.search.length,replacement=chunk.replacement.map(text=>({text,eol}));
    if(chunk.eof&&end!==current.length)fail('End-of-file hunk does not end at the current document end.',operation.path,operation.number,'search-not-found',0,location);
    if(end===current.length&&replacement.length&&current.at(-1)?.eol==='')replacement.at(-1).eol='';
    // An appended line must not concatenate with an existing unterminated line.
    if(!chunk.search.length&&at>0&&replacement.length&&current[at-1].eol==='')current[at-1]={...current[at-1],eol};
    current=[...current.slice(0,at),...replacement,...current.slice(end)];cursor=at+replacement.length;
  }
  return current.map(row=>row.text+row.eol).join('');
}

export function applyV4a(input,text){
  const edits=parseV4a(text),bundle=structuredClone(input),operations=[];
  const find=path=>bundle.entries.find(item=>item.path===path);
  function vacant(path,edit){
    if(bundle.entries.some(item=>item.path.toLowerCase()===path.toLowerCase()))fail('Destination document already exists; use exact path casing and Update File for an existing document.',path,edit.number,'path-conflict',null,{responseLine:edit.responseLine});
  }
  for(const edit of edits){
    const entry=find(edit.path);
    if(edit.kind==='add'){
      vacant(edit.path,edit);
      const content=edit.lines.length?edit.lines.join('\n')+'\n':'';
      const ext=edit.path.split('.').pop().toLowerCase();
      bundle.entries.push({uid:'uid_'+crypto.randomUUID().replaceAll('-',''),path:edit.path,mediaType:({js:'text/javascript',mjs:'text/javascript',json:'application/json',html:'text/html',css:'text/css',md:'text/markdown',svg:'image/svg+xml'})[ext]||'text/plain',lines:content.split('\n')});
      operations.push({op:'add',path:edit.path,description:'add '+edit.path});continue;
    }
    if(!entry)fail('Document does not exist. Use the exact current document path.',edit.path,edit.number,'document-not-found',null,{responseLine:edit.responseLine});
    if(edit.kind==='delete'){
      bundle.entries=bundle.entries.filter(item=>item!==entry);operations.push({op:'delete',path:edit.path,description:'delete '+edit.path});continue;
    }
    const original=entryText(entry),content=applyV4aText(original,edit);
    if(edit.move){vacant(edit.move,edit);entry.path=edit.move;operations.push({op:'delete',path:edit.path,description:'move from '+edit.path},{op:'add',path:edit.move,description:'move to '+edit.move});}
    if(content!==original||edit.move){entry.lines=content.split('\n');if(!edit.move)operations.push({op:'modify',path:edit.path,description:'modify '+edit.path});}
  }
  if(!operations.length)fail('V4A response makes no change.',null,null,'no-change');
  refreshManifest(bundle);const output=serializeBundle(bundle);
  if(new TextEncoder().encode(output).length>67108864)fail('Game exceeds the 64 MiB project limit.');
  parseBundle(output);return {bundle,operations,summary:patchMetadata(text).summary};
}
