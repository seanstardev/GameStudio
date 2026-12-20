// Pure composition. Hosts supply the selected template text and attachment metadata.
// Only the host writes files, allocates real routing IDs or posts to an agent.
const multipartReading = 'Read all relevant numbered parts in ascending filename order. '
  + 'The source index and each continuation identify the original path and first/last part. '
  + 'Return normal patches against original document paths, never attachment names or part-relative line numbers. '
  + 'Prefer separate valid edits on either side of a boundary; read neighbouring parts for context. '
  + 'A part ending is not document EOF. Do not copy headings, fences or source-part metadata into patches.\n';

export function formatName(format) {
  switch (format) {
    case 'aider': return 'Aider SEARCH/REPLACE';
    case 'aider-explicit': return 'Aider Explicit';
    case 'v4a': return 'OpenAI V4A (apply_patch)';
    default: throw new Error('Unknown patch format.');
  }
}

// Carry half-open UTF-16 ranges through template edits. Only Explorer requests
// the side data. No marker characters or extra fields enter the outgoing packet.
function promptPart(text,kind) {
  return {text,ranges:kind && text.length ? [{start:0,end:text.length,kind}] : []};
}

function slicePart(part,start,end) {
  const ranges=[];
  for (const r of part.ranges) {
    const lo=Math.max(start,r.start),hi=Math.min(end,r.end);
    if (hi>lo) ranges.push({start:lo-start,end:hi-start,kind:r.kind});
  }
  return {text:part.text.slice(start,end),ranges};
}

function appendPart(target,part) {
  const offset=target.text.length;
  for (const {start,end,kind} of part.ranges)
    target.ranges.push({start:offset+start,end:offset+end,kind});
  target.text+=part.text;
}

// A replacement can itself contain fields, e.g. a routing ID inside patch rules.
function replaceParts(part,pattern,replacement) {
  const result=promptPart('');
  let cursor=0;
  for (const match of part.text.matchAll(pattern)) {
    appendPart(result,slicePart(part,cursor,match.index));
    appendPart(result,replacement(match));
    cursor=match.index+match[0].length;
  }
  appendPart(result,slicePart(part,cursor,part.text.length));
  return result;
}

function substitute(part,values) {
  return replaceParts(part,/\{\{([^{}\r\n]+)\}\}/g,([marker,key])=>{
    if (!Object.hasOwn(values,key)) throw new Error('Unknown or missing prompt placeholder: '+marker);
    const value=values[key];
    if (typeof value==='string') return promptPart(value);
    if (typeof value?.text!=='string') throw new Error('Unknown or missing prompt placeholder: '+marker);
    return value;
  });
}

