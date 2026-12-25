import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {test} from 'node:test';
import vm from 'node:vm';

const source=readFileSync(new URL('../diagnostics.js',import.meta.url),'utf8');
const {indexFault,faultMatches,detectedFormat,recordedDate,patchLocation}=vm.runInNewContext(source+
 '\n({indexFault,faultMatches,detectedFormat,recordedDate,patchLocation})',
 {faults:{type:'search-not-found',query:'example'}});
const issue={sha256:'abc',acquisitionCandidate:2,bodyInCandidate:1,
 Details:JSON.stringify({code:'search-not-found',responseLine:2})};

test('dark favicon contrast preserves transparency and rejects mixed or coloured artwork',()=>{
 const adjust=vm.runInNewContext(source+'\ninvertDarkAgentIcon');
 const policy={enabled:true,minAlpha:64,maxChannel:64,maxSpread:16};
 const dark=[36,36,34,255],edge=[40,40,40,22];
 const image=new Uint8ClampedArray([...dark,...edge,0,0,0,0]);
 assert.equal(adjust(image,policy),true);
 assert.deepEqual([...image],[219,219,221,255,215,215,215,22,0,0,0,0]);
 for(const original of [edge,[...dark,255,255,255,255],[...dark,0,10,50,128],[65,65,65,255]]){
  const data=new Uint8ClampedArray(original);
  assert.equal(adjust(data,policy),false);
  assert.deepEqual([...data],original);
 }
 assert.equal(adjust(dark,{...policy,enabled:false}),false);
 assert.deepEqual(dark,[36,36,34,255]);
});

test('agent artwork uses the explicit HTTPS source or the provider origin',()=>{
 const sources=vm.runInNewContext(source+'\nagentImageSources',{URL});
 const provider='https://example.com/chat?private=1';
 assert.deepEqual([...sources(provider,'https://images.example.org/logo.png')],['https://images.example.org/logo.png']);
 const urls=sources(provider,'favicon');
 assert.equal(urls[0],'https://example.com/favicon.ico');
 assert.ok(urls.every(url=>!url.includes('private')&&!url.includes('chat')));
 assert.equal(sources(provider,'file:///icon.png').length,0);
 assert.equal(sources('https://user:pass@example.com','favicon').length,0);
 assert.ok(sources('https://localhost','favicon').every(url=>new URL(url).hostname==='localhost'));
});

test('hosted and standalone marks share a pending load and its decoded result within the session',async()=>{
 for(const hosted of [true,false]){
  let complete,loads=0;
  const pending=new Promise(resolve=>{complete=resolve;});
  const api=vm.runInNewContext(source+`
   agentIcons.set('agent',explorer.hostLogs?'opaque':['https://example.com/favicon.ico']);
   faults.catalogue=Promise.resolve(agentIcons);
   fetchAgentImage=load;
   ({agentMark})`,{
    explorer:{hostLogs:hosted},faults:{},icon:name=>name,load:()=>{loads++;return pending;},
    element:()=>({isConnected:true,setAttribute(){},getContext:()=>({drawImage(){}}),replaceChildren(){this.loaded=true;}})
   });
  const a=api.agentMark('Agent'),b=api.agentMark('AGENT');
  await new Promise(resolve=>setImmediate(resolve));
  assert.equal(loads,1);
  assert.equal(a.innerHTML,'globe');
  complete({});
  await new Promise(resolve=>setImmediate(resolve));
  const c=api.agentMark('agent');
  await new Promise(resolve=>setImmediate(resolve));
  assert.ok(a.loaded&&b.loaded&&c.loaded);
  assert.equal(loads,1);
 }
});

