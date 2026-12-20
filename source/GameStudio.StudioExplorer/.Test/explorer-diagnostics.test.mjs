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
});
