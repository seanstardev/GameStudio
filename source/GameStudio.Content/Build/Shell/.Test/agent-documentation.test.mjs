import fs from 'node:fs';
import path from 'node:path';
import {fileURLToPath} from 'node:url';
import {test} from 'node:test';
import assert from 'node:assert/strict';
import {composeRequest} from '../../../../GameStudio.Engine/Library/request-composer.mjs';

const agent=fileURLToPath(new URL('../../../Data/Agent/',import.meta.url));
const read=name=>fs.readFileSync(path.join(agent,name+'.txt'),'utf8').replaceAll('\r\n','\n');
const shared=read('agent-reference');
const retired=/\bgit[- ](?:diff|patch|format)\b|\bdiff --git\b|\bgit\s+(?:apply|diff)\b|gamestudio\.diff|SNAPSHOT_SHA256|CAPTURED_AT_UTC|op=patch/i;

test('shared guidance covers host obligations and leaves return syntax to the selected format',()=>{
 for(const token of ['gameMode.initialize','gameStorage.ready','storage.openDataDocument','accepted:true','accepted:false',
  'Do not save authored Data during startup','Ordinary saves do not imply replacement risk','acknowledgement','gameHost.ready()',
  'matching request instructions','optional history summaries and error-line numbering'])assert.ok(shared.includes(token),token);
 for(const name of fs.readdirSync(agent,{recursive:true}).filter(name=>/\.(txt|md)$/i.test(name))){
  assert.doesNotMatch(fs.readFileSync(path.join(agent,name),'utf8'),retired,name);
 }
});

const formats={aider:'Aider SEARCH/REPLACE','aider-explicit':'Aider Explicit',v4a:'OpenAI V4A (apply_patch)'};
for(const [format,label] of Object.entries(formats)){
 test(format+' delivers matching instructions, attachments and exactly one routed example',()=>{
  const id='diff-test',uploadId='123456789abc',task='Revise the scoring rules.';
  const name='project-'+uploadId+'.txt',inventory='- score.js | 1 lines | 8 UTF-8 bytes\n';
  const {launch,instructions,files}=composeRequest({
   mode:'project',id,uploadId,format,task,inventory,sources:[{name,bytes:250}],
   template:read('Prompt/project-prompt'),syntax:read('Patch/'+format),
   common:format==='v4a'?undefined:read('Patch/aider-common')
  });
  assert.deepEqual(files,['instruction-'+uploadId+'.txt',name]);
  for(const text of [launch,instructions]){
   for(const token of [task,label,...files])assert.ok(text.includes(token),token);
   assert.doesNotMatch(text,/\{\{[^}]+\}\}/);
   assert.doesNotMatch(text,retired);
  }
  assert.ok(instructions.includes(inventory));
  assert.doesNotMatch(instructions,/^## Chat message$/m);
  for(const phrase of ['high presentation quality','steady 60fps on basic smartphones','unless stated otherwise',
   'INSIDE the same code block','Put its link before the code block','Download unavailable'])assert.ok(launch.includes(phrase),phrase);
  for(const phrase of ['Reuse this UID for corrections','longer than every backtick run','same marked text',
   'A local file path is not a download link','Response body lines start at 1 immediately after routing BEGIN',
   'Count blank lines','not source-file lines','A detection line may follow','An absent or unusable summary never rejects',
   'Distinguish measured performance from estimates','remains unverified','report unrelated failures without expanding the task']){
   assert.ok(instructions.includes(phrase),phrase);
  }

  // The Engine candidate suite applies these examples to independently specified source.
  const examples=[...instructions.matchAll(/^(`{3,})text\n([\s\S]*?)\n\1$/gm)];
  assert.equal(examples.length,1);
  const lines=examples[0][2].split('\n');
  assert.equal(lines.shift(),'GAMESTUDIO_DIFF_BEGIN:'+id);
  assert.equal(lines.pop(),'GAMESTUDIO_DIFF_END:'+id);
  for(const marker of ['BEGIN','END'])assert.ok(launch.includes('GAMESTUDIO_DIFF_'+marker+':'+id));
  assert.match(lines.pop(),/^GAMESTUDIO_DIFF_SUMMARY: .{1,180}$/);
  if(format==='v4a'){
   assert.equal(lines[0],'*** Begin Patch');
   assert.equal(lines.at(-1),'*** End Patch');
   assert.ok(instructions.includes('ascending position in the original file'));
   assert.doesNotMatch(instructions,/Aider-family/);
  }else{
   for(const phrase of ['The first exact occurrence is replaced','Blocks apply in order','whitespace-only SEARCH',
    'Empty REPLACE','retains an empty file','Never guess SEARCH text'])assert.ok(instructions.includes(phrase),phrase);
   if(format==='aider-explicit')assert.equal(lines.shift(),'GAMESTUDIO_PATCH_FORMAT:aider-explicit');
   assert.deepEqual(lines.slice(0,2),['example.js','<<<<<<< SEARCH']);
   assert.ok(lines.includes('======='));
   assert.equal(lines.at(-1),'>>>>>>> REPLACE');
  }
 });
}