test('fault filters use structured issue codes and searchable headers, independent of patch detection',()=>{
 const file={name:'test.json'};
 const header={project:'Example',provider:'Agent',format:'scg.rejected-patch.v1',
  decision:{issues:[issue,issue,{Details:'legacy'},{details:{code:'invalid-edit'}}]}};
 indexFault(file,header);
 assert.equal(file.format,undefined);
 assert.equal(faultMatches(file),true);
 assert.deepEqual([...file.types],['search-not-found','invalid-edit']);
 indexFault(file,{...header,outgoingFormat:'v4a',decision:{decision:'rejected'}});
 assert.equal(file.format,'V4A');
 assert.equal(faultMatches(file),false);
 assert.equal(detectedFormat('*** Begin Patch\n*** End Patch'),'V4A');
 assert.equal(detectedFormat('GAMESTUDIO_PATCH_FORMAT:aider-explicit\n<<<<<<< SEARCH'),'Aider Explicit');
 assert.equal(detectedFormat('file\n<<<<<<< SEARCH'),'Aider');
 assert.equal(detectedFormat('some other text'),'');
 assert.equal(recordedDate('bad'),'Time unavailable');
 assert.equal(recordedDate('2026-07-01T01:14:00+01:00'),recordedDate('2026-07-01T00:14:00Z'));
});

test('patch links require unique matching evidence, the validated body and a real line',()=>{
 const patch={editSha256:'abc',acquisitionCandidate:2,bodyInCandidate:1,
  receivedText:'unrelated',validatedText:'intro\nhere\nend'};
 const other={...patch,bodyInCandidate:2};
 const loc=patchLocation([other,patch],issue);
 assert.equal(loc.index,1);
 assert.equal(patch.validatedText.slice(loc.start,loc.end),'here');
 for(const samples of [[other],[patch,patch],[{...patch,editSha256:'def'}],
  [{...patch,validatedText:null}],[{...patch,validatedTextIsReceived:true}]]){
  assert.equal(patchLocation(samples,issue),undefined);
 }
 const retained={...patch,receivedText:'first\nlast',validatedTextIsReceived:true};
 assert.equal(patchLocation([retained],issue).end,retained.receivedText.length);
 assert.equal(patchLocation([{...retained,bodyInCandidate:undefined}],{...issue,bodyInCandidate:undefined}),undefined);
});

test('type totals follow game, agent and full report search independently of the selected type',()=>{
 const faults={query:'lastword',provider:'Agent',project:'Example',type:'invalid-edit'};
 const api=vm.runInNewContext(source+'\n({indexFault,faultScope,faultGroups})',{faults});
 const header={provider:'Agent',project:'Example',decision:{issues:[issue,issue]},report:'x'.repeat(450)+' lastword'};
 const files=[{}, {project:'Other'}, {provider:'Other'}, {report:'short',watchId:'lastword'}].map(fields=>{
  const file={name:'log.txt'};
  api.indexFault(file,{...header,...fields});
  return file;
 });
 const scope=files.filter(api.faultScope);
 assert.deepEqual(scope,[files[0]]);
 assert.deepEqual(Object.fromEntries(api.faultGroups(scope)),{'invalid-edit':0,'search-not-found':1});
});

test('combined filters use recorded fields, codes and labels without rewriting the report',()=>{
 const faults={query:'sample mismatch game/map.js',provider:'Studio',project:'Sample',type:'search-not-found'};
 const api=vm.runInNewContext(source+'\n({indexFault,faultMatches,typeLabel})',{faults});
 const header={project:'Sample',provider:'Studio',report:'Original\r\n',decision:{issues:[
  {Details:JSON.stringify({code:'search-not-found',path:'game/map.js'})}]}};
 const original=JSON.stringify(header),file={name:'log.txt'};
 api.indexFault(file,header);
 assert.equal(api.faultMatches(file),true);
 faults.query='search-not-found';
 assert.equal(api.faultMatches(file),true);
 faults.project='Other';
 assert.equal(api.faultMatches(file),false);
 faults.project='';faults.provider='Other';
 assert.equal(api.faultMatches(file),false);
 assert.equal(JSON.stringify(header),original);
});

