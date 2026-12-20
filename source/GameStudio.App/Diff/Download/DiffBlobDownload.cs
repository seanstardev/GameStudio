namespace GameStudio.App
{
    internal static class DiffBlobDownload
    {
        public const string Script = """
            async config => {
              const key='__gameStudioArtifactDownload';
              if(config.mode==='stop'){
                if(window[key]?.id===config.id){window[key].controller.abort();delete window[key];}
                return {ok:true};
              }
              const controller=new AbortController(),state={id:config.id,controller};
              window[key]?.controller.abort();window[key]=state;
              const timer=setTimeout(()=>controller.abort(),20000);
              try{
                const url=new URL(config.url,location.href);
                if(!['blob:','data:'].includes(url.protocol))return {ok:false,category:'unsupported'};
                if(url.protocol==='blob:'&&url.origin!==location.origin)return {ok:false,category:'origin'};
                const response=await fetch(url.href,{signal:controller.signal,credentials:'omit'});
                if(!response.ok)return {ok:false,category:'http'};
                const reader=response.body.getReader(),decoder=new TextDecoder('utf-8',{fatal:true});let bytes=0,text='';
                try{
                  while(true){const part=await reader.read();if(part.done)break;bytes+=part.value.byteLength;if(bytes>2097152)throw new Error('limit');text+=decoder.decode(part.value,{stream:true});}
                  text+=decoder.decode();return {ok:true,text,bytes,status:response.status,contentType:response.headers.get('content-type')?.split(';',1)[0]||null};
                }finally{await reader.cancel().catch(()=>{});}
              }catch{return {ok:false,category:'unavailable'};}
              finally{clearTimeout(timer);if(window[key]===state)delete window[key];}
            }
            """;
    }
}
