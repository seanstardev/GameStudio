import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {test} from 'node:test';
import vm from 'node:vm';

const sample=name=>readFileSync(new URL('../Samples/'+name,import.meta.url));
const page=readFileSync(new URL('../../../StudioExplorer.html',import.meta.url),'utf8');
const embedded=name=>JSON.parse(page.match(new RegExp('const '+name+'=(.*?);\\r?\\n'))[1]);

test('offline media previews use the same bytes as the attachment sizes',()=>{
 const media=embedded('sampleMedia');
 for(const [name,type] of Object.entries({'island.png':'image/png','jump.wav':'audio/wav','walk.webm':'video/webm','ship.glb':'model/gltf-binary'})){
  const file=media[name],bytes=sample(name);
  assert.equal(file.name,name);
  assert.equal(file.size,bytes.length);
  assert.equal(file.media,type.split('/')[0]);
  assert.equal(file.url,'data:'+type+';base64,'+bytes.toString('base64'));
 }
});

test('the text and playable HTML samples retain their source',()=>{
 const text=embedded('sampleText');
 const source=name=>sample(name).toString('utf8').replaceAll('\r\n','\n');
 for(const name of ['movement.txt','palette.json'])assert.equal(text[name],source(name));
 assert.equal(embedded('exampleGame').html,source('three.html'));
});

test('the bundled GLB matches the mesh layout used by the sample viewer',()=>{
 const bytes=sample('ship.glb');
 assert.equal(bytes.toString('ascii',0,4),'glTF');
 assert.equal(bytes.readUInt32LE(4),2);
 assert.equal(bytes.readUInt32LE(8),bytes.length);
 const end=20+bytes.readUInt32LE(12);
 const model=JSON.parse(bytes.toString('utf8',20,end));
 assert.equal(bytes.readUInt32LE(end),bytes.length-end-8);
 const mesh=model.meshes[0].primitives[0];
 assert.equal(mesh.mode??4,4);
 assert.equal(mesh.indices,undefined);
 const position=model.accessors[mesh.attributes.POSITION],colour=model.accessors[mesh.attributes.COLOR_0];
 assert.ok(position.count>0&&position.count%3===0);
 assert.equal(position.count,colour.count);
 for(const [attr,type,component,width] of [[position,'VEC3',5126,12],[colour,'VEC4',5121,4]]){
  assert.equal(attr.type,type);
  assert.equal(attr.componentType,component);
  const view=model.bufferViews[attr.bufferView];
  assert.equal(view.byteLength,width*attr.count);
  assert.ok((view.byteOffset??0)+view.byteLength<=model.buffers[0].byteLength);
 }
});

test('crossing model faces resolve per pixel regardless of draw order',()=>{
 const source=readFileSync(new URL('../sample-view.js',import.meta.url),'utf8');
 const draw=vm.runInNewContext(source+'\ndrawShipTriangle');
 const red=[255,0,0],blue=[0,0,255];
 function render(order){
  const image={width:9,height:9,data:new Uint8ClampedArray(9*9*4)};
  const depth=new Float32Array(9*9).fill(-Infinity);
  for(const colour of order){
   const slope=colour===red?1:-1;
   draw(image,depth,{x:0,y:0,z:-3*slope},{x:0,y:8,z:-3*slope},{x:8,y:0,z:5*slope},colour);
  }
  return image.data;
 }
 const pixels=render([red,blue]);
 // The faces meet at x=3. Only the nearer colour should appear on either side.
 for(const x of [1,5]){
  const offset=4*(9+x);
  assert.ok(pixels[offset+(x===1?2:0)]>0);
  assert.equal(pixels[offset+(x===1?0:2)],0);
  assert.deepEqual(pixels.slice(offset,offset+4),render([blue,red]).slice(offset,offset+4));
 }
});
