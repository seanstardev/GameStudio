import {writeChanged} from '../GameStudio.Content/Build/write-changed.mjs';
import fs from 'node:fs';
import {createHash} from 'node:crypto';
import {fileURLToPath} from 'node:url';
import contract from './contract.mjs';
import {modules as publicationModules,loadModules} from '../GameStudio.Content/Build/Shell/publisher-modules.mjs';
import {workerSource} from '../GameStudio.Content/Build/Highlighting/worker-source.mjs';
import modules from '../GameStudio.Content/Build/game-api.mjs';
import {artwork,spinner,spinnerCss} from '../GameStudio.Content/Build/artwork.mjs';

const read=name=>fs.readFileSync(new URL(name,import.meta.url),'utf8').replaceAll('\r\n','\n');
const engine='../GameStudio.Engine/';
const library=name=>read(engine+'Library/'+name+'.mjs').replace(/^export /gm,'');
const quote=value=>JSON.stringify(value).replaceAll('<','\\u003c');
const protectedPaths=[...Object.keys(modules),'project-manifest.json','host/bridge.js'];
const decoder=read(engine+'Container/Runtime/catalog-codec.js').trim();
const reader=library('game-reader').replace(/^import .* from '\.\/record-values\.mjs';/m,'');
const frameModule=name=>read('../GameStudio.Content/Build/Shell/'+name+'.js').replace(/^import .*$/gm,'').replace(/^export /gm,'');
const bundled=Object.fromEntries(JSON.parse(read('defaults.json')).map(path=>
 [path,Buffer.from(read('../GameStudio.Content/Data/'+path)).toString('base64')]));
const inputs=['GameStudio.Content/Build/game-api.json','GameStudio.App/Agent/AgentDiffFormats.cs',
 'GameStudio.Engine/Container/Runtime/catalog-codec.js',
 ...['game-reader','record-values','project-source','request-composer'].map(name=>'GameStudio.Engine/Library/'+name+'.mjs')];
const fingerprints=Object.fromEntries(inputs.map(path=>['source/'+path,
 createHash('sha256').update(read('../'+path).replace(/^\uFEFF/,'')).digest('hex')]));
