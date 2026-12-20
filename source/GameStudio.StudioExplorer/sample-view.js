// Only the bundled examples can enter these viewers. No workspace HTML is executed.
let sampleDisplay=null;
let releaseSampleView=()=>{};
function renderSampleView(file){
 const content=$('content'),stage=element('div','sample-stage');
 const title=file.indexLabel||file.name;
 content.replaceChildren(stage);
 const actions=$('read-mode').closest('.doc-actions');
 actions.hidden=!!file.media;
 let dispose=()=>{};
 releaseSampleView=()=>{
  dispose();
  actions.hidden=false;
  $('view-mode').hidden=true;
  $('view-mode').onclick=null;
  sampleDisplay=null;
  releaseSampleView=()=>{};
 };
 if(file.media){
  renderFacts(file);
  if(file.media==='model'){
   dispose=showSampleShip(stage,file.url);
   return;
  }
  const media=element(file.media==='image'?'img':file.media);
  if(file.media==='image')media.alt=title;
  else{
   media.controls=true;
   media.setAttribute('aria-label',title);
   media.preload='metadata';
   if(file.media==='video'){
    media.playsInline=true;
    media.loop=true;
   }
   dispose=()=>media.pause();
  }
  media.src=file.url;
  stage.append(media);
  return;
 }
 const lines=file.text.split('\n');
 renderFacts(file,lines,lines.length-Number(lines.at(-1)===''));
 const source=element('pre','raw');
 content.append(source);
 const view=$('view-mode');
 view.hidden=false;
 view.onclick=()=>sampleDisplay('view');
 let current;
 sampleDisplay=mode=>{
  if(current===mode)return;
  current=mode;
  state.raw=mode==='raw';
  file.sampleMode=mode;
  for(const key of ['view','read','raw'])$(key+'-mode').setAttribute('aria-pressed',String(mode===key));
  stage.hidden=mode!=='view';
  source.hidden=mode==='view';
  releaseGutter();
  stopColouring();
  if(mode==='view'){
   if(!stage.firstChild)mountSampleGame(stage,file,title);
   return;
  }
  source.removeAttribute('data-lines');
  source.className=state.raw?'raw raw-text':'raw';
  source.textContent=file.text;
  if(!state.raw)decorateSource(source,lines,'html');
 };
 sampleDisplay(state.raw?'raw':file.sampleMode==='read'?'read':'view');
}

// The packaged GLB is a single unindexed triangle mesh with per-vertex colours.
// Draw only when the size or camera changes.
function showSampleShip(stage,url){
 const bytes=Uint8Array.from(atob(url.split(',')[1]),c=>c.charCodeAt(0));
 const length=new DataView(bytes.buffer).getUint32(12,true);
 const model=JSON.parse(new TextDecoder().decode(bytes.subarray(20,20+length)));
 const attributes=model.meshes[0].primitives[0].attributes;
 function attribute(index,Type,width){
  const accessor=model.accessors[index],view=model.bufferViews[accessor.bufferView];
  return new Type(bytes.buffer,28+length+(view.byteOffset||0),width*accessor.count);
 }
 const points=attribute(attributes.POSITION,Float32Array,3);
 const colours=attribute(attributes.COLOR_0,Uint8Array,4);
 const canvas=element('canvas');
 const hint=element('span','orbit-hint','Drag or use arrow keys to rotate');
 canvas.tabIndex=0;
 canvas.setAttribute('aria-label','Spaceship. '+hint.textContent);
 stage.append(canvas,hint);
 const ctx=canvas.getContext('2d');
 let yaw=-.44,pitch=.22,drag,frame;
 let image,depth;
 function paint(){
  frame=0;
  // Limit the raster to a square around the model, even on wide monitors.
  const size=Math.min(1280,Math.round(Math.min(stage.clientWidth,stage.clientHeight)*2));
  if(!size)return;
  if(image?.width!==size){
   canvas.width=canvas.height=size;
   image=ctx.createImageData(size,size);
   depth=new Float32Array(size*size);
  }
  image.data.fill(0);
  depth.fill(-Infinity);
  const scale=size*.25;
  const c=Math.cos(yaw),s=Math.sin(yaw),u=Math.cos(pitch),v=Math.sin(pitch);
  function rotate(i){
   const x=points[i],y=points[i+1],z=points[i+2],d=z*c-x*s;
   return {x:size/2+(x*c+z*s)*scale,y:size/2-(y*u-d*v)*scale,z:(d*u+y*v)*scale};
  }
  for(let i=0;i<points.length;i+=9){
   const k=i/3*4;
   drawShipTriangle(image,depth,rotate(i),rotate(i+3),rotate(i+6),colours.subarray(k,k+3));
  }
  ctx.putImageData(image,0,0);
 }
 function draw(){if(!frame)frame=requestAnimationFrame(paint);}
 function orbit(dx,dy){yaw+=dx;pitch=Math.max(-1.5,Math.min(1.5,pitch+dy));draw();}
 canvas.onpointerdown=e=>{
  if(e.button!==0)return;
  canvas.setPointerCapture(e.pointerId);
  drag=e;
 };
 canvas.onpointermove=e=>{
  if(!drag||drag.pointerId!==e.pointerId)return;
  orbit((e.clientX-drag.clientX)*.01,(e.clientY-drag.clientY)*.01);
  drag=e;
 };
 canvas.onlostpointercapture=()=>{drag=null;};
 canvas.onkeydown=e=>{
  const delta={ArrowLeft:[-.15,0],ArrowRight:[.15,0],ArrowUp:[0,-.15],ArrowDown:[0,.15]}[e.key];
  if(delta){e.preventDefault();orbit(...delta);}
 };
 const observer=new ResizeObserver(draw);
 observer.observe(stage);
 return ()=>{observer.disconnect();cancelAnimationFrame(frame);};
}

// Resolve visibility per pixel. The fins, hull and porthole intersect, so
// sorting whole triangles by their average depth leaves holes during rotation.
function drawShipTriangle(image,depth,a,b,c,colour){
 const {width,height,data}=image;
 const x1=b.x-a.x,y1=b.y-a.y,z1=b.z-a.z;
 const x2=c.x-a.x,y2=c.y-a.y,z2=c.z-a.z;
 const area=x1*y2-y1*x2;
 if(area>=0)return; // Back face in canvas coordinates.
 const nx=y1*z2-z1*y2,ny=z1*x2-x1*z2;
 const light=.57+.53*Math.max(0,(.45*nx+.62*ny-.64*area)/Math.hypot(nx,ny,area));
 const red=colour[0]*light,green=colour[1]*light,blue=colour[2]*light;
 const left=Math.max(0,Math.ceil(Math.min(a.x,b.x,c.x)));
 const right=Math.min(width-1,Math.floor(Math.max(a.x,b.x,c.x)));
 const top=Math.max(0,Math.ceil(Math.min(a.y,b.y,c.y)));
 const bottom=Math.min(height-1,Math.floor(Math.max(a.y,b.y,c.y)));
 for(let y=top;y<=bottom;y++){
  for(let x=left;x<=right;x++){
   const u=((x-a.x)*y2-(y-a.y)*x2)/area;
   const v=((y-a.y)*x1-(x-a.x)*y1)/area;
   if(u<0||v<0||u+v>1)continue;
   const z=a.z+u*z1+v*z2;
   const pixel=y*width+x;
   if(z<=depth[pixel])continue;
   depth[pixel]=z;
   const k=4*pixel;
   data[k]=red;data[k+1]=green;data[k+2]=blue;data[k+3]=255;
  }
 }
}
