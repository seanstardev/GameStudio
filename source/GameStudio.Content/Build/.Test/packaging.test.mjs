import assert from 'node:assert/strict';
import crypto from 'node:crypto';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import {spawnSync} from 'node:child_process';
import {fileURLToPath} from 'node:url';
import {test} from 'node:test';

const build=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..');
function fixture(action){
  const directory=fs.mkdtempSync(path.join(os.tmpdir(),'GameStudioContent-build-'));
  try{
    const content=path.join(directory,'GameStudio.Content');
    fs.mkdirSync(path.join(content,'Build'),{recursive:true});
    fs.cpSync(path.join(build,'Shell'),path.join(content,'Build/Shell'),{recursive:true});
    fs.cpSync(path.join(build,'../Data'),path.join(content,'Data'),{recursive:true});
    for(const folder of ['Container/Runtime','Library','ThirdParty']){
      fs.cpSync(path.resolve(build,'../../GameStudio.Engine',folder),path.join(directory,'GameStudio.Engine',folder),{recursive:true});
    }
    for(const name of fs.readdirSync(build).filter(name=>/\.(mjs|json)$/.test(name)))fs.copyFileSync(path.join(build,name),path.join(content,'Build',name));
    const app=path.join(directory,'GameStudio.App');fs.mkdirSync(app);
    fs.mkdirSync(path.join(app,'Assets'));
    fs.copyFileSync(path.resolve(build,'../../GameStudio.App/Assets/game-studio.svg'),path.join(app,'Assets/game-studio.svg'));
    action({directory,content,app});
  }finally{
    assert.equal(path.dirname(directory),path.resolve(os.tmpdir()));
    assert.ok(path.basename(directory).startsWith('GameStudioContent-build-'));
    fs.rmSync(directory,{recursive:true});
  }
}
function run(script,args=[]){return spawnSync(process.execPath,[script,...args],{encoding:'utf8'});}
function snapshot(content,name){
  const target=path.join(content,'Build/Generated',name);
  const result=run(path.join(content,'Build/prepare.mjs'),['--snapshot',target]);
  assert.equal(result.status,0,result.stderr);
  const manifest=fs.readFileSync(path.join(target,'manifest.xml'),'utf8');
  const entries=[...manifest.matchAll(/<File path="([^"]+)" resource="GameStudio.Content.Payload.(\d+)" sha256="([^"]+)"/g)];
  for(const [,relative,id,hash] of entries){
    const bytes=fs.readFileSync(path.join(target,id+'.bin'));
    assert.equal(crypto.createHash('sha256').update(bytes).digest('hex'),hash,relative);
    assert.deepEqual(bytes,fs.readFileSync(path.join(content,'Data',relative)),relative);
  }
  const index=entries.find(entry=>entry[1]==='index.html');assert.ok(index);
  return {target,manifest,index:fs.readFileSync(path.join(target,index[2]+'.bin'),'utf8')};
}

test('every preparation regenerates index, snapshots exact current Data and excludes private Workspace',()=>fixture(({content})=>{
  fs.mkdirSync(path.join(content,'Workspace'),{recursive:true});
  fs.writeFileSync(path.join(content,'Workspace','never-embed.txt'),'private');
  const first=snapshot(content,'first');
  fs.appendFileSync(path.join(content,'Build/Shell/theme.css'),'\n/* second-build-marker */\n');
  const second=snapshot(content,'second');
  assert.ok(second.index.includes('second-build-marker'));
  assert.ok(second.index.includes('id="resetProgress"'));
  assert.ok(second.index.includes('user-saves.js'));
  assert.equal(first.index.includes('second-build-marker'),false);
  assert.equal(first.manifest.includes('Workspace'),false);
  assert.equal(second.manifest.includes('never-embed'),false);
  assert.equal(fs.readFileSync(path.join(first.target,'manifest.xml'),'utf8'),first.manifest);
  fs.mkdirSync(path.join(content,'Data/Empty'),{recursive:true});
  assert.ok(snapshot(content,'third').manifest.includes('<Directory path="Empty" />'));
}));