// Both prototype previews come from one independently playable HTML file.
const sampleMedia={};
for(const [name,type] of Object.entries({'island.png':'image/png','jump.wav':'audio/wav','walk.webm':'video/webm','ship.glb':'model/gltf-binary'})){
 const bytes=fs.readFileSync(new URL('Samples/'+name,import.meta.url));
 sampleMedia[name]={name,size:bytes.length,media:type.split('/')[0],url:'data:'+type+';base64,'+bytes.toString('base64')};
}
const prototypeHtml=read('Samples/three.html');
const publisherWorker='const sources='+JSON.stringify(publicationModules)+';\n'+loadModules+'\n'+read('publication-worker.js');
const runtime=[
 'const publisherWorkerSource='+quote(publisherWorker)+';',
 read('source-icon.mjs').replace(/^export /gm,''),
 'const sampleMedia='+quote(sampleMedia)+';',
 'const sampleText='+quote({'movement.txt':read('Samples/movement.txt'),'palette.json':read('Samples/palette.json')})+';',
 'const exampleGame='+quote({html:prototypeHtml})+';',
 'const bundledFiles='+quote(bundled)+';',
 'const sourceFingerprints='+quote(fingerprints)+';',
 'const {presentGame,FrameSession,ModeSession,LifecycleSession,LIFECYCLE_CHANNEL}=(()=>{',
 ...['game-audio','game-frame','frame-session','mode-values','mode-session','lifecycle-session'].map(frameModule),
 'return {presentGame,FrameSession,ModeSession,LifecycleSession,LIFECYCLE_CHANNEL};})();',
 '/* shared-catalog-codec:start */',decoder,'/* shared-catalog-codec:end */',
 'const exportSettings='+quote(contract)+';',
 'const protectedPaths=new Set('+quote(protectedPaths.map(path=>path.toLowerCase()))+');',
 'const openProjectImage=(()=>{',
 'const {hash,readPayload,dataRevision}=(()=>{',library('record-values'),'return {hash,readPayload,dataRevision};})();',
 reader,'return input=>openImage(input,decodeCatalog);})();',library('project-source'),library('request-composer')
].join('\n').replace(/<\/script/gi,'<\\/script');
const symbols={
 'circle-ellipsis':'CircleEllipsis',lock:'Lock',globe:'Globe',
 'project-bundle':'ProjectBundle','calendar-icon':'Calendar','clock-icon':'Clock','fault-signal':'FaultSignal','capture-net':'CaptureNet','diagnostics-icon':'Diagnostics',
 play:'Play',demo:'Demo',book:'PhraseBook','chat-icon':'SpeechBubble','studio-explorer-icon':'Checklist','game-attachment':'Terminal',
 'create-game':'CreateGame','game-window':'GameWindow','agent-icon':'Agent',joystick:'Joystick',camera:'Camera','resource-icon':'ResourceTiles',file:'HtmlFile','text-file':'TextDocument','archive-file':'ArchiveFile','source-braces':'Code',
 'javascript-icon':'JavaScript','stylesheet-icon':'StyleSheet','json-icon':'DataChange',
 'template-layout':'TemplateLayout',runner:'Runner','file-diff':'FileDiff',code:'SourceCode',folder:'Folder','search-icon':'Search','unplug-icon':'Unplug','refresh-icon':'Refresh',
 'copy-icon':'Copy','menu-icon':'Menu',chevron:'Chevron',highlighter:'Highlighter',landscape:'Landscape',
 pencil:'Pencil',paperclip:'Paperclip',pin:'Pin',clear:'Clear','nav-arrow':'LeftArrow','check-icon':'Check'
};
const sprite=Object.entries(symbols).map(([id,name])=>{
 const path=artwork.icons[name];
 if(!path)throw new Error('Missing Studio icon '+name);
 const paint=['Agent','JavaScript'].includes(name)?' fill="currentColor" fill-rule="evenodd" stroke="none"':'';
 return '<symbol id="'+id+'" viewBox="0 0 24 24"><path'+paint+' d="'+path+'"/></symbol>';
}).join('\n');
const logo=read('../GameStudio.App/Assets/studio-explorer.svg').trim();
const output=read('explorer.html')
 .replace('{{STUDIO_VERSION}}',read('../StudioVersion.txt').trim())
 .replace('<!-- STUDIO_ICONS -->',()=>'<!-- '+read('../GameStudio.Content/Build/Lucide-LICENSE.txt')+'-->\n'+sprite)
 .replace('<!-- PE_LOGO -->',()=>logo)
 .replace('/* EXPLORER_RUNTIME */',()=>runtime)
 .replace('/* EXPLORER_CHECKS */',()=>read('checks.js'))
 .replace('/* EXPLORER_PICKER */',()=>read('picker.js'))
 .replace('/* EXPLORER_PROJECTS */',()=>['const agentIconContrast='+quote(artwork.agentIconContrast)+';','const syntaxWorkerSource='+quote(workerSource)+';',read('highlighting.js'),read('navigation.js'),read('connections.js'),read('projects.js'),read('diagnostics.js'),read('prompt.js'),read('preview.js'),read('sample-view.js'),'installPromptResize();'].join('\n'))
 .replace('<!-- LOADING_GRAPHIC -->',()=>spinner)
 .replace('/* EXPLORER_LOADING */',()=>read('loading.js'))
 .replace('/* LOADING_STYLE */',()=>spinnerCss)
 .replace('/* EXPLORER_CSS */',()=>read('explorer.css')+'\n:root{'+
  [...logo.matchAll(/id="(disc|monogram)"[^>]*data-theme-fill="(#[0-9a-f]{6})"/gi)]
   .map(([,id,colour])=>'--se-'+id+':'+colour+';').join('')+'}');
const target=process.argv.includes('--output')?process.argv[process.argv.indexOf('--output')+1]:fileURLToPath(new URL('StudioExplorer.html',import.meta.url));
if(process.argv.includes('--check')){
 if(fs.readFileSync(target,'utf8').replaceAll('\r\n','\n')!==output)throw new Error('Rebuild StudioExplorer.html');
}else{
 writeChanged(target,output);
 if(!process.argv.includes('--output'))writeChanged(fileURLToPath(new URL('../../StudioExplorer.html',import.meta.url)),output);
}
