import ast, difflib, hashlib, json, math, re, sys, types, unittest
from pathlib import Path
root=Path(__file__).parent
source=root/'editblock_coder.py'
ns=dict(difflib=difflib, math=math, re=re, sys=sys, Path=Path, SequenceMatcher=difflib.SequenceMatcher)
tree=ast.parse(source.read_text(encoding='utf-8'))
# Compile the pinned functions/constants verbatim, excluding imports and provider coder class.
nodes=[n for n in tree.body if isinstance(n,(ast.FunctionDef,ast.Assign))]
exec(compile(ast.Module(body=nodes,type_ignores=[]),str(source),'exec'),ns)
eb=types.SimpleNamespace(**ns)
# Run original pure unit test method ASTs, excluding provider/model/git/IO integration.
tests=ast.parse((root/'test_editblock.py').read_text(encoding='utf-8'))
klass=next(n for n in tests.body if isinstance(n,ast.ClassDef))
selected=[]; excluded=[]
for m in klass.body:
 if not isinstance(m,ast.FunctionDef) or not m.name.startswith('test_'): continue
 names={n.id for n in ast.walk(m) if isinstance(n,ast.Name)}
 if names & {'Coder','InputOutput','ChdirTemporaryDirectory','tempfile','patch','MagicMock'}:
  excluded.append(m.name)
 else: selected.append(m)
cls=ast.ClassDef(name='PinnedPureTests',bases=[ast.Attribute(value=ast.Name(id='unittest',ctx=ast.Load()),attr='TestCase',ctx=ast.Load())],keywords=[],body=selected,decorator_list=[])
module=ast.fix_missing_locations(ast.Module(body=[cls],type_ignores=[]))
tns={'unittest':unittest,'eb':eb,'Path':Path}
exec(compile(module,'pinned-tests','exec'),tns)
suite=unittest.defaultTestLoader.loadTestsFromTestCase(tns['PinnedPureTests'])
result=unittest.TextTestRunner(verbosity=1).run(suite)
print('Excluded upstream provider/model integration methods:', ', '.join(excluded))
if not result.wasSuccessful(): raise SystemExit(1)
