import fs from 'node:fs';
import {fileURLToPath} from 'node:url';
import assert from 'node:assert/strict';
import {openBrowser} from '../../GameStudio.Content/Build/Shell/.Test/browser-session.mjs';
const script=fs.readFileSync(new URL('../Resource/Attachment/ResourceAttachmentScript.cs',import.meta.url),'utf8').split('"""')[1];
const browser=await openBrowser(fileURLToPath(new URL('../../../artifacts/check/resource-attachment/chrome-profile-'+Date.now(),import.meta.url)));
const id='resource-0123456789abcdef0123456789abcdef',filename='sample_map_tiles.zip';
const run=(mode='find',key=id)=>browser.evaluate(`(${script})(${JSON.stringify({mode,id:key,filename})})`);
const mount=html=>browser.call('Page.setDocumentContent',{frameId:frame,html});
const {frameTree}=await browser.call('Page.getFrameTree');const frame=frameTree.frame.id;
const response=(card,tag='section')=>`<${tag}><pre>GAMESTUDIO_RESOURCE_BEGIN:${id}\nPAYLOAD: DOWNLOAD\nFILE: ${filename}\nURL: attachment://${filename}\nGAMESTUDIO_RESOURCE_END:${id}</pre>${card}</${tag}>`;
const card=`<div><span title="${filename}">${filename}</span><button aria-label="Download file">Download</button></div>`;
try{
 await mount(fs.readFileSync(new URL('./fixture/attachment-card.html',import.meta.url),'utf8'));
 assert.equal((await run()).ok,true,'synthetic Gemini card resolves structurally');
 assert.equal((await run('find','resource-'+'0'.repeat(32))).ok,false,'wrong request cannot resolve');
 for(const tag of ['section','article','div','arbitrary-custom-element']){
  await mount(response(card,tag));assert.equal((await run()).ok,true,tag+' needs no provider adapter');
 }
 await browser.evaluate(`document.querySelector('button').addEventListener('click',()=>document.body.dataset.clicked='yes')`);
 assert.equal((await run('click')).ok,true);assert.equal(await browser.evaluate(`document.body.dataset.clicked`),'yes');
 await mount(response(card+card));assert.equal((await run()).ok,false,'duplicate filenames refuse');
 await mount(response(card.replace('<button','<button disabled')));assert.equal((await run()).ok,false,'disabled download refuses');
 await mount(response(card.replace('<div>','<div hidden>')));assert.equal((await run()).ok,false,'hidden card refuses');
 await mount(`<div data-role="user">${response(card)}</div>`);assert.equal((await run()).ok,false,'user text refuses');
 await mount(response(card));assert.equal((await run()).ok,true);await browser.evaluate(`document.querySelector('button').remove()`);assert.equal((await run('click')).ok,false,'stale card refuses');
 await mount('<section>'+Array.from({length:6000},()=>'<div>filler</div>').join('')+'</section>'+response(card));assert.equal((await run()).ok,true,'full chunked scan reaches late card');
 console.log('PASS synthetic Gemini markup and provider-independent containers, exact identity, click, duplicates, hidden/disabled, stale selection, 6000-node scan.');
}finally{await browser.close();}
