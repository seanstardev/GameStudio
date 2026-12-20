import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import {DEFAULT_THEME,readTheme,WrapperTheme} from '../wrapper-theme.js';

const packet=(version=1,name='Forest')=>({name,version,colours:{'#020617':'#102030','#0f172aef':'#112233ef'}});
function root(){
 const values=new Map();
 return {dataset:{},style:{setProperty:(key,value)=>values.set(key,value),removeProperty:key=>values.delete(key)},values};
}
test('theme snapshots validate, normalize and copy without retaining mutable callers',()=>{
 const original=packet();original.colours['#AABBCC']='#223344';const theme=readTheme(original);
 original.colours['#020617']='#ffffff';original.name='changed';
 assert.equal(theme.name,'Forest');assert.equal(theme.colours['#020617'],'#102030');
 assert.equal(theme.colours['#aabbcc'],'#223344');assert.ok(Object.isFrozen(theme)&&Object.isFrozen(theme.colours));
 for(const value of [null,{}, {...packet(),version:-1},{...packet(),version:Infinity},{...packet(),version:1.2},
  {...packet(),name:''},{...packet(),colours:[]},{...packet(),colours:{background:'red'}},
  {...packet(),colours:{'#020617':'url(https://invalid.example)'}},
  {...packet(),colours:{'#aabbcc':'#123456','#AABBCC':'#123456'}}])assert.throws(()=>readTheme(value));
});
test('live themes preserve revisions, restore omitted tokens and never alter unrelated style',()=>{
 const element=root();element.values.set('--unrelated','keep');const theme=new WrapperTheme(element);
 assert.equal(theme.apply(packet()),true);assert.equal(element.dataset.studioTheme,'Forest');
 assert.equal(element.values.get('--studio-colour-0f172aef'),'#112233ef');
 assert.equal(theme.apply({...packet(0,'old'),colours:{'#020617':'#ffffff'}}),false);
 assert.equal(element.values.get('--studio-colour-020617'),'#102030');
 assert.equal(theme.apply({...DEFAULT_THEME,version:2}),true);
 assert.equal(element.values.has('--studio-colour-020617'),false);assert.equal(element.values.get('--unrelated'),'keep');
 assert.equal(element.dataset.studioTheme,'Graphite');
 const before=[...element.values];assert.throws(()=>theme.apply({...packet(3),colours:{bad:'invalid'}}));
 assert.deepEqual([...element.values],before);assert.equal(element.dataset.studioTheme,'Graphite');
});
test('theme input count is bounded and root is required',()=>{
 const colours=Object.fromEntries(Array.from({length:65},(_,i)=>['#'+i.toString(16).padStart(6,'0'),'#ffffff']));
 assert.throws(()=>readTheme({...packet(),colours}));assert.throws(()=>new WrapperTheme(null));
});
test('all wrapper CSS tokens are resolved by the native palette contract',()=>{
 const css=fs.readFileSync(new URL('../theme.css',import.meta.url),'utf8');
 const native=fs.readFileSync(new URL('../../../../GameStudio.App/UI/Theme/StudioTheme.cs',import.meta.url),'utf8');
 const tokens=new Set([...css.matchAll(/var\(--studio-colour-([\da-f]{6}(?:[\da-f]{2})?),/g)].map(match=>'#'+match[1]));
 const declared=new Set([...native.matchAll(/"(#[\da-f]{6}(?:[\da-f]{2})?)",/g)].map(match=>match[1]));
 assert.equal(tokens.size,57);assert.deepEqual(tokens,declared);
});
