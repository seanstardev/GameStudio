import fs from 'node:fs';
const read=name=>fs.readFileSync(new URL('../'+name,import.meta.url),'utf8');
const defaults=read('GameStudio.App/Agent/AgentDiffFormats.cs');
const format=defaults.match(/DefaultFormat\s*\{\s*get;\s*\}\s*=\s*"(aider|v4a)"/);
if(!format)throw new Error('Cannot read Studio default patch format.');
export default {defaultFormat:format[1]};
