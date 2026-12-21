import fs from 'node:fs';
import path from 'node:path';
import {parseBundle,serializeBundle} from '../bundle.js';

export const starter=fs.readFileSync(new URL('../../../Data/Template/game-template.html',import.meta.url),'utf8');

// Exercise real source extraction on a current container, including a nested
// module, mixed line endings, Unicode, empty content and a sizeable data file.
export function* sourceGames(){
 yield ['Starter',starter];
 const game=parseBundle(starter);
 game.entries.push(
  {uid:'uid_test_module',path:'host/nested/helper.js',mediaType:'text/javascript',lines:['export const label = "Café";\r','']},
  {uid:'uid_test_empty',path:'agents_docs/empty.md',mediaType:'text/markdown',lines:['']},
  {uid:'uid_test_data',path:'data/layout.json',mediaType:'application/json',
   lines:JSON.stringify(Array.from({length:4096},(_,i)=>({id:i,x:i%32})),null,2).split('\n')});
 yield ['Authored',serializeBundle(game)];

 // Explicit supplementary coverage only. Missing requested files must fail.
 const workspace=process.env.GAMESTUDIO_TEST_WORKSPACE;
 if(!workspace)return;
 for(const name of ['Castle Town','Metroidvania','Sector Zero','Voxel Racer','Willowmere']){
  yield [name,fs.readFileSync(path.join(workspace,'games',name,'game.html'),'utf8')];
 }
}
