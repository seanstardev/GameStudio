// Operation-scoped observations only: never cancel, release a gate or await logging.
export class ApplyDiagnostics {
  constructor(write, {clock=()=>performance.now(), utc=()=>new Date().toISOString(), schedule=(fn,delay)=>setTimeout(fn,delay), cancel=id=>clearTimeout(id)}={}) {
    if(typeof write!=='function')throw new TypeError('Diagnostic writer is required.');
    this.write=write;this.clock=clock;this.utc=utc;this.schedule=schedule;this.cancel=cancel;this.active=null;
  }

  emit(scope,stage,event,started,step=0) {
    if(scope.events++>=512&&stage!=='operation'){scope.suppressed++;return;}
    const record={category:'apply-timing',operation:scope.id,kind:scope.kind,reference:scope.reference,utc:this.utc(),elapsedMs:Math.round(this.clock()-scope.started),stage,step,event,durationMs:Math.round(this.clock()-started),suppressed:scope.suppressed};
    try{Promise.resolve(this.write(record)).catch(()=>{});}catch{}
  }

  begin(kind,reference='') {
    if(this.active)throw new Error('An apply diagnostic scope is already active.');
    const scope={id:crypto.randomUUID(),kind,reference:/^[\w.-]{1,100}$/.test(reference)?reference:'',started:this.clock(),sequence:0,events:0,suppressed:0};
    this.active=scope;this.emit(scope,'operation','started',scope.started);return scope;
  }

  identify(reference) {
    if(this.active&&/^[\w.-]{1,100}$/.test(reference)){this.active.reference=reference;this.emit(this.active,'operation','identified',this.active.started);}
  }

  finish(scope,outcome) {
    this.emit(scope,'operation',outcome,scope.started);
    if(this.active===scope)this.active=null;
  }

  async step(stage,work) {
    const scope=this.active;
    if(!scope)return work();
    const started=this.clock(),step=++scope.sequence;
    this.emit(scope,stage,'started',started,step);
    const timer=this.schedule(()=>this.emit(scope,stage,'still-waiting',started,step),10000);
    try{const value=await work();this.emit(scope,stage,'completed',started,step);return value;}
    catch(error){this.emit(scope,stage,'failed',started,step);throw error;}
    finally{this.cancel(timer);}
  }
}
