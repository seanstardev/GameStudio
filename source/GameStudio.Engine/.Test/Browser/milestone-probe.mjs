import fs from 'node:fs';
import assert from 'node:assert/strict';
import {catalogOf,tools} from './publisher-fixtures.mjs';

// Only the disposable copy gets this hook inside createGameEngine. Let the real
// entity update, progress encoder, decoder, warning UI and storage clients run.
function installProbe(){
  const initial = {room:progress.checkpointRoom,x:progress.checkpointX,y:progress.checkpointY};
  const check = (ok,message)=>{if(!ok)throw Error(message);};
  const delay = ()=>new Promise(resolve=>setTimeout(resolve,50));
  window.milestoneTest = async (action,studio=true)=>{
    const hosted = window.parent!==window;
    const read = ()=>storage.read('user','progress');
    check(!userSaving,"unexpected autosave");
    const before = await read();
    if(action==='resume'){
      check(before && initial.room===before.payload.checkpointRoom &&
        initial.x===before.payload.checkpointX && initial.y===before.payload.checkpointY &&
        userRevision===before.revision && progress.visitedRooms[initial.room],'wrong restored checkpoint');
      return initial.room+'|'+worldDoc.snapshot.rooms[0].name;
    }
    const failure = action!=='shrine';
    const name = 'CHECK '+action.toUpperCase();
    if(hosted && failure){
      await worldDoc.edit(world=>{world.rooms[0].name=name;return world;});
      check(worldDoc.state.dirty,'edit missing before failure');
    }
    let expected=before;
    if(action==='conflict'){
      await storage.save('user','progress',{...before.payload,defeatedBoss:true},{expectedRevision:before.revision});
      expected=await read();
      check(expected.revision!==userRevision && expected.payload.defeatedBoss,'competing save missing');
    }
    // Exceed the real request budget. Direct play has no message transport.
    if(action==='quota' && hosted)progress.relics['x'.repeat(2100000)]=true;
    const put=IDBObjectStore.prototype.put;
    if(action==='quota' && !hosted)IDBObjectStore.prototype.put=function(){
      throw new DOMException('fixture quota','QuotaExceededError');
    };
    let dropped;const seen=[];
    function intercept(event){
      if(event.source!==parent || typeof event.data!=='string')return;
      let reply;
      try{reply=JSON.parse(event.data);}catch{return;}
      seen.push([reply.channel,reply.ok,Object.keys(reply.result??{})]);
      if(reply.channel==='gamestudio.storage/v1' && reply.ok && reply.result?.revision){
        dropped=reply.result.revision;
        event.stopImmediatePropagation();
        delete window.milestoneIntercept;
      }
    }
    if(action==='lost')window.milestoneIntercept=intercept;
    const room=failure?'temple-observatory':studio?'chrono-mines':hosted?'sanctum-approach':'bio-dome';
    const shrine=worldData.rooms.find(r=>r.id===room).entities.find(e=>e.type==='shrine');
    try{
      loadRoom(room,shrine.x,shrine.y);
      stepSimulation(1/60);
      check(progress.checkpointRoom===room,'shrine missed');
      const deadline=Date.now()+43000;
      while(userSaving && Date.now()<deadline)await delay();
      check(!userSaving,'autosave stalled');
    }finally{
      IDBObjectStore.prototype.put=put;
      delete window.milestoneIntercept;
    }
    const after=await read();
    if(!failure){
      check(after?.payload.checkpointRoom===room && after.revision===userRevision,'missing shrine save');
      return room;
    }
    const status=storage.userStatus('progress');
    check(!status.canSave && paused && document.body.innerText.includes('SAVE PAUSED'),'missing pause '+JSON.stringify({status,seen,dropped,userRevision,after:after?.revision}));
    check(status.reason===({lost:'timeout',quota:'quota',conflict:'revision-conflict'}[action]) ||
      action==='conflict' && status.reason==='conflict','unexpected '+status.reason);
    if(action==='lost')check(dropped && after.revision===dropped && after.payload.checkpointRoom===room,'lost reply not committed');
    else check(after.revision===expected.revision && JSON.stringify(after.payload)===JSON.stringify(expected.payload),'progress overwritten '+after.revision+' vs '+expected.revision);
    if(hosted){
      check(worldDoc.state.dirty && worldDoc.snapshot.rooms[0].name===name,'edit lost');
      await worldDoc.edit(world=>{world.rooms[0].name+=' OK';return world;});
      const result=await worldDoc.save();
      check(result.saved && !worldDoc.state.dirty,'Data save failed');
    }
    const timer=bannerTimer;
    stepSimulation(1/60);
    check(bannerTimer<timer,'simulation did not advance');
    await saveUserProgress();
    check((await read()).revision===after.revision,'unexpected replay');
    return action;
  };
}

export async function instrument(input){
  const catalog=await catalogOf(fs.readFileSync(input));
  const engine=catalog.entries.find(e=>e.path==='game/engine.js');
  const at=engine.lines.findIndex(line=>line.includes('function saveUserProgress()'));
  assert.ok(at>0,'Check the Metroidvania engine hook before running');
  engine.lines.splice(at,0,...('('+installProbe.toString()+')();').split('\n'));
  const step=engine.lines.findIndex(line=>line.includes('stepSimulation(fixedStep)'));
  assert.ok(step>0);
  // Prevent idle damage and shrine healing from racing the test during browser startup.
  engine.lines[step]='      // Fixed steps driven by milestoneTest.';
  const bridge=catalog.entries.find(e=>e.path==='host/bridge.js').lines.join('\n');
  const raw='<script type="application/json" id="gamestudio-bundle">'+
    JSON.stringify(catalog).replaceAll('<','\\u003c')+'</script><script data-gs-executable="bridge">\n'+bridge+'\n</script>';
  return Buffer.from((await tools.publish(Buffer.from(raw))).bytes);
}

