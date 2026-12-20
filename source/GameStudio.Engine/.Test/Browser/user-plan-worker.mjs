import {tools} from './publisher-fixtures.mjs';
import {createInterface} from 'node:readline';

for await (const line of createInterface({input:process.stdin})) {
  try {
    const job = JSON.parse(line);
    if (['publish','write','validate','format','records','source','request'].includes(job.kind)) {
      console.log(JSON.stringify(await tools.processDocument(job.kind,job.input)));
      continue;
    }
    if (job.kind === 'read' || job.kind === 'catalog') {
      console.log(await tools.readDocument(job.kind,job.input));
      continue;
    }
    console.log(await tools.planReply(job));
  } catch (error) {
    if (error.stage==='open') console.log('invalid');
    else console.log(JSON.stringify({action:error.code,currentRevision:error.currentRevision}));
  }
}
