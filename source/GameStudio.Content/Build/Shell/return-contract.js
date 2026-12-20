import {applySearchReplace} from './search-replace.js';
import {applyV4a} from './v4a.js';

// Routing is trusted host metadata; agents return edit text with an optional history label.
export function validateReturnDiff(bundle,diff) {
  if(!diff||typeof diff.diffId!=='string'||!/^diff-[A-Za-z0-9_-]+$/.test(diff.diffId)||typeof diff.patch!=='string')throw new Error('A routed patch response is required.');
  // Both self-identifying readers remain active for replies to existing requests.
  try{
    return diff.patch.replace(/^\uFEFF+/,'').startsWith('*** Begin Patch')?applyV4a(bundle,diff.patch):applySearchReplace(bundle,diff.patch);
  }catch(error){
    if(error.diffDiagnostic)error.message+=' Validation stopped at this error; additional issues may remain.';
    throw error;
  }
}

// A local inbox is explicitly scoped by the user; automatic discovery still requires its known UID.
export function inboxPatch(text){
  const normalized=text.replace(/^\uFEFF+/,'').replace(/\r\n/g,'\n');
  if(!normalized.startsWith('GAMESTUDIO_DIFF_BEGIN'))return text;
  const first=/^GAMESTUDIO_DIFF_BEGIN:([A-Za-z0-9_-]{1,96})\n/.exec(normalized);
  if(first){
    const end='GAMESTUDIO_DIFF_END:'+first[1],at=normalized.lastIndexOf('\n'+end);
    if(at>=first[0].length&&/^\n?$/.test(normalized.slice(at+1+end.length)))return normalized.slice(first[0].length,at+1);
  }
  throw Object.assign(new Error('The patch file needs complete matching GAMESTUDIO_DIFF_BEGIN and GAMESTUDIO_DIFF_END lines.'),{contentRejected:true});
}
