import {lexerFactory} from './lexer-factory.js';
import {planModules} from './module-plan.js';
export const OFFLINE_POLICY="default-src 'none'; script-src 'unsafe-inline' blob:; style-src 'unsafe-inline'; img-src data: blob:; font-src data:; media-src data: blob:; connect-src 'none'; frame-src 'none'; object-src 'none'; base-uri 'none'; form-action 'none'";

export function createGameLoader(){
 return `(async()=>{
 const catalog=JSON.parse(document.getElementById('gamestudio-bundle').textContent);
 const entries=new Map(catalog.entries.map(e=>[e.path,e]));
 const read=p=>{const e=entries.get(p);if(!e)throw new Error('Missing game resource: '+p);return e.lines.join('\\n');};
 const {parse}=(${lexerFactory})();
 const {plans}=(${planModules.toString()})(catalog.entries,parse);
 const urls=new Map(),imports={};
 for(const [p,value] of Object.entries(plans)){const url=URL.createObjectURL(new Blob([value.source],{type:value.type}));urls.set(p,url);imports['scg:/'+p]=url;}
 const map=document.createElement('script');map.type='importmap';map.textContent=JSON.stringify({imports});document.head.append(map);
 const importModule=p=>{if(!urls.has(p))return Promise.reject(new Error('Missing embedded module: '+p));return import('scg:/'+p);};
 const memory=new Map();
 window.gameStudioProject=Object.freeze({read,inventory:()=>structuredClone(catalog.entries.map(({uid,path,mediaType})=>({uid,path,mediaType}))),importModule,importRelative:(from,specifier,options)=>{if(typeof specifier!=='string'||/^[a-z][a-z0-9+.-]*:|^\\/\\//i.test(specifier))return Promise.reject(new Error('Only embedded imports are allowed.'));const target=decodeURIComponent(new URL(specifier,'https://embedded.invalid/'+from).pathname.slice(1));if(!urls.has(target))return Promise.reject(new Error('Missing embedded module '+target));if(options===undefined)return import('scg:/'+target);
    const helper=URL.createObjectURL(new Blob(["export default (url,options)=>import(url,options)"],{type:'text/javascript'}));
    return import(helper).then(m=>m.default(urls.get(target),options)).finally(()=>URL.revokeObjectURL(helper));},sessionStorage:{getItem:k=>memory.get(k)||null,setItem:(k,v)=>memory.set(k,String(v)),removeItem:k=>memory.delete(k)}});
 window.addEventListener('pagehide',()=>{for(const url of urls.values())URL.revokeObjectURL(url);},{once:true});
 const parsed=new DOMParser().parseFromString(read('host/shell.html'),'text/html');document.body.className=parsed.body.className;document.body.innerHTML=parsed.body.innerHTML;
 for(const p of ['host/utilities.css','host/theme.css']){const s=document.createElement('style');s.textContent=read(p);document.head.append(s);}
 for(const p of ['host/mode.js','host/storage.js','host/lifecycle.js'])if(entries.has(p))await importModule(p);
 await importModule('host/main.js');
})().catch(error=>{window.gameHost?.fail(error);const p=document.createElement('pre');p.setAttribute('role','alert');p.textContent='Game could not start: '+error.message;document.body.replaceChildren(p);});`;
}