test('generation failure cannot publish a stale snapshot and snapshot paths cannot escape Build/Generated',()=>fixture(({content,directory})=>{
  const first=snapshot(content,'good');
  fs.unlinkSync(path.join(content,'Build/Shell/header.html'));
  const target=path.join(content,'Build/Generated','failed');
  const failed=run(path.join(content,'Build/prepare.mjs'),['--snapshot',target]);
  assert.notEqual(failed.status,0);
  assert.equal(fs.existsSync(path.join(target,'manifest.xml')),false);
  assert.equal(fs.readFileSync(path.join(content,'Data/index.html'),'utf8'),first.index);
  const escaped=run(path.join(content,'Build/prepare.mjs'),['--snapshot',path.join(directory,'outside')]);
  assert.notEqual(escaped.status,0);
  assert.equal(fs.existsSync(path.join(directory,'outside')),false);
}));

test('developer builds recreate invalid sessions, preserve deliberate roots and never redirect isolated fixture output',()=>fixture(({content,app,directory})=>{
  const output=path.join(app,'bin/Debug/net9.0-windows');fs.mkdirSync(output,{recursive:true});
  const script=path.join(content,'Build/developer-session.mjs');
  const session=path.join(output,'session');
  assert.equal(run(script,['build',output]).status,0);
  assert.equal(fs.readFileSync(session,'utf8').trim(),content);
  const selected=path.join(directory,'Selected');fs.mkdirSync(selected);
  fs.writeFileSync(session,selected);
  assert.equal(run(script,['build',output]).status,0);
  assert.equal(fs.readFileSync(session,'utf8'),selected);
  for(const invalid of ['','.', 'C:relative', '\\relative', path.join(directory,'missing')]){
    fs.writeFileSync(session,invalid);
    assert.equal(run(script,['build',output]).status,0);
    assert.equal(fs.readFileSync(session,'utf8').trim(),content);
  }
  fs.unlinkSync(session);
  assert.equal(run(script,['build',output]).status,0);
  assert.equal(fs.readFileSync(session,'utf8').trim(),content);
  const isolated=path.join(directory,'artifacts/check');fs.mkdirSync(isolated,{recursive:true});
  assert.equal(run(script,['build',isolated]).status,0);
  assert.equal(fs.existsSync(path.join(isolated,'session')),false);
  // Only build creates a developer session. Publishing must never redirect an output.
  assert.notEqual(run(script,['publish',isolated]).status,0);
  assert.equal(fs.existsSync(path.join(isolated,'session')),false);
}));

test('one artwork edit reaches native controls, standalone shell and new games',()=>fixture(({directory,content,app})=>{
  const file=path.join(content,'Build/artwork.json');
  const data=JSON.parse(fs.readFileSync(file,'utf8'));
  data.gameMarks.controls='M1 1 L17 13';
  const controller=data.gameMarks.lowerFrame+' '+data.gameMarks.controls;
  data.icons.Refresh='M2 2 L16 12';
  fs.writeFileSync(file,JSON.stringify(data));
  const logo=path.join(app,'Assets/game-studio.svg');
  fs.appendFileSync(logo,'\n');
  const output=path.join(directory,'StudioIcons.g.cs');
  const native=run(path.join(content,'Build/native-icons.mjs'),[output]);
  assert.equal(native.status,0,native.stderr);
  const source=fs.readFileSync(output,'utf8');
  assert.ok(source.includes(data.gameMarks.creationMark+' '+controller) && source.includes(data.gameMarks.windowMark+' '+controller) && source.includes(data.icons.Refresh));
  const {index}=snapshot(content,'artwork');
  assert.ok(index.includes(data.icons.Refresh) && index.includes(fs.readFileSync(logo).toString('base64')));
  assert.ok(!index.includes('{{icon:'));
  assert.ok(index.includes(data.gameMarks.windowMark+' '+controller));
  const template=path.join(content,'Data/Template/game-template.html');
  const html=fs.readFileSync(template,'utf8');
  const envelope=JSON.parse(/id="gamestudio-bundle">([^<]+)/.exec(html)[1]);
  assert.equal(envelope.format,'gamestudio.single-file/v1');
  assert.equal(envelope.encoding,undefined);
  const shell=envelope.entries.find(entry=>entry.path==='host/shell.html');
  assert.ok(shell.lines.some(line=>line.includes(data.gameMarks.creationMark+' '+controller)));
  snapshot(content,'repeat');
  assert.equal(fs.readFileSync(template,'utf8'),html);
}));
