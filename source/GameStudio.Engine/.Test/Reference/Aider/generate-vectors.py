import ast,difflib,json,math,random,re,sys,hashlib
from pathlib import Path
root=Path(__file__).parent
src=root/'editblock_coder.py'
ns=dict(difflib=difflib,math=math,re=re,sys=sys,Path=Path,SequenceMatcher=difflib.SequenceMatcher)
tree=ast.parse(src.read_text(encoding='utf-8'))
exec(compile(ast.Module(body=[n for n in tree.body if isinstance(n,(ast.FunctionDef,ast.Assign))],type_ignores=[]),str(src),'exec'),ns)
owned=root/'x.js';owned.write_text('owned audit file\n',encoding='utf-8')
cases=[]
def add(name,source,search,replace):
 source=source.replace('\r\n','\n').replace('\r','\n')
 reason='Pinned Aider matching with universal-newline source IO'
 before=ns['strip_quoted_wrapping'](search,str(owned),('```','```'))
 after=ns['strip_quoted_wrapping'](replace,str(owned),('```','```'))
 result=ns['do_replace'](str(owned),source,search,replace,('```','```'))
 if result is None and before.strip():
  # Prove a successful empty replacement with upstream's actual low-level routines.
  _,whole=ns['prep'](source);_,part=ns['prep'](before);_,replacement=ns['prep'](after)
  direct=ns['perfect_replace'](whole,part,replacement)
  indent=ns['replace_part_with_missing_leading_whitespace'](whole,part,replacement)
  try: dots=ns['try_dotdotdots'](source if source.endswith('\n') else source+'\n',before,after)
  except ValueError: dots=None
  if direct=='' or indent=='' or dots=='': result='';reason='Approved fix: preserve a valid empty result, not upstream truthiness failure'
 body='x.js\n<<<<<<< SEARCH\n'+search+'=======\n'+replace+'>>>>>>> REPLACE\n'
 cases.append(dict(id=name,mode='apply',source=source,body=body,accepted=result is not None,result=result,reason=reason))
original=json.loads((root/'audit-inputs.json').read_text())
for x in original:
 if x['mode']!='apply':continue
 edits=list(ns['find_original_update_blocks'](x['body']))
 if len(edits)==1:add(x['id'],x['source'],edits[0][1],edits[0][2])
for name,prefix in [('tab','\t'),('nbsp','\u00a0'),('unit-separator','\x1f')]:
 original.append(dict(id='marker-whitespace-'+name,mode='parse',source='',body='x.js\n'+prefix+'<<<<<<< SEARCH'+prefix+'\na\n=======\nA\n>>>>>>> REPLACE'+prefix+'\n'))
 add('indent-'+name,prefix+'a\n', 'a\n','A\n')
# Existing frozen matching inputs are replayed against real upstream functions,
# independently of the C# implementation and without changing the original vectors.
golden=json.loads((root.parent.parent/'Fixtures/patch-vectors.json').read_text(encoding='utf-8'))
for i,x in enumerate(golden,1):
 if x['command']=='applySearchReplaceText':
  source,block=x['args'];a=block['search'];b=block['replacement']
  add('frozen-match-'+str(i),source,'\n'.join(a)+('\n' if a else ''),'\n'.join(b)+('\n' if b else ''))
rng=random.Random(20261201)
for i in range(1500):
 lines=[rng.choice(['a','b','c','same','  a',' a','    b','','\t a','tail  ']) for _ in range(rng.randint(1,18))]
 start=rng.randrange(len(lines));length=rng.randint(1,min(5,len(lines)-start))
 search=lines[start:start+length];replacement=[rng.choice(['X','  X','\tX','',' Y','    Z']) for _ in range(rng.randint(0,4))]
 variant=i%9
 if variant==0: search=[s.lstrip() for s in search]
 elif variant==1: search=['  '+s if s.strip() else s for s in search]
 elif variant==2: search=['']+search
 elif variant==3: search=[s.rstrip() for s in search]
 elif variant==4: search=['missing']
 elif variant==5: search=[]
 elif variant==6 and len(search)>2:
  search=[search[0],'...',search[-1]];replacement=['X','...','Z']
 source='\n'.join(lines)+('' if i%11==0 else '\n')
 add('generated-'+str(i),source,'\n'.join(search)+('\n' if search else ''),'\n'.join(replacement)+('\n' if replacement else ''))
# Parser outcomes compare safe paths and syntax only; filename guessing is deliberately absent.
for x in original:
 if x['mode']!='parse':continue
 reason='Pinned Aider grammar; exact safe path authority retained'
 try:
  edits=list(ns['find_original_update_blocks'](x['body'],valid_fnames=['x.js','dir/x.js','dir/script.py']))
  result='|'.join(e[0] for e in edits);accepted=bool(edits)
  if x['id']=='filename-fuzzy':result='dir/scrip.py';reason='Approved Studio boundary: no fuzzy filename selection'
  if x['id']=='filename-basename':result='script.py';reason='Approved Studio boundary: no basename retargeting'
  if x['id']=='omitted-second-filename':result='x.js|x.js';reason='Do not misread a previous terminator as a path'
 except ValueError:accepted=False;result=None
 cases.append(dict(id=x['id'],mode='parse',source='',body=x['body'],accepted=accepted,result=result,reason=reason))
fixture=root.parent.parent/'Fixtures/aider-upstream-vectors.json'
payload=json.dumps({'upstream':'5dc9490bb35f9729ef2c95d00a19ccd30c26339c','sourceSha256':hashlib.sha256(src.read_bytes()).hexdigest(),'cases':cases},indent=2)+'\n'
if '--verify' in sys.argv:
 if fixture.read_text(encoding='utf-8')!=payload: raise SystemExit('Reference vectors differ; review upstream inputs/policy before regeneration')
else:
 fixture.write_text(payload,encoding='utf-8')
print('Independent reference cases',len(cases))
