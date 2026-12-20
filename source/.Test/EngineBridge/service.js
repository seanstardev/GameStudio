// Only build-time library code runs in this document. No game navigation.
const tools=createPublishingTools(runtime);
const version='engine-probe/1';
const encode=new TextEncoder();
const decode=new TextDecoder('utf-8',{fatal:true});
let generation;

async function run(method,input) {
  switch(method){
    case 'hello':
      if(!crypto.subtle || !globalThis.CompressionStream) throw Error('Missing browser services');
      return version;
    case 'plan': return tools.plan(input);
    case 'inspect': return tools.inspect(encode.encode(input));
    case 'publish': {
      const {bytes,report}=await tools.publish(encode.encode(input.html),input.data);
      return {html:decode.decode(bytes),hash:report.hash,gameUid:report.gameUid,data:report.data};
    }
    case 'echo': return input;
    case 'delay': await new Promise(resolve=>setTimeout(resolve,100)); return input;
    default: throw Error('Unknown operation');
  }
}

globalThis.engineRequest=async ({epoch,id,method,input})=>{
  if(method==='hello' && generation===undefined) generation=epoch;
  if(epoch!==generation) return;
  const start=performance.now();
  let reply;
  try { reply={value:await run(method,input)}; }
  catch(e){reply={error:e.code??e.message};}
  invokeCSharpAction(JSON.stringify({epoch,id,ms:performance.now()-start,...reply}));
};
