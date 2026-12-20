import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {test} from 'node:test';
import vm from 'node:vm';
import {composeRequest} from '../../GameStudio.Engine/Library/request-composer.mjs';
import {projectInventory,projectSource} from '../../GameStudio.Engine/Library/project-source.mjs';

const source=readFileSync(new URL('../prompt.js',import.meta.url),'utf8');

test('automatic attachments appear once and switching back restores the explicit draft in order',()=>{
 const game={game:true},prototype={prototype:true},snap={snap:1},notes={label:'Notes'};
 const draft=[snap,game,notes,prototype];
 const promptState={mode:'prompt',intent:'change'};
 const {optionalSamples}=vm.runInNewContext(source+'\n({optionalSamples})',{
  draft,promptState
 });
 assert.deepEqual(optionalSamples(),[snap,game,notes,prototype]);
 promptState.mode='project';
 for(const value of ['change','create']){
  promptState.intent=value;
  assert.deepEqual(optionalSamples(),[snap,notes,prototype]);
 }
 promptState.intent='port';
 assert.deepEqual(optionalSamples(),[snap,notes]);
 promptState.mode='prompt';
 assert.deepEqual(optionalSamples(),[snap,game,notes,prototype]);
});

test('starter scenario changes replace examples and preserve custom or cleared briefs',()=>{
 const {exampleBriefs,changeBrief}=vm.runInNewContext(source+'\n({exampleBriefs,changeBrief})');
 const {create,port}=exampleBriefs;
 assert.notEqual(create,port);
 assert.equal(changeBrief(create,'create','port'),port);
 assert.equal(changeBrief(port,'port','create'),create);
 for(const text of ['','Keep my brief'])assert.equal(changeBrief(text,'port','create'),text);
});

test('Prompt embeds the selected Reference rules with only the routing ID substituted',()=>{
 const read=path=>readFileSync(new URL(path,import.meta.url),'utf8');
 const page=read('../explorer.html');
 const preview=page.slice(page.indexOf('function packetPreviews('),page.indexOf("$('example-task').oninput"));
 const agent=path=>read('../../GameStudio.Content/Data/Agent/'+path);
 const references=['Prompt/project-prompt.txt','Patch/aider-common.txt','Patch/aider.txt','Patch/aider-explicit.txt','Patch/v4a.txt']
  .map(path=>({path,text:agent(path),modified:1}));
 const docs=[{path:'host/main.js',text:'export const value = 1;'}];
 const id='diff-'+'a'.repeat(32);
 for(const format of ['aider','aider-explicit','v4a']){
  const {packetPreviews}=vm.runInNewContext(read('../checks.js')+preview+';({packetPreviews})',{
   composeRequest,projectInventory,promptState:{mode:'project',intent:'change'},exampleUpload:'abcd1234abcd',
   state:{exampleId:id},$:key=>({value:key==='source-format'?format:'Change the value.'}),
   samplePrototype:()=>[],optionalSamples:()=>[],includesProject:()=>true,sizeOf:text=>Buffer.byteLength(text),
   previewSource:(_,uid)=>({filename:'project-'+uid+'.txt',text:projectSource(docs,agent('agent-reference.txt'),format)})
  });
  const pages=packetPreviews({references,docs});
  assert.deepEqual(Array.from(pages,p=>p.path),['@request/01-chat.md','@request/02-instruction.txt','@request/03-project.txt']);
  const syntax=agent('Patch/'+format+'.txt');
  const rules=format==='v4a'?syntax:agent('Patch/aider-common.txt').replace('{{AIDER_ENCODING}}',()=>syntax);
  assert.ok(pages[1].text.includes(rules.replaceAll('{{DIFF_ID}}',id)),format);
  assert.equal(pages[2].text.includes('Source terminators (JSON)'),format==='aider-explicit');
 }
});
