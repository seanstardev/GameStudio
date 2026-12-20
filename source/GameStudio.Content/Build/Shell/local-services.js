import {DEFAULT_THEME} from './wrapper-theme.js';
import {HOST_PROTOCOL,readStartup} from './host-startup.js';
import {openIndexStore,snapshot} from './index-store.js';
import {IndexSession} from './index-session.js';
import {createPublishingTools} from '../publishing-tools.mjs';
import * as runtime from './publisher-assets.js';

export const MAX_GAME_BYTES=64*1024*1024;
const tools=createPublishingTools(runtime);

export class LocalServices {
  constructor(notify) {
    this.notify=notify;
    this.document=null;
  }

  async initialize() {
    try { this.db=await openIndexStore(); }
    catch { this.db=null; }
    const access=this.db?'read-write':'read-only';
    this.configuration=readStartup({protocol:HOST_PROTOCOL,hostSessionId:crypto.randomUUID(),
      host:{name:'Browser',kind:'standalone'},theme:DEFAULT_THEME,game:null,
      modes:{allowed:['editor','published'],initial:'editor'},
      storage:{owner:'host',access:{data:access,user:this.db?'read-write':'none',settings:'none'}},
      controls:{reload:true,fullscreen:'browser',audio:true},audio:{muted:false,volume:1},
      ui:{studioWarnings:'wrapper'}});
    return this.configuration;
  }

  async prepare(file) {
    if (!file || !/^.+\.html?$/i.test(file.name) || file.size<=0 || file.size>MAX_GAME_BYTES)
      throw Object.assign(new Error('Choose one game HTML file, up to 64 MiB.'),{fileGuidance:'Choose a non-empty game HTML file up to 64 MiB.'});
    const bytes=new Uint8Array(await file.arrayBuffer());
    let opened;
    try { opened=await tools.open(bytes); }
    catch { throw Object.assign(new Error('This file is not a self-contained Game Studio game. Choose a published game HTML file.'),{fileGuidance:file.name+' could not be recognised as a game. Choose a Game Studio HTML file.'}); }
    // Modernise known older Game API modules for this frame only. All
    // storage keys and publication inputs continue to use the original bytes.
    const older=opened.catalog.entries.some(entry=>runtime.gameApi[entry.path]?.previous?.length &&
      runtime.gameApi[entry.path].text!==entry.lines.join('\n'));
    const preview=older ? (await tools.publish(bytes)).bytes : bytes;
    const source={name:file.name.replace(/\.html?$/i,''),html:new TextDecoder().decode(preview),
      hostSessionId:this.configuration.hostSessionId,gameId:opened.report.gameUid,loadId:crypto.randomUUID()};
    const store=new IndexSession(this.db,tools,opened,{name:file.name,size:file.size},this.notify);
    await store.restore();
    return {source,store,bytes};
  }

  commit({source,store,bytes}) {
    this.document=source;
    this.store=store;
    this.bytes=bytes;
    this.showStatus();
  }

  showStatus() {
    this.notify('data',!this.db ? 'Browser storage unavailable · original file unchanged'
      : this.store.base.data ? 'Saved in this browser' : 'Save edits in this browser · original file unchanged',!this.db);
  }

  async publish() {
    const {store,bytes}=this;
    await store.tail;
    const {data}=this.db ? await snapshot(this.db,store.opened.report) : {};
    if (store.base.data && !data) throw new Error('Saved Data is missing from this browser. Reopen the game before publishing.');
    const output=await tools.publish(bytes,data ?? null);
    return {name:this.document.name+'-edited.html',bytes:output.bytes};
  }

  async source() {
    return this.document ?? {name:'',html:'',hostSessionId:this.configuration.hostSessionId,gameId:null,loadId:crypto.randomUUID()};
  }
  async reload() {
    await this.store.tail;
    await this.store.restore();
    this.showStatus();
  }
  async report() {}
  async log() {}
  async storage(request,status) {
    const result=await this.store.enqueue(request,status);
    const {channel,sessionId,requestId}=request;
    return JSON.stringify({channel,sessionId,requestId,ok:true,result});
  }
}