function chatAndInstructions(template,screenshot,values,trace) {
  const body=replaceParts(template,/\{\{#SCREENSHOT\}\}([\s\S]*?)\{\{\/SCREENSHOT\}\}/g,
    ([,text])=>promptPart(screenshot?text:'',trace && 'screenshot'));
  const section=/^## Chat message\r?\n([\s\S]*?)(?=^## |(?![\s\S]))/gm;
  const match=body.text.matchAll(section).next().value;
  const chat=match?.[1].trim();
  if (!chat) throw new Error('The prompt template has no Chat message section.');
  const start=match.index+match[0].length-match[1].trimStart().length;
  const launch=substitute(slicePart(body,start,start+chat.length),values);
  const instructions=substitute(replaceParts(body,section,()=>promptPart('')),values);
  if (trace) {
    trace.launch=launch.ranges;
    trace.instructions=instructions.ranges;
  }
  return {launch:launch.text,instructions:instructions.text};
}

// Match the escaping of the original Studio reference-file list, including non-BMP names.
function referenceName(name) {
  return JSON.stringify(name).replace(/\\"|[\u007f-\uffff<>&'+\x60]/g,
    c=>'\\u'+c.charCodeAt(c.length-1).toString(16).toUpperCase().padStart(4,'0'));
}

export function composeRequest(input,trace) {
  const mark=(text,kind)=>promptPart(text,trace && kind);
  const {mode,task,id,format,uploadId,template,screenshot,creation,prototype,
    sources=[],extras=[],multipart=false} = input;
  if (typeof task !== 'string') throw new Error('A request needs a task.');
  const snap = screenshot ? ['screenshot-'+uploadId+'.png'] : [];
  if (mode==='prompt') {
    if (trace) { trace.launch=mark(task,'task').ranges; trace.instructions=[]; }
    return {launch:task,instructions:'',files:[...extras,...snap]};
  }
  if (mode==='resource') {
    if (!/^resource-[a-f0-9]{32}$/.test(id)) throw new Error('Invalid resource request ID.');
    return {...chatAndInstructions(promptPart(template),screenshot,{TASK:mark(task,'task'),RESOURCE_ID:mark(id,'task')},trace),files:['instruction.txt',...snap]};
  }
  if (mode!=='project' || !/^[a-zA-Z0-9_-]{1,96}$/.test(id) || !/^[a-f0-9]{12}$/.test(uploadId))
    throw new Error('Invalid project request identity.');
  const inventory=input.inventory ?? input.corpus?.match(/# File inventory\n\n([\s\S]*?)\nShared Game Studio reference:/)?.[1];
  if (!inventory) throw new Error('The prepared source inventory is unavailable.');
  if (!sources.length || (!multipart && sources.length!==1)) throw new Error('Missing project attachments.');
  const instructionName='instruction-'+uploadId+'.txt';
  const sourceLabel=sources[0].name+(sources.length>1?' through '+sources.at(-1).name:'');
  const material=prototype ? prototype.name+(prototype.entries.length>1?
    ' (archive entries: '+prototype.entries.join(', ')+')':'') : '';
  const requestTask=creation ? substitute(promptPart(creation),{
    PROJECT_SOURCE_NAME:sourceLabel, USER_GAME_BRIEF:mark(task,'task'), STARTING_POINT_ATTACHMENTS:mark(material,'resource'),
    USER_REQUESTED_CHANGES_OR_PRESERVE_DEFAULT:task.trim()?mark(task,'task'):'No additional changes. Preserve the supplied prototype.'
  }) : mark(task,'task');
  const syntax=input.common ? input.common.replaceAll('{{AIDER_ENCODING}}',()=>input.syntax) : input.syntax;
  const formatted=replaceParts(promptPart(template),/\{\{PATCH_FORMAT\}\}/g,()=>mark(formatName(format),'format'));
  const prompt=replaceParts(formatted,/\{\{PATCH_SYNTAX\}\}/g,()=>mark(String(syntax),'format'));
  const result=chatAndInstructions(prompt,screenshot,{
    DIFF_ID:mark(id,'task'),TASK:requestTask,RESOURCE_INVENTORY:inventory,UPLOAD_ID:uploadId,
    INSTRUCTION_NAME:instructionName,SCREENSHOT_NAME:mark('screenshot-'+uploadId+'.png','screenshot'),PROJECT_SOURCE_NAME:sourceLabel,
    ATTACHMENT_LIST:sources.map(item=>'- '+item.name+' ('+item.bytes+' bytes)').join('\n'),
    MULTIPART_READING:multipart?multipartReading:''
  },trace);
  if (extras.length) {
    const references=promptPart('\n\nThe following reference files also belong to this upload. Use them as supporting material.\n[');
    extras.forEach((name,i)=>{
      if (i) references.text+=',';
      appendPart(references,mark(referenceName(name),trace?.extraKinds?.[i] || 'resource'));
    });
    references.text+=']';
    const launch={text:result.launch,ranges:trace?.launch || []};
    appendPart(launch,references);
    result.launch=launch.text;
  }
  return {...result,files:[instructionName,...sources.map(item=>item.name),...(prototype?[prototype.name]:[]),...snap,...extras]};
}
