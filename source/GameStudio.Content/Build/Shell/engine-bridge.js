import * as runtime from './publisher-assets.js';
import {createPublishingTools} from './publishing-tools.mjs';

const tools=createPublishingTools(runtime);

chrome.webview.addEventListener('message',async ({data})=>{
  const {id,job}=JSON.parse(data);
  let result;
  try{
    if(['publish','write','validate','format','records','source','request'].includes(job.kind))result=await tools.processDocument(job.kind,job.input);
    else if(job.kind==='read'||job.kind==='catalog')result=await tools.readDocument(job.kind,job.input);
    else if(job.kind==='user'||job.kind==='data-plan')result=await tools.planReply(job.input);
    else result='rejected';
  }
  catch(error){result=error.stage==='open'||error.code||error instanceof RangeError?'invalid':'rejected';}
  chrome.webview.postMessage(id+'|'+result);
});
chrome.webview.postMessage('ready/1');
