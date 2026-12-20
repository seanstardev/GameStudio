// Trusted wrapper presentation only. Nothing is forwarded to the sandboxed game.
export const DEFAULT_THEME=Object.freeze({name:'Default',version:0,colours:Object.freeze({})});
export function readTheme(value){
 if(!value||typeof value!=='object'||Array.isArray(value)||typeof value.name!=='string'||!value.name.trim()||value.name.length>64
  ||!Number.isSafeInteger(value.version)||value.version<0||!value.colours||typeof value.colours!=='object'||Array.isArray(value.colours)){
  throw new TypeError('The host supplied an invalid wrapper theme.');
 }
 const entries=Object.entries(value.colours);
 if(entries.length>64||entries.some(([key,colour])=>!/^#[\da-f]{6}(?:[\da-f]{2})?$/i.test(key)
  ||typeof colour!=='string'||!/^#[\da-f]{6}(?:[\da-f]{2})?$/i.test(colour))){
  throw new TypeError('Wrapper theme colours must be bounded hexadecimal colour values.');
 }
 const colours={};
 for(const [key,colour] of entries){
  const normalized=key.toLowerCase();
  if(Object.hasOwn(colours,normalized))throw new TypeError('Wrapper theme colour keys must be unique.');
  colours[normalized]=colour;
 }
 return Object.freeze({name:value.name,version:value.version,colours:Object.freeze(colours)});
}
export class WrapperTheme {
 constructor(root){
  if(!root||!root.style||!root.dataset)throw new TypeError('A wrapper document root is required.');
  this.root=root;this.current=null;
 }
 apply(value){
  const theme=readTheme(value);
  if(this.current&&theme.version<this.current.version)return false;
  const previous=this.current?.colours||{};
  for(const key of Object.keys(previous))if(!Object.hasOwn(theme.colours,key))this.root.style.removeProperty('--studio-colour-'+key.slice(1));
  for(const [key,colour] of Object.entries(theme.colours))this.root.style.setProperty('--studio-colour-'+key.slice(1),colour);
  this.root.dataset.studioTheme=theme.name;this.current=theme;
  return true;
 }
}
