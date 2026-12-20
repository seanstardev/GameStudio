// Rejection-only evidence. A comparison must finish and have one eligible region.
// ASCII spaces/tabs at line edges and internal blank lines are the only allowances.
export function v4aContextFeedback(current,chunk,cursor){
  const search=chunk.search,bodyLines=chunk.searchResponseLines;
  if(!search.length||search.length>4096||!bodyLines||bodyLines.length!==search.length||chunk.eof)return null;
  if(current.length-cursor+search.length>200000)return null;
  let characters=0,comparisons=0;
  const pattern=[],source=[];
  function row(text,line){
    characters+=text.length;
    if(characters>2097152)return null;
    const leading=/^[ \t]*/.exec(text)[0],trailing=/[ \t]*$/.exec(text)[0];
    return {line,leading,trailing,key:text.slice(leading.length,text.length-trailing.length)};
  }
  for(let line=0;line<search.length;line++){
    const item=row(search[line],line);if(!item)return null;
    if(item.key)pattern.push(item);
  }
  // Boundary blanks cannot be assigned uniquely to a region; do not guess their extent.
  if(!pattern.length||pattern[0].line!==0||pattern.at(-1).line!==search.length-1)return null;
  for(let line=cursor;line<current.length;line++){
    const item=row(current[line].text,line);if(!item)return null;
    if(item.key)source.push(item);
  }
  let found=null;
  for(let at=0;at+pattern.length<=source.length;at++){
    let matches=true;
    for(let index=0;index<pattern.length;index++){
      if(++comparisons>200000||(characters+=pattern[index].key.length+source[at+index].key.length)>2097152)return null;
      if(pattern[index].key!==source[at+index].key){matches=false;break;}
    }
    if(matches){if(found!==null)return null;found=at;}
  }
  if(found===null)return null;
  let edge=false,blank=false,first=null;
  for(let index=0;index<pattern.length;index++){
    const expected=pattern[index],actual=source[found+index];
    if(index){
      const previous=pattern[index-1],priorSource=source[found+index-1];
      const expectedBlanks=expected.line-previous.line-1,actualBlanks=actual.line-priorSource.line-1;
      if(expectedBlanks!==actualBlanks){
        blank=true;
        first??='Between context at response body lines '+bodyLines[previous.line]+' and '+bodyLines[expected.line]+', patch has '+expectedBlanks+' blank line'+(expectedBlanks===1?'':'s')+'; working file has '+actualBlanks+'.';
      }else{
        for(let gap=1;gap<=expectedBlanks;gap++){
          const before=search[previous.line+gap],after=current[priorSource.line+gap].text;
          if(before!==after){
            blank=true;
            first??='Blank-line whitespace at response body line '+bodyLines[previous.line+gap]+': '+whitespace(before)+'; working-file line '+(priorSource.line+gap+1)+': '+whitespace(after)+'.';
          }
        }
      }
    }
    for(const [property,title] of [['leading','Leading'],['trailing','Trailing']]){
      if(expected[property]!==actual[property]){
        edge=true;
        first??=title+' whitespace after the patch prefix at response body line '+bodyLines[expected.line]+': '+whitespace(expected[property])+'; working-file line '+(actual.line+1)+': '+whitespace(actual[property])+'.';
      }
    }
  }
  if(first===null)return null;
  const allowance=edge&&blank?'edge whitespace and blank-line spacing':edge?'leading/trailing whitespace':'blank-line spacing';
  const start=source[found].line+1,end=source[found+pattern.length-1].line+1;
  const region=start===end?'line '+start:'lines '+start+'–'+end;
  return 'Context matches working-file '+region+' only when '+allowance+' is ignored. '+first+' Copy that source context exactly.';
}

function whitespace(text){
  if(!text)return 'none';
  if(/^ +$/.test(text))return text.length+' space'+(text.length===1?'':'s');
  if(/^\t+$/.test(text))return text.length+' tab'+(text.length===1?'':'s');
  return JSON.stringify(text.slice(0,24))+(text.length>24?'… ('+text.length+' characters)':'');
}