test('Raw wraps without splitting surrogate pairs and patch windows keep original lines',()=>{
 const api=vm.runInNewContext(source+'\n({faultBoundary,patchWindow,patchSyntax,indexPatchText})');
 const prefix='map.js\r\n<<<<<<< SEARCH\r\n';
 const text=prefix.padEnd(32767,'x')+'🎮\r\n=======\r\nnew\r\n>>>>>>> REPLACE';
 const index=api.indexPatchText(text);
 assert.equal(api.faultBoundary(text,32768),32767);
 const rows=api.patchWindow(text,index,2,5);
 assert.deepEqual(Array.from(rows,row=>row.style),['remove','marker','add']);
 assert.equal(text.slice(rows[0].from,rows[0].end),text.split('\n')[2]);
 assert.equal(api.patchSyntax('>>>>>>> REPLACE','Aider Explicit','add')[1],'');
 assert.equal(api.patchSyntax('+hello','V4A','')[0],'add');
 assert.equal(api.patchSyntax('-hello','V4A','')[0],'remove');
 assert.equal(api.patchSyntax('-hello','','')[0],'');
});

test('a continuous patch is reachable from first to last line across sparse checkpoints',()=>{
 const api=vm.runInNewContext(source+'\n({indexPatchVersions,patchLocation,patchWindow})');
 const text='a.js\n<<<<<<< SEARCH\n'+'x\n'.repeat(12000)+'=======\ny\n>>>>>>> REPLACE';
 const patches=[{editSha256:'abc',acquisitionCandidate:2,bodyInCandidate:1,receivedText:text,validatedTextIsReceived:true}];
 const indexes=api.indexPatchVersions(patches),index=indexes[0].received;
 assert.equal(index.count,12005);
 let result=[];
 for(let first=0;first<index.count;first+=47){
  const rows=api.patchWindow(text,index,first,Math.min(index.count,first+47));
  for(const row of rows)result.push(text.slice(row.from,row.end));
 }
 assert.equal(result.join('\n'),text);
 assert.equal(api.patchWindow(text,index,11998,11999)[0].style,'remove');
 for(const line of [1,128,129,1024,1025,11999,12003,12005,12006]){
  const target={...issue,Details:JSON.stringify({responseLine:line})};
  assert.deepEqual(api.patchLocation(patches,target,indexes),api.patchLocation(patches,target));
 }
});

test('View keeps the complete selected record, including nulls and fields after patches',async()=>{
 const html=readFileSync(new URL('../explorer.html',import.meta.url),'utf8');
 const worker=html.slice(html.indexOf('function faultReaderWorker()'),html.indexOf('function pumpFaultJobs()'));
 let message;
 const self={postMessage:value=>{message=value;}};
 vm.runInNewContext(source+'\n'+worker+'\nfaultReaderWorker();',{self,Blob,TextDecoder});
 const record={format:'scg.rejected-patch.v1',category:'diff-rejected',report:'Original\r\n',
  decision:{issues:[{Details:'{"code":"test"}'}]},patches:[
   {receivedText:'a\r\nb',validatedText:'a\nb',validatedTextIsReceived:false},
   {receivedText:'c',validatedText:null,validatedTextIsReceived:true}],
  extra:[false,0,null,'','<script>']};
 const text=JSON.stringify(record);
 const read=async value=>{
  await self.onmessage({data:{action:'source',id:1,handle:new Blob([value])}});
  assert.equal(message.error,undefined);
  assert.equal(message.result.text,value);
  return message.result;
 };
 const result=await read(text);
 assert.equal(JSON.stringify(result.record),text);
 assert.equal(result.indexes[0].validated.count,2);
 assert.equal(result.indexes[1].validated,null);
 assert.equal((await read(text.slice(0,-1))).record,null);
});

