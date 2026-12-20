import fs from 'node:fs';
const decoder = new URL('../../../../GameStudio.Engine/Container/Runtime/catalog-codec.js',import.meta.url);
const adapter = new URL('../read-only-storage.js',import.meta.url);
export function resolve(specifier,context,next) {
  if (context.parentURL===adapter.href && specifier==='./catalog-codec.js') {
    const source=fs.readFileSync(decoder,'utf8')+'\nexport {decodeCatalog};';
    return {url:'data:text/javascript;base64,'+Buffer.from(source).toString('base64'),shortCircuit:true};
  }
  return next(specifier,context);
}
