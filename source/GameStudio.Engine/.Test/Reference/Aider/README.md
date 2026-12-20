# Pinned Aider reference checks

Source and original tests are from Aider commit
5dc9490bb35f9729ef2c95d00a19ccd30c26339c. Source SHA-256 is
244df08f5ccd19928bcdac1901ae591a7a786d12a6f70d31400baaefb5a136a3.
[Retained Apache-2.0 license](../../../ThirdParty/Aider-LICENSE.txt) and
[adaptation scope](../../../ThirdParty/Aider-NOTICE.txt).

From the repository root, using Python 3 standard library only:

```text
python source/GameStudio.Engine/.Test/Reference/Aider/run-upstream-tests.py
python source/GameStudio.Engine/.Test/Reference/Aider/generate-vectors.py --verify
```

The first command executes 22 original pure upstream test methods through AST
extraction. Three upstream provider/model integration methods require Aider's
runtime and are not executed. Studio's planner/correction/creation/commit suites
exercise those applicable host responsibilities independently, including atomic
failure instead of partial application. No provider calls or shell commands run.

The second verifies the 1,585 fixture cases against actual pinned Python functions,
not a second handwritten matcher. Omit --verify only to regenerate after reviewing
the source/policy change. audit-inputs.json retains the targeted audit cases;
the generator also replays frozen historical matching inputs and 1,500 deterministic
boundary cases. x.js is an owned sentinel preventing upstream file-creation IO.

The 45 reviewed historical policy differences remain separate in
[the delta fixture](../../Fixtures/aider-policy-deltas.json); original
[oracle inputs](../../Fixtures/patch-vectors.json) are unchanged. Each delta pins
the full vector including its portable suite-relative source location. Empty-result and filename-authority exceptions are named,
not silently presented as literal upstream behaviour. Regeneration is not permission
to accept whatever output the C# implementation currently produces.
