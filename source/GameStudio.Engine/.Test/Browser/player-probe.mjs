// Generate a double-click test game without shipping any workspace contents.
import fs from 'node:fs';
import {fixture,tools} from './publisher-fixtures.mjs';

async function run() {
  const status=document.querySelector('output');
  const save=document.querySelector('button');
  const storage=await window.gameStorage.ready();
  const state=storage.userStatus();
  if(!state.canSave){
    status.textContent='Saving unavailable · '+state.reason;
    return;
  }
  const current=storage.getInitial('user','slot-1');
  status.textContent=current ? 'Recovered '+current.payload.code : 'No test save found';
  save.disabled=false;
  save.onclick=async()=>{
    save.disabled=true;
    try{
      const code=crypto.randomUUID().slice(0,8).toUpperCase();
      await storage.save('user','slot-1',{code},{expectedRevision:current?.revision??null});
      status.textContent='Saved '+code;
    }catch(error){status.textContent='Save failed · '+error.code;}
  };
}
const [output]=process.argv.slice(2);
const source=await fixture((game,set)=>{
  game.gameUid='uid_save_probe_20261216';
  set('host/main.js','await ('+run.toString()+')();');
  set('host/shell.html',`<main>
    <small>GAME STUDIO &nbsp; / &nbsp; OFFLINE CHECK</small>
    <h1>Player saves</h1>
    <output role="status">Checking storage…</output>
    <button disabled>Save a test code</button>
    <p>Write down the code. Close the browser completely, then reopen this file in the same browser and profile.</p>
    <p>Check that the same code appears. Try renaming the file or moving a copy to another folder. Record the browser, device and result before saving again.</p>
    <footer>This test uses its own game ID. No information is sent anywhere.</footer>
  </main>`,'text/html');
  set('host/utilities.css','','text/css');
  set('host/theme.css',`
    body{margin:0;background:#091322;color:#e8f5ff;font:16px/1.5 system-ui}
    main{max-width:30rem;margin:6vh auto;padding:1.5rem}
    small{letter-spacing:.14em;color:#71d5ff;font-weight:650}
    h1{margin:.4rem 0 1.5rem;font-size:2.25rem}
    output{display:block;background:#14273d;padding:1.2rem;border-radius:.6rem;font:600 1.25rem monospace}
    button{margin:1rem 0;width:100%;padding:.9rem;font:600 1rem system-ui;color:#072234;border:0;background:#70defa;border-radius:.5rem}
    button:disabled{opacity:.5}footer{border-top:1px solid #31475f;margin-top:2rem;padding-top:1rem;color:#a4bacf;font-size:.85rem}
  `,'text/css');
});
const {bytes}=await tools.publish(source);
fs.writeFileSync(output,bytes,{flag:'wx'});