test('discovery finishes before the newest readable fault is opened',async()=>{
 const html=readFileSync(new URL('../explorer.html',import.meta.url),'utf8');
 const scan=html.slice(html.indexOf('async function faultScanStep()'),html.indexOf('function findDocument('));
 const name=day=>'log-rejected-202612'+day+'-010101-001-'+'a'.repeat(32)+'.txt';
 const entries=new Map([name(12),...Array.from({length:130},(_,i)=>'other'+i),name(24),name(21)]
  .map(key=>[key,{name:key,kind:'file'}]));
 for(const hosted of [true,false]){
  const reads=[];
  const faults={root:entries,scanning:true,iterator:null,seen:new Set(),pending:[],items:new Map(),
   order:[],examined:0,read:0,skipped:0,bytesRead:0,run:1};
  const step=vm.runInNewContext(scan+';faultScanStep',{
   faults,explorer:{hostLogs:hosted?entries:null},state:{workspace:entries},document:{},navigator:{},
   performance:{now:()=>0},LOG_PATH:'logs',directoryAt:async root=>root,
   diagnosticReader:{pages:new Map()},faultInputRecent:()=>false,isCapturedPage:()=>false,
   scheduleFaultScan(){},faultScanStatus(){},faultProgress(){},updateFaultNavigation(){},indexFault(){},
   finishFaultScan(){faults.scanning=false;},
   async readFaultLog(action,handle){
    reads.push([action,handle.name,faults.examined]);
    return {ignored:handle.name===name(24)};
   }
  });
  for(let i=0;i<12&&faults.scanning;i++)await step();
  assert.equal(faults.scanning,false);
  assert.deepEqual(reads,[24,21,12].map(day=>['header',name(day),entries.size]));
  assert.deepEqual(faults.order.map(file=>file.name),[name(21),name(12)]);
 }
});

test('Report separates candidate messages and keeps multiline reasons verbatim',()=>{
 const {reportEntries}=vm.runInNewContext(source+'\n({reportEntries})');
 const issues=['search-not-found','module-invalid'].map((code,i)=>({
  Reason:'Error '+i+'\nmore detail',Details:JSON.stringify({code,path:'game.js',matches:0})
 }));
 const captions=['Response candidate 1, body 1 (abc, page-dom):','Response candidate 3, body 1 (def, clipboard):'];
 const report=issues.map((issue,i)=>'Issue '+(i+1)+':\n'+captions[i]+'\nPatch rejected: '+issue.Reason+'\n'+issue.Details).join('\n\n')+'\nNothing was applied.';
 const entries=reportEntries({report,decision:{issues}});
 assert.equal(entries.length,2);
 entries.forEach((row,i)=>{
  assert.equal(row.caption,captions[i]);
  assert.equal(row.reason,'Patch rejected: '+issues[i].Reason);
  assert.equal(row.code,JSON.parse(issues[i].Details).code);
  assert.equal(row.detail.matches,0);
 });
});

test('report patch actions match the issue and distinguish unavailable, line-less and checked text',()=>{
 const api=vm.runInNewContext(source+'\n({indexPatchVersions,faultPatchPreview})');
 const issue={sha256:'abc',acquisitionCandidate:1,bodyInCandidate:2,Details:'{"responseLine":2}'};
 const patch={editSha256:'abc',acquisitionCandidate:1,bodyInCandidate:2,receivedText:'a\r\nb',validatedText:'a\nb',validatedTextIsReceived:false};
 const preview=(patches,item=issue)=>api.faultPatchPreview({patches,indexes:api.indexPatchVersions(patches)},item);
 assert.equal(preview([]),null);
 assert.equal(preview([patch,patch]),null);
 assert.equal(preview([{...patch,bodyInCandidate:1}]),null);
 assert.equal(preview([{...patch,receivedText:null,validatedText:null}]),null);
 assert.equal(preview([patch]).initial,'received');
 assert.equal(preview([patch]).distinct,false);
 assert.equal(preview([patch]).location.line,2);
 assert.equal(preview([patch],{...issue,Details:'{"sourceLine":2}'}).location,undefined);
 const extracted=preview([{...patch,receivedText:'intro\na\nb'}]);
 assert.equal(extracted.initial,'validated');
 assert.equal(extracted.distinct,true);
});
