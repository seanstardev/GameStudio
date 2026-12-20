const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const vm=require('node:vm');
const source=fs.readFileSync(require('node:path').join(__dirname,'../Browser/ComposerFocusScript.cs'),'utf8');
const script=source.match(/FocusComposer = """\r?\n([\s\S]*?)\r?\n\s*""";/)[1];
function fixture(){
 const elements=[];
 const selection={removeAllRanges(){},addRange(){}};
 const document={activeElement:null,elementFromPoint:()=>null,querySelectorAll:s=>s==='*'?elements:elements.filter(e=>e.tagName==='TEXTAREA'||e.tagName==='INPUT'||e.isContentEditable),createRange:()=>({selectNodeContents(){},collapse(){}}),createTreeWalker(root){let i=0;const nodes=root===document?elements:root.elements||[];return {nextNode:()=>nodes[i++]||null};}};
 const read=vm.runInNewContext('('+script+')',{document,window:{innerWidth:1000,innerHeight:800,getSelection:()=>selection},performance:{now:()=>0},setTimeout:fn=>{document.yields=(document.yields||0)+1;document.onYield?.();return setTimeout(fn,0);}});
 const editor=(props={})=>{
  const e={tagName:'DIV',isContentEditable:true,isConnected:true,textContent:'',parentElement:null,getAttribute:name=>name==='contenteditable'&&e.isContentEditable?'true':null,getClientRects:()=>[{}],getBoundingClientRect:()=>({left:100,right:900,top:600,bottom:780}),scrollIntoView(){},focus(){document.activeElement=e;},contains:v=>v===e,getRootNode:()=>document,setSelectionRange(a,b){e.caret=[a,b];},...props};
  elements.push(e);return e;
 };
 return {read,editor,document};
}
test('ordinary contenteditable and plaintext-only semantics need no provider selectors',async()=>{
 const f=fixture();const e=f.editor();assert.equal((await f.read({mode:'auto'})).found,true);assert.equal(f.document.activeElement,e);
});
test('a focused textarea preserves existing draft and places caret at the end',async()=>{
 const f=fixture();const e=f.editor({tagName:'TEXTAREA',isContentEditable:false,value:'draft'});f.document.activeElement=e;
 const result=(await f.read({mode:'focused'}));assert.equal(result.found,true);assert.equal(result.hasText,true);assert.equal(e.value,'draft');assert.deepEqual(e.caret,[5,5]);
});
test('ambiguous editors fail safely; focused retry selects only the user-focused input',async()=>{
 const f=fixture();f.editor();const e=f.editor();assert.equal((await f.read({mode:'auto'})).found,false);assert.equal((await f.read({mode:'focused'})).found,false);
 f.document.activeElement=e;assert.equal((await f.read({mode:'focused'})).found,true);
});
test('readonly and disabled controls cannot be insertion targets',async()=>{
 const f=fixture();f.editor({readOnly:true});f.editor({disabled:true});assert.equal((await f.read({mode:'auto'})).found,false);
});
test('the actual drop target resolves ambiguity',async()=>{
 const f=fixture();f.editor();const e=f.editor();f.document.elementFromPoint=()=>e;
 assert.equal((await f.read({mode:'auto',x:1,y:2})).found,true);assert.equal(f.document.activeElement,e);
});
test('the helper has no provider identities, synthetic paste or direct content mutation',async()=>{
 assert.doesNotMatch(script,/chatgpt|gemini|claude|lumo|grok|copilot|deepseek|prompt-textarea|dispatchEvent|execCommand|\.value\s*=|\.textContent\s*=/i);
});
test('Post project locates a unique standard composer without pointer coordinates',async()=>{
 const f=fixture();const e=f.editor();f.document.elementFromPoint=()=>e;
 const value=(await f.read({mode:'locate'}));assert.equal(value.found,true);assert.equal(value.xFraction,.5);assert.equal(value.yFraction,.8625);
});
test('Post project refuses ambiguous or covered editors and honors a deliberately focused editor',async()=>{
 const f=fixture();f.editor();const e=f.editor();f.document.elementFromPoint=()=>e;
 assert.equal((await f.read({mode:'locate'})).found,false);f.document.activeElement=e;assert.equal((await f.read({mode:'locate'})).found,true);
 f.document.elementFromPoint=()=>({});assert.equal((await f.read({mode:'locate'})).found,false);
});
test('Post project clips the target to the visible viewport and rejects fully hidden geometry',async()=>{
 const f=fixture();const e=f.editor({getBoundingClientRect:()=>({left:-100,right:300,top:700,bottom:1100})});f.document.elementFromPoint=()=>e;
 const value=(await f.read({mode:'locate'}));assert.equal(value.xFraction,.15);assert.equal(value.yFraction,.9375);
 e.getBoundingClientRect=()=>({left:1100,right:1300,top:0,bottom:50});assert.equal((await f.read({mode:'locate'})).found,false);
});


