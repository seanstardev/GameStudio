// Only trusted, embedded Host modules are imported. The game is input data.
const sizeOf=text=>new TextEncoder().encode(text).length;
self.onmessage=async event=>{
 try{
  const runtime=await import(await moduleUrl('publisher-assets.js'));
  const {createPublishingTools}=await import(await moduleUrl('publishing-tools.mjs'));
  const {bytes,report}=await createPublishingTools(runtime).publish(event.data);
  const html=new TextDecoder().decode(bytes);
  const bundle=bundleInfo(html);
  self.postMessage({total:bytes.length,hash:report.hash,encoded:bundle.base64,
   compressed:bundle.gzip,original:bundle.decoded,outer:bytes.length-bundle.stored});
 }catch(error){
  self.postMessage({error:error.code||'publish-failed'});
 }
};
