import {test} from 'node:test';
import assert from 'node:assert/strict';
import {parseSearchReplace,applySearchReplaceText,SOURCE_HELP} from '../search-replace.js';
import {parseV4a,applyV4aText} from '../v4a.js';
test('both formats tell agents to use supplied sources and ask only if needed',()=>{
 const aider=parseSearchReplace('x.js\n<<<<<<< SEARCH\nmissing\n=======\nnew\n>>>>>>> REPLACE\n')[0];
 const v4a=parseV4a('*** Begin Patch\n*** Update File: x.js\n@@\n-missing\n+new\n*** End Patch\n')[0];
 const anchored=parseV4a('*** Begin Patch\n*** Update File: x.js\n@@ missing anchor\n-old\n+new\n*** End Patch\n')[0];
 for(const work of [()=>applySearchReplaceText('current\n',aider),()=>applyV4aText('current\n',v4a),()=>applyV4aText('current\n',anchored)]){
  assert.throws(work,error=>{
   assert.ok(error.message.includes(SOURCE_HELP));assert.match(error.message,/ask for sources only if you need them/);
   assert.doesNotMatch(error.message,/Request the current document|request current source/);return true;
  });
 }
});