test('replacement selects the entire focused textarea without deleting its draft',async()=>{
 const f=fixture();const e=f.editor({tagName:'TEXTAREA',isContentEditable:false,value:'partial draft'});f.document.activeElement=e;
 assert.equal((await f.read({mode:'replace'})).found,true);assert.deepEqual(e.caret,[0,13]);assert.equal(e.value,'partial draft');
});

test('detection never selects a draft for replacement',async()=>{
 const f=fixture();const e=f.editor({tagName:'TEXTAREA',isContentEditable:false,value:'partial draft'});f.document.elementFromPoint=()=>e;
 assert.equal((await f.read({mode:'locate'})).found,true);assert.deepEqual(e.caret,[13,13]);assert.equal(e.value,'partial draft');
});

test('replacement refuses ambiguous targets and leaves all draft values intact',async()=>{
 const f=fixture();const a=f.editor({tagName:'TEXTAREA',isContentEditable:false,value:'first'}),b=f.editor({tagName:'TEXTAREA',isContentEditable:false,value:'second'});
 assert.equal((await f.read({mode:'replace'})).found,false);assert.equal(a.value,'first');assert.equal(b.value,'second');
});

test('project posts documents before the prompt and the media suffix afterwards; supplemental posts preserve text',async()=>{
 const main=fs.readFileSync(require('node:path').join(__dirname,'../MainWindowView.cs'),'utf8');
 const browser=fs.readFileSync(require('node:path').join(__dirname,'../View/Browser/BrowserView.cs'),'utf8');
 const request=browser.slice(browser.indexOf('public async Task<bool> PostRequestAsync('),browser.indexOf('public async Task PostFilesAsync('));
 const attach=request.indexOf('await PostFilesAsync(documents, target)'),replace=request.indexOf('await PostStudioPromptAsync(text, target)');
 assert.ok(attach>=0&&replace>attach);
 assert.match(request,/documents\s*=\s*split < 0\s*\? attachments\s*: attachments\.Take\(split\)\.ToArray\(\)/);
 assert.ok(request.indexOf('await PostFilesAsync(attachments.Skip(split).ToArray(), imageTarget)')>replace);
 assert.equal(request.lastIndexOf('await PostStudioPromptAsync('),replace);
 const supplemental=main.indexOf('private async Task PostContentAsync(');assert.ok(supplemental>=0);
 assert.doesNotMatch(main.slice(supplemental),/PostStudioPromptAsync/);
});

test('rich replacement selects editor contents without collapsing or mutating the draft',async()=>{
 const f=fixture();const e=f.editor({textContent:'rich draft'});let selected=null,collapsed=false;
 f.document.createRange=()=>({selectNodeContents(node){selected=node;},collapse(){collapsed=true;}});
 assert.equal((await f.read({mode:'replace'})).found,true);assert.equal(selected,e);assert.equal(collapsed,false);assert.equal(e.textContent,'rich draft');
});

test('ARIA readonly contenteditables are never selected for replacement',async()=>{
 const f=fixture();const e=f.editor({textContent:'protected',getAttribute:name=>name==='aria-readonly'?'true':null});
 assert.equal((await f.read({mode:'replace'})).found,false);assert.equal(e.textContent,'protected');assert.equal(f.document.activeElement,null);
});

test('large input searches yield and still reach an editor beyond the old snapshot limits',async()=>{
 const f=fixture();
 for(let i=0;i<8000;i++)f.editor({isContentEditable:false});
 const editor=f.editor();f.document.elementFromPoint=()=>editor;
 const pending=f.read({mode:'locate'});
 assert.equal(typeof pending.then,'function');
 assert.equal((await pending).found,true);
 assert.ok(f.document.yields>=20,'The complete search yields instead of blocking the page or stopping early');
});

