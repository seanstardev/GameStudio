const $=id=>document.getElementById(id);
let master, revision=0, loading=0, watching=false;
const host=window.chrome?.webview;
const images=new Map();
const colours={Graphite:['#1b1e23','#b5bbc6','#ffffff'],Midnight:['#102439','#66cee7','#f1f8ff'],Mint:['#102d2d','#66dfc6','#e0fff5'],Paper:['#f9fbff','#223146','#152235']};
const base={rim:5,gap:9,width:76,height:46,weight:0,radius:50,pixel:false,resample:false,colours:colours.Graphite};
const examples=[
 ['Source SVG','Studio master',{source:true}],
 ['Clear space','Wider gap',{}],
 ['Bold ring','Strong outline',{rim:7,width:72,height:45,gap:8,colours:colours.Midnight}],
 ['Pixel fit','Tiny sizes',{pixel:true,rim:5,radius:24,height:50,colours:colours.Mint}],
 ['Soft square','Larger letters',{radius:22,rim:4,width:83,height:54,gap:10,colours:colours.Midnight}],
 ['Solid','No outline',{radius:25,rim:0,width:84,height:56,weight:1,colours:colours.Paper}],
 ['Night','Black and white',{radius:50,rim:0,width:80,height:48,gap:9,colours:['#000000','#ffffff','#ffffff']}]
].map(([name,description,opts])=>({name,description,...base,...opts}));
const variants=structuredClone(examples);
let active=0,px=16,pinned=null,light=false,sendTimer;
const frames=new Map(), sizes=[16,20,24,32,40,48,64,128,256];
const ranges=[['gap','Letter gap',2,20],['rim','Rim thickness',0,10],['width','Monogram width',60,90],['height','Letter height',35,65],['weight','Extra weight',0,3],['radius','Corner radius',0,50]];
const model=()=>variants[active];
function markup(v){
 const {svg,paths}=v.snapshot||master;
 if(v.source)return svg;
 const [bg,rim,ink]=v.colours, r=v.radius*10.24, inset=4, edge=inset+v.rim*10.24;
 const w=v.width*10.24,g=v.gap*10.24, sx=(w-g)/688,sy=v.height*10.24/364;
 const letters=paths.map((path,i)=>'<path d="'+path.replaceAll('&','&amp;').replaceAll('"','&quot;')+'" transform="translate('+(512+(i?g:-w)/2)+' '+(512-182*sy)+') scale('+sx+' '+sy+') translate('+(i?-524:-156)+' -330)"/>').join('');
 const shape=(e,c)=>'<rect x="'+e+'" y="'+e+'" width="'+(1024-e*2)+'" height="'+(1024-e*2)+'" rx="'+Math.max(0,r-e)+'" fill="'+c+'"/>';
 return '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1024 1024" width="1024" height="1024">'+(v.rim?shape(inset,rim):'')+shape(edge,bg)+'<g fill="'+ink+'" stroke="'+ink+'" stroke-linejoin="round" stroke-width="'+(v.weight*10.24)+'">'+letters+'</g></svg>';
}
function canvas(n){
 const c=document.createElement('canvas');c.width=c.height=n;
 c.style.width=c.style.height=n/devicePixelRatio+'px';return c;
}
function graphite(hex){
 if(!/^#[0-9a-f]{6}$/i.test(hex))return hex;
 const [r,g,b]=hex.slice(1).match(/../g).map(n=>parseInt(n,16)/255);
 const hi=Math.max(r,g,b),lo=Math.min(r,g,b),delta=hi-lo,l=(hi+lo)/2;
 if(!delta||hi!==b)return hex;
 const hue=240+60*(r-g)/delta,s=delta/(1-Math.abs(2*l-1));
 if(hue<185||hue>250||s<.08)return hex;
 return 'hsl(220 '+(s*6)+'% '+(l*100)+'%)';
}
function loadImage(svg){
 const img=new Image();
 img.src='data:image/svg+xml;charset=utf-8,'+encodeURIComponent(svg);
 return img.decode().then(()=>img);
}
function notice(text,error=false){
 $('source').textContent=text;$('source').classList.toggle('error',error);
}
async function readArtwork(svg,label,reset){
 const request=++loading;
 try{
  const doc=new DOMParser().parseFromString(svg,'image/svg+xml');
  if(doc.querySelector('parsererror')||doc.documentElement.localName!=='svg')throw Error('Invalid SVG');
  const paths=['letter-g','letter-s'].map(id=>doc.getElementById(id)?.getAttribute('d'));
  for(const part of doc.querySelectorAll('[data-theme-fill]'))part.setAttribute('fill',graphite(part.getAttribute('data-theme-fill')));
  const grey=new XMLSerializer().serializeToString(doc.documentElement);
  const [original,graph]=await Promise.all([loadImage(svg),loadImage(grey)]);
  if(request!==loading)return;
  master={svg,paths,grey};
  images.clear();images.set(svg,original);images.set(grey,graph);
  document.querySelector('main').inert=false;
  const adjustable=paths.every(Boolean);
  for(const b of $('variants').children)b.disabled=!adjustable&&b!==$('variants').firstChild;
  $('duplicate').disabled=!adjustable;
  if(reset||!adjustable)active=0;
  if(reset)variants[0]=structuredClone(examples[0]);
  await select(active);
  notice(label+(adjustable?'':' · Source preview only. GS controls need letter-g and letter-s paths.'));
 }catch(e){
  if(request===loading)notice('Unable to load '+label+'. '+(master?'Keeping the previous artwork.':'Choose another SVG.'),true);
 }
}
async function readIco(base64){
 const next=new Map();
 if(base64){
  const bytes=Uint8Array.from(atob(base64),c=>c.charCodeAt(0)),data=new DataView(bytes.buffer);
  for(let i=0;i<data.getUint16(4,true);i++){
   const k=6+i*16,off=data.getUint32(k+12,true),len=data.getUint32(k+8,true);
   next.set(bytes[k]||256,await createImageBitmap(new Blob([bytes.slice(off,off+len)],{type:'image/png'})));
  }
 }
 for(const bitmap of frames.values())bitmap.close();
 frames.clear();for(const [n,img] of next)frames.set(n,img);
 $('original').querySelector('[value=ico]').disabled=!frames.size;
 if(!frames.size&&$('original').value==='ico')$('original').value='default';
}
let gameImage;
function reference(id=$('original').value){
 if(id==='game')return {game:true};
 if(id==='web')return {source:true};
 if(id==='pinned')return pinned;
 return id==='ico'?{ico:true}:{source:true,resample:true,grey:id==='theme'};
}
function artwork(v,n){
 if(v.grey)return master.grey;
 const svg=markup(v);
 if(v.source||!v.pixel||v.resample||n>24)return svg;
 // Pixel-sized rectangles are an optical override in the small SVG frames.
 const gap=Math.max(1,Math.round(n*v.gap/100)),w=Math.max(5,Math.round((n*v.width/100-gap)/2)),h=Math.max(7,Math.round(n*v.height/100));
 const left=Math.floor((n-w*2-gap)/2),y=Math.floor((n-h)/2),t=Math.min(Math.floor((h-2)/3),Math.max(1,Math.round(n*(.085+v.weight/100)))),m=Math.floor((h-t)/2);
 let letters='';
 function rect(x,y,w,h){letters+='<rect x="'+x+'" y="'+y+'" width="'+w+'" height="'+h+'"/>'}
 for(let i=0;i<2;i++){
  const x=left+i*(w+gap);
  rect(x,y,w,t);rect(x,y+h-t,w,t);rect(x,y+t,t,(i?m:h-t)-t);
  const start=i?0:Math.floor(w*.45);
  rect(x+start,y+m,w-start,t);rect(x+w-t,y+m+t,t,h-m-2*t);
 }
 return svg.slice(0,svg.indexOf('<g fill='))+'<g fill="'+v.colours[2]+'" transform="scale('+(1024/n)+')">'+letters+'</g></svg>';
}
function draw(v,n){
 const c=canvas(n),ctx=c.getContext('2d');
 if(v.game){
  ctx.drawImage(gameImage,0,0,n,n);
 }else if(v.ico){
  const keys=[...frames.keys()].sort((a,b)=>a-b);
  ctx.imageSmoothingQuality='high';ctx.drawImage(frames.get(keys.find(size=>size>=n)||keys.at(-1)),0,0,n,n);
 }else if(v.resample&&n!==96){
  ctx.imageSmoothingQuality='high';ctx.drawImage(draw(v,96),0,0,n,n);
 }else ctx.drawImage(images.get(artwork(v,n)),0,0,n,n);
 return c;
}
async function render(){
 if(!master)return;
 const ticket=++revision;
 clearTimeout(sendTimer);
 const needed=new Set();
 const thumb=Math.round(36*devicePixelRatio);
 variants.forEach((v,i)=>{if(!$('variants').children[i].disabled)needed.add(artwork(v,thumb))});
 const ref=reference();
 needed.add(master.svg);
 needed.add(master.grey);
 if(!ref.ico&&!ref.game)needed.add(artwork(ref,px));
 for(const n of [...sizes,12,28,px,Math.round(devicePixelRatio*32),...[16,24,32].map(x=>Math.round(x*+$('scale').value))])
  needed.add(artwork(model(),n));
 const actions=['export','svg','png'];
 actions.forEach(id=>$(id).disabled=true);
 try{
  const decoded=await Promise.all([...needed].map(async svg=>[svg,images.get(svg)||await loadImage(svg)]));
  if(ticket!==revision)return;
  images.clear();for(const [svg,img] of decoded)images.set(svg,img);
  paint();
  actions.forEach(id=>$(id).disabled=false);
 }catch(e){if(ticket===revision)notice('Could not render this SVG. '+e.message,true)}
}
function zoom(v,title){
 const c=draw(v,px),box=document.createElement('div');box.className='zoom surface';
 const factor=Math.max(1,Math.floor(Math.min(144,($('pair').clientWidth/2-20))*devicePixelRatio/px));
 const size=Math.floor(Math.min(px*factor/devicePixelRatio,$('pair').clientWidth/2-20,190));
 box.innerHTML='<div class="pixels"><img alt=""></div><div class="bar"></div>';
 const img=box.querySelector('img');img.src=c.toDataURL();img.width=Math.floor(size);img.height=Math.floor(size);
 box.firstChild.style.setProperty('--pitch',size/px>=3?size/px+'px':'0px');
 const bar=box.lastChild;if(px<=40)bar.append(c);bar.append(title);return box;
}
function select(index){
 active=index;const v=model();document.querySelector('aside').classList.toggle('editing',!v.source);$('edits').hidden=v.source===true;$('sourceHint').hidden=!v.source;
 for(const [key] of ranges)$(key).value=v[key];
 for(const key of ['pixel','resample'])$(key).checked=v[key];
 return render();
}
function paint(){
 const v=model();$('pixel').disabled=v.resample;$('name').textContent=v.name;$('size').value=px;$('readout').textContent=px+' px';
 $('inspect').textContent=px+' px comparison';$('density').textContent=Math.round(devicePixelRatio*100)+'% display';
 $('status').textContent='';
 for(const [key] of ranges)$(key+'Value').textContent=v[key]+'%';
 v.colours.forEach((hex,i)=>{$('colour'+i).value=hex;$('hex'+i).textContent=hex.toUpperCase()});
 for(const [i,button] of [...$('variants').children].entries()){
  button.setAttribute('aria-pressed',i===active);if(button.disabled){button.firstChild.replaceChildren();continue}button.firstChild.replaceChildren(draw(variants[i],Math.round(36*devicePixelRatio)));
 }
 $('pair').replaceChildren(zoom(reference(),$('original').selectedOptions[0].text),zoom(v,v.name));
 $('icoInfo').textContent=frames.size?'On disk · '+frames.size+' PNG sizes':'ICO unavailable';
 for(const button of document.querySelectorAll('[data-ref]')){
  const id=button.dataset.ref;
  button.disabled=(id==='ico'&&!frames.size)||(id==='game'&&!gameImage);
  button.setAttribute('aria-pressed',$('original').value===id);
  const sample=button.querySelector('.sample');
  if(button.disabled)sample.replaceChildren();
  else sample.replaceChildren(draw(reference(id),16));
 }
 const scale=+$('scale').value, dims=[16,32,24,16].map(size=>Math.round(size*scale));
 ['titleIcon','toolIcon','taskIcon','trayIcon'].forEach((id,i)=>$(id).replaceChildren(draw(v,dims[i])));
 $('context').textContent='Title bar '+dims[0]+' px  ·  Toolbar '+dims[1]+' px  ·  Taskbar '+dims[2]+' px  ·  Tray '+dims[3]+' px';
 for(const button of $('strip').children){
  const n=+button.dataset.n;button.firstChild.replaceChildren(draw(v,n));button.setAttribute('aria-pressed',n===px);
 }
 $('brand').replaceChildren(draw(v,Math.round(devicePixelRatio*32)));
 $('png').textContent=px+' px PNG ↓';
 $('svg').title='Vector artwork without pixel overrides or resampling';
 document.querySelector('link[rel=icon]').href=draw(v,32).toDataURL();
 if(window.chrome?.webview){clearTimeout(sendTimer);sendTimer=setTimeout(()=>window.chrome.webview.postMessage(ico(v)),100)}
}
function makeButton(text,action,cls=''){
 const b=document.createElement('button');b.className=cls;b.textContent=text;b.onclick=action;return b;
}
function addVariant(v,i){
 const b=makeButton('',()=>select(i),'preset');b.innerHTML='<div></div><span>'+v.name+'<small>'+v.description+'</small></span>';$('variants').append(b);
}
function ico(v){
 const pngs=sizes.map(n=>atob(draw(v,n).toDataURL().split(',')[1]));
 let pos=6+16*sizes.length;
 const bytes=new Uint8Array(pos+pngs.reduce((total,p)=>total+p.length,0)),data=new DataView(bytes.buffer);
 data.setUint16(2,1,true);data.setUint16(4,sizes.length,true);
 pngs.forEach((p,i)=>{
  const k=6+i*16;bytes[k]=bytes[k+1]=sizes[i]%256;
  data.setUint16(k+4,1,true);data.setUint16(k+6,32,true);data.setUint32(k+8,p.length,true);data.setUint32(k+12,pos,true);
  for(let j=0;j<p.length;j++)bytes[pos++]=p.charCodeAt(j);
 });
 let raw='';for(let i=0;i<bytes.length;i+=8192)raw+=String.fromCharCode(...bytes.subarray(i,i+8192));
 return btoa(raw);
}
function download(ext,url){
 const a=document.createElement('a');a.href=url;a.download='GS-'+model().name.replaceAll(' ','-')+(ext==='png'?'-'+px:'')+'.'+ext;a.click();
 $('status').textContent=ext==='svg'?'Vector only, without raster overrides.':ext==='ico'?'Nine sizes from 16 to 256 px.':'PNG at the inspected size.';
}
async function inspectGame(file){
 const button=document.querySelector('[data-ref=game]');
 const option=$('original').querySelector('[value=game]');
 $('gameOpen').disabled=true;
 try{
  // Only read the published head. Never navigate to the game or execute its scripts.
  const text=await file.slice(0,1024*1024).text();
  const end=text.indexOf('<script type="application/json" id="gamestudio-bundle">');
  if(end<0)throw Error('No Studio game header in the first 1 MiB.');
  const head=text.slice(0,end);
  const match=head.match(/<link rel="icon" href="data:image\/svg\+xml,([^"]*)">/);
  if(!match)throw Error(head.includes('rel="icon"')?'Unsupported icon format.':'No embedded favicon.');
  gameImage=await loadImage(decodeURIComponent(match[1]));
  $('gameName').textContent=file.name;
  $('gameInfo').textContent='Read only · Try Light surfaces for dark icons.';
  $('original').value='game';
 }catch(error){
  gameImage=null;
  if($('original').value==='game')$('original').value='theme';
  $('gameInfo').textContent=file.name+' · '+(error.name==='Error'?error.message:'Unreadable SVG.');
 }finally{
  button.hidden=option.hidden=!gameImage;
  button.style.display=gameImage?'flex':'none';
  $('gameOpen').disabled=false;
  await render();
 }
}
async function init(){
 for(const button of document.querySelectorAll('[data-ref]')){
  button.onclick=()=>{$('original').value=button.dataset.ref;render()};
 }
 $('gameOpen').onclick=()=>$('gameFile').click();
 $('gameFile').onchange=async()=>{
  const file=$('gameFile').files[0];
  $('gameFile').value='';
  if(file)await inspectGame(file);
 };
 const link=document.createElement('link');link.rel='icon';document.head.append(link);
 if(window.chrome?.webview)$('mode').textContent='Live window · Taskbar · Tray';
 variants.forEach(addVariant);
 $('original').querySelector('[value=ico]').disabled=true;
 for(const [key,text,min,max] of ranges){
  const label=document.createElement('label');label.className='control';
  label.innerHTML=text+'<output id="'+key+'Value"></output><input id="'+key+'" type="range" min="'+min+'" max="'+max+'">';
  $('controls').append(label);$(key).oninput=()=>{model()[key]=+$(key).value;render()};
 }
 for(const key of ['pixel','resample'])$(key).onchange=()=>{model()[key]=$(key).checked;render()};
 for(const [name,list] of Object.entries(colours))$('palette').append(makeButton(name,()=>{model().colours=[...list];render()}));
 ['Fill','Rim','Letters'].forEach((text,i)=>{
  const label=document.createElement('label');label.className='swatch';label.innerHTML='<input type="color" id="colour'+i+'">'+text+'<code id="hex'+i+'"></code>';
  $('colours').append(label);$('colour'+i).oninput=()=>{model().colours[i]=$('colour'+i).value;render()};
 });
 for(const n of [12,16,20,24,28,32,40,48,64]){
  const b=makeButton('',()=>{px=n;render()},'size surface');b.dataset.n=n;b.innerHTML='<div></div>'+n;$('strip').append(b);
 }
 $('grid').onchange=()=>$('pair').classList.toggle('grid',$('grid').checked);
 $('light').onclick=()=>{light=!light;document.body.classList.toggle('light',light);$('light').textContent=light?'Dark surfaces':'Light surfaces'};
 $('scale').onchange=$('original').onchange=render;
 $('size').oninput=()=>{px=+$('size').value;render()};
 $('pin').onclick=()=>{pinned=structuredClone({...model(),snapshot:master});if(!$('pinned'))$('original').insertAdjacentHTML('beforeend','<option id="pinned" value="pinned"></option>');$('pinned').textContent='Pinned · '+model().name;$('original').value='pinned';render()};
 $('duplicate').onclick=()=>{let copy=structuredClone(model());if(copy.source){copy=structuredClone(examples[1]);copy.resample=model().resample}copy.description='Custom';copy.name='Copy '+(variants.length-6);examples.push(structuredClone(copy));variants.push(copy);addVariant(copy,variants.length-1);select(variants.length-1)};
 $('reset').onclick=()=>{variants[active]=structuredClone(examples[active]);select(active)};
 $('export').onclick=()=>download('ico','data:image/x-icon;base64,'+ico(model()));
 $('png').onclick=()=>download('png',draw(model(),px).toDataURL());
 $('svg').onclick=()=>download('svg','data:image/svg+xml;charset=utf-8,'+encodeURIComponent(markup(model())));
 $('original').querySelector('[value=ico]').disabled=true;
 $('export').disabled=true;
 $('open').onclick=()=>$('file').click();
 $('file').onchange=async()=>{
  const f=$('file').files[0];if(!f)return;
  watching=false;
  await readArtwork(await f.text(),f.name+' · Local file',true);
  $('file').value='';
 };
 if(host){
  $('reload').hidden=false;
  host.addEventListener('message',async e=>{
   if(!watching)return;
   if(e.data.error){notice(e.data.error,true);return}
   if(e.data.ico!==undefined){
    try{await readIco(e.data.ico)}catch{await readIco(null)}
   }
   if(!watching)return;
   if(e.data.svg)await readArtwork(e.data.svg,'Assets / game-studio.svg · Live',e.data.reset);
   else render();
  });
  $('reload').onclick=()=>{watching=true;host.postMessage('load')};
  $('reload').click();
  setInterval(()=>{if(watching)host.postMessage('poll')},1500);
 }else{
  notice('Open game-studio.svg from the Assets folder or choose another SVG.');
  if(location.protocol!=='file:'){
   const result=await fetch('../../Assets/game-studio.svg');
   if(result.ok)await readArtwork(await result.text(),'game-studio.svg',true);
  }
 }
 window.addEventListener('resize',()=>render());
}
init().catch(err=>notice(err.message,true));
