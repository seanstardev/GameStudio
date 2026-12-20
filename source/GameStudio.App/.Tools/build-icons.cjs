// Generate Windows ICO and a portable PNG from the editable SVG master.
const fs = require('node:fs/promises');
const path = require('node:path');
const sharp = require('sharp');

async function main() {
  const assets = path.resolve(__dirname, '../Assets');
  for (const name of ['game-studio', 'studio-explorer']) await generate(assets, name);
}

async function generate(assets, name) {
  const source = await fs.readFile(path.join(assets, name + '.svg'));
  const master = source.toString('utf8');
  const sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
  const frames = [];
  for (const size of sizes) {
    // Force the intermediate raster. Direct SVG resize can bypass the reduction filter.
    const svg = master.replace(/<svg\b[^>]*>/, tag => tag
      .replace(/\s(?:width|height)="[^"]*"/g, '')
      .replace('<svg ', `<svg width="${2 * size}" height="${2 * size}" `));
    const raster = await sharp(Buffer.from(svg)).png().toBuffer();
    frames.push(await sharp(raster).resize(size, size, { kernel: 'lanczos3' }).png().toBuffer());
  }
  const header = Buffer.alloc(6 + frames.length * 16);
  header.writeUInt16LE(1, 2);
  header.writeUInt16LE(frames.length, 4);
  let offset = header.length;
  frames.forEach((frame, index) => {
    const entry = 6 + index * 16;
    const dimension = sizes[index] === 256 ? 0 : sizes[index];
    header[entry] = dimension;
    header[entry + 1] = dimension;
    header.writeUInt16LE(1, entry + 4);
    header.writeUInt16LE(32, entry + 6);
    header.writeUInt32LE(frame.length, entry + 8);
    header.writeUInt32LE(offset, entry + 12);
    offset += frame.length;
  });
  await fs.writeFile(path.join(assets, name + '.ico'), Buffer.concat([header, ...frames]));
  await fs.writeFile(path.join(assets, name + '.png'), frames[frames.length - 1]);
  console.log('Generated icon and PNG from ' + name + '.svg');
}

main().catch(error => { console.error(error); process.exitCode = 1; });