test('async lookup honors input focus selected while the scan is yielding',async()=>{
 const f=fixture();for(let i=0;i<800;i++)f.editor({isContentEditable:false});
 f.editor();const chosen=f.editor();
 f.document.onYield=()=>{f.document.activeElement=chosen;};f.document.elementFromPoint=()=>chosen;
 assert.equal((await f.read({mode:'locate'})).found,true);assert.equal(f.document.activeElement,chosen);
});

test('a sole multiline editor wins over unrelated single-line inputs without changing drafts',async()=>{
 for(const mode of ['auto','replace','locate']){
  const f=fixture();const search=f.editor({tagName:'INPUT',type:'text',isContentEditable:false,value:'search draft'});
  const prompt=f.editor({tagName:'TEXTAREA',isContentEditable:false,value:'prompt draft'});
  f.document.elementFromPoint=()=>prompt;
  const result=await f.read({mode});
  assert.equal(result.found,true);assert.equal(f.document.activeElement,prompt);
  assert.equal(search.value,'search draft');assert.equal(prompt.value,'prompt draft');
  if(mode==='locate')assert.equal(result.diagnostic.selection,'unique-multiline');
 }
});

test('explicitly multiline rich editors qualify; ordinary rich editors do not imply multiline',async()=>{
 for(const declared of [false,true]){
  const f=fixture();f.editor({tagName:'INPUT',type:'search',isContentEditable:false,value:''});
  const prompt=f.editor({getAttribute:name=>name==='contenteditable'?'true':name==='aria-multiline'&&declared?'true':null});
  assert.equal((await f.read({mode:'auto'})).found,declared);
  assert.equal(f.document.activeElement,declared?prompt:null);
 }
});

test('multiline preference preserves focused and pointed single-line choices',async()=>{
 for(const selection of ['focused','pointed']){
  const f=fixture();const search=f.editor({tagName:'INPUT',type:'text',isContentEditable:false,value:'search'});
  f.editor({tagName:'TEXTAREA',isContentEditable:false,value:'draft'});
  if(selection==='focused')f.document.activeElement=search;
  else f.document.elementFromPoint=()=>search;
  const result=await f.read(selection==='focused'?{mode:'auto'}:{mode:'auto',x:2,y:2});
  assert.equal(result.found,true);assert.equal(f.document.activeElement,search);
 }
});

test('two single-line inputs and two multiline editors still refuse ambiguity',async()=>{
 for(const tagName of ['INPUT','TEXTAREA']){
  const f=fixture();f.editor({tagName,type:'text',isContentEditable:false,value:'first'});
  f.editor({tagName,type:'text',isContentEditable:false,value:'second'});
  assert.equal((await f.read({mode:'locate'})).diagnostic.reason,'ambiguous-editors');
  assert.equal(f.document.activeElement,null);
 }
});

test('readonly or disabled multiline fields never displace an eligible single-line input',async()=>{
 for(const blocked of [{readOnly:true},{disabled:true}]){
  const f=fixture();const search=f.editor({tagName:'INPUT',type:'text',isContentEditable:false,value:'search'});
  f.editor({tagName:'TEXTAREA',isContentEditable:false,value:'protected',...blocked});
  assert.equal((await f.read({mode:'auto'})).found,true);assert.equal(f.document.activeElement,search);
 }
});

test('covered multiline fields are removed before automatic preference',async()=>{
 const f=fixture();const search=f.editor({tagName:'INPUT',type:'text',isContentEditable:false,value:'search'});
 f.editor({tagName:'TEXTAREA',isContentEditable:false,value:'covered'});
 f.document.elementFromPoint=()=>search;
 const result=await f.read({mode:'locate',requireUsableCandidates:true});
 assert.equal(result.found,true);assert.equal(f.document.activeElement,search);
 assert.equal(result.diagnostic.selection,'unique');
 assert.equal(result.diagnostic.unfilteredCandidates,2);assert.equal(result.diagnostic.candidates,1);
});

test('focused-only retries never auto-pick a multiline field',async()=>{
 const f=fixture();f.editor({tagName:'INPUT',type:'text',isContentEditable:false,value:''});
 f.editor({tagName:'TEXTAREA',isContentEditable:false,value:'draft'});
 assert.equal((await f.read({mode:'focused'})).found,false);assert.equal(f.document.activeElement,null);
});
