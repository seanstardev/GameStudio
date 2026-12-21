# Game Studio test inputs

Public checks should run without an authoring workspace. Keep repeatable
checks of the application, Engine, History, storage, rendering, exports,
packaging and Studio Explorer with the code they protect. Prefer a controlled
test game over a changing copy from a developer's library. The historical
games under Engine's test fixtures exercise earlier formats and SDKs.

## Running the optional JavaScript suite

Build Release first. The reader, publisher and record tests compare JavaScript
results with the Release Engine test executable. Node.js 20 and Python 3 are
needed for these checks. Neither is a prerequisite for an ordinary Studio build.

From the checkout root in PowerShell, run

```powershell
dotnet build GameStudio.sln -c Release
$tests = git ls-files -- 'source/*.test.mjs'
node --test --test-concurrency=3 $tests
```

Use the [native UI checks](../GameStudio.App/.Test/NativeUi/README.md)
for workspace restoration, recovery, early close and browser isolation.
The [bridge experiment](EngineBridge/README.md) builds separately.
For dependency changes affecting it, run the same deliberate restore and
lock review as for the [solution](../../README.md) against that project too.

## Optional real-game checks

Keep personal libraries, captured sessions, account pages, agent settings,
release checkpoints, performance reports and local export scripts private.
An explicit input may extend a public test without making the input public.

- Set `GAMESTUDIO_TEST_WORKSPACE` only for a dedicated test run on a
  disposable copy. The source export and boundary checks add the five
  reference games to their generated cases. No private input is required
  for the regular suite.
- The standalone browser scene-layout check needs `GAMESTUDIO_GAME_HTML`
  pointing at a current Willowmere file. The milestone probe needs that same
  variable pointing at Metroidvania instead. Use separate invocations.
- Keep opt-in browser and authoring tools out of ordinary builds. Follow
  the native guide's safety requirements before using real games.
  Never commit local captures, credentials or settings.
