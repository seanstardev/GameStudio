// Game Studio SDK — framework-owned implementation; game code uses its public interfaces.
export const MODE_CHANNEL='gamestudio.mode/v1';
export const isMode=value=>value==='published'||value==='editor';
export function readModeMessage(text,sessionId){
 if(typeof text!=='string'||text.length>4096)return null;
 let value;try{value=JSON.parse(text);}catch{return null;}
 if(!value||value.channel!==MODE_CHANNEL||value.sessionId!==sessionId||typeof value.requestId!=='string'||!/^[a-zA-Z0-9_-]{1,80}$/.test(value.requestId)||!isMode(value.mode))return null;
 const fields={request:['mode'],ready:['mode','accepted','reason'],result:['mode','accepted','reason']};
 if(!Object.hasOwn(fields,value.action)||Object.keys(value).some(key=>!['channel','sessionId','requestId','action',...fields[value.action]].includes(key)))return null;
 if(value.action!=='request'){
  if(typeof value.accepted!=='boolean')return null;
  if(value.accepted&&Object.hasOwn(value,'reason'))return null;
  if(!value.accepted&&(typeof value.reason!=='string'||!value.reason.trim()||value.reason.length>500))return null;
 }
 return value;
}
