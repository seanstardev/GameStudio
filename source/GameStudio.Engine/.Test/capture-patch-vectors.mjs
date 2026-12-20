import fs from 'node:fs';
import path from 'node:path';
import {fileURLToPath} from 'node:url';
import {spawnSync} from 'node:child_process';
import {randomUUID} from 'node:crypto';

const here=path.dirname(fileURLToPath(import.meta.url));
const repo=path.resolve(here,'../../..');
const baseline=path.join(repo,'artifacts/App/check/portable-engine-audit/baseline');
if(!fs.existsSync(baseline))throw Error('Optional historical baseline unavailable. Run the Engine tests against the checked-in vectors instead.');
const work=path.join(here,'OracleWork');
fs.mkdirSync(work,{recursive:true});
fs.cpSync(path.join(baseline,'studio'),path.join(work,'studio'),{recursive:true});
fs.cpSync(path.join(baseline,'projects'),path.join(work,'projects'),{recursive:true});
fs.cpSync(path.join(baseline,'patch-formats'),path.join(work,'patch-formats'),{recursive:true});
fs.copyFileSync(path.join(baseline,'instruction-prompt.txt'),path.join(work,'instruction-prompt.txt'));
const trace=`import fs from 'node:fs';
import path from 'node:path';
import {AsyncLocalStorage} from 'node:async_hooks';
export const scope=new AsyncLocalStorage();
const cases=new Map();
export function record(command,work,args){
 const input=structuredClone(args);let result,error;
 try{result=work(...args);return result;}catch(failure){error={message:failure.message,diagnostic:failure.diffDiagnostic||null};throw failure;}
 finally{
  const item={command,args:input,context:scope.getStore()||null,...(error?{error}:{result})};
  cases.set(JSON.stringify({command,args:input,error,result}),item);
 }
}
process.on('exit',()=>fs.writeFileSync(path.join(process.env.ENGINE_VECTOR_DIR,'capture-'+process.pid+'.json'),JSON.stringify([...cases.values()])));
`;
fs.writeFileSync(path.join(work,'studio','_trace.mjs'),trace);
fs.writeFileSync(path.join(work,'studio/.Test/_trace-test.mjs'),`import {test as run} from 'node:test';import {scope} from '../_trace.mjs';
export function test(name,...args){const callback=args.pop();const source=new Error().stack.split('\\n').find(line=>line.includes('.test.mjs:'))||'';return run(name,...args,context=>scope.run({name,source},()=>callback(context)));}
`);
for(const [file,names]of Object.entries({'search-replace.js':['parseSearchReplace','applySearchReplaceText','applySearchReplace'],'v4a.js':['parseV4a','applyV4aText','applyV4a'],'module-validation.js':['validateProjectModules']})){
 const target=path.join(work,'studio',file);let text=fs.readFileSync(target,'utf8');
 for(const name of names){text=text.replace('export function '+name+'(','function original_'+name+'(');text+='\nexport function '+name+'(...args){return record('+JSON.stringify(name)+',original_'+name+',args);}\n';}
 fs.writeFileSync(target,"import {record} from './_trace.mjs';\n"+text);
}
const suites=['search-replace','v4a','coordinate-contract','edit-diagnostics','rescue-feedback','source-feedback','module-contract'];
const inputs=suites.map(name=>path.join(work,'studio/.Test',name+'.test.mjs'));
for(const file of inputs)fs.writeFileSync(file,fs.readFileSync(file,'utf8').replaceAll("'node:test'","'./_trace-test.mjs'"));
const recording=path.join(work,'Recorded',randomUUID());fs.mkdirSync(recording,{recursive:true});
const run=spawnSync(process.execPath,['--test',...inputs],{cwd:work,env:{...process.env,ENGINE_VECTOR_DIR:recording},encoding:'utf8'});
fs.writeFileSync(path.join(recording,'patch-oracle-run.txt'),run.stdout+run.stderr);
if(run.status!==0)throw Error('Frozen JS oracle failed; inspect patch-oracle-run.txt');
const cases=new Map();
for(const name of fs.readdirSync(recording).filter(name=>name.endsWith('.json'))){for(const item of JSON.parse(fs.readFileSync(path.join(recording,name),'utf8'))){cases.set(JSON.stringify({command:item.command,args:item.args,error:item.error,result:item.result}),item);}}
const ordered=[...cases.values()].sort((a,b)=>a.command.localeCompare(b.command)||JSON.stringify(a.args).localeCompare(JSON.stringify(b.args)));
for(const item of ordered){
 const match=/\/OracleWork\/(studio\/\.Test\/[\w-]+\.test\.mjs:\d+:\d+)$/.exec(item.context?.source);
 if(!match)throw Error('Expected a source location inside the oracle test suite.');
 item.context.source=match[1];
}
fs.writeFileSync(path.join(recording,'patch-vectors.json'),JSON.stringify(ordered));
console.log(ordered.length+' frozen parser, module and whole-container inputs/outcomes captured from '+suites.length+' original suites.');
