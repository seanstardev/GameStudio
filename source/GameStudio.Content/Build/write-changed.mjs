import fs from 'node:fs';
import {randomUUID} from 'node:crypto';
import path from 'node:path';

export function writeChanged(file, text) {
  if (fs.existsSync(file) && fs.readFileSync(file).equals(Buffer.from(text))) return;
  fs.mkdirSync(path.dirname(file),{recursive:true});
  const temp = file+'.'+randomUUID()+'.tmp';
  try {
    fs.writeFileSync(temp,text,{flag:'wx'});
    fs.renameSync(temp,file);
  } finally {
    fs.rmSync(temp,{force:true});
  }
}
