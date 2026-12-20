# Dedicated Game Engine Library prototype

Standalone Windows experiment. This project is outside the application solution.
It runs one Avalonia NativeWebView in a transparent, non-activating window
hidden after initial navigation. It never runs game code or opens an agent.
[Packaging](pack.mjs) bundles the real publishing tools, library and generated
assets into a trusted local page using a local esbuild executable. Use a new
private output directory per batch. Do not point the harness at a downloaded
page, untrusted build directory or live workspace.

## Run

From the repository root with .NET 10, Node, WebView2 and a local esbuild binary
available. Use the pinned Avalonia versions from [the project](EngineBridge.csproj).

~~~powershell
$probe = 'source/.Test/EngineBridge'
$run = Join-Path 'artifacts/check' ('bridge-' + [guid]::NewGuid().ToString('N'))
$copies = Join-Path $run 'copies'
New-Item -ItemType Directory -Path $copies -Force | Out-Null
Get-ChildItem source/GameStudio.Content/Workspace/games -Directory | ForEach-Object {
    $file = Join-Path $_.FullName 'game.html'
    if (Test-Path -LiteralPath $file) {
        Copy-Item -LiteralPath $file -Destination (Join-Path $copies ($_.Name + '.html'))
    }
}
node "$probe/pack.mjs" '<path-to-esbuild.exe>' $run
if ($LASTEXITCODE) { throw 'Packaging failed' }
dotnet build $probe -c Release -o "$run/app"
if ($LASTEXITCODE) { throw 'Build failed' }
Push-Location $run
try {
    foreach ($iteration in 1,2,3) {
        & ./app/EngineBridge.exe *> "final$iteration.log"
        if ($LASTEXITCODE) { throw 'Probe failed' }
    }
} finally { Pop-Location }
~~~

Use a nonempty set of games with no existing data/bridge-probe.json.
The harness writes its last returned HTML per input under rebuilt. Each has
an extra test Data document. Never replace a project with those files.

## What is timed

[EngineBridge](EngineBridge.cs) correlates up to 32 outstanding operations
by document generation and request ID. The service receives only the fixed
[operation set](service.js). It has no file commit endpoint. The smoke checks
exercise malformed input, stale revisions, caller cancellation, concurrent
replies and an explicit document restart while work is outstanding.

[Benchmark](Benchmark.cs) starts each clock after constructing the input object
and before serialising the bridge request. It stops after parsing the reply.
JS time covers library work inside that interval. The difference also includes
scheduling and marshalling. Neither time includes disk IO, opening an actual
Studio project or applying the result to a running game. Inputs use ASCII
padding in JSON with the previous record sent on each update. Small operations
have five warmups. Publication has one warmup per file and five timed repeats.
For five observations p95 equals the maximum. Use larger samples for tail
latency decisions.

Private memory snapshots sum WebView2 children in this Windows process job
separately from the host. They measure committed private bytes, not resident
memory or peak usage. The test closes its own window and process. The Windows
job cleans up remaining child processes on exit. This does not establish that
closing a window releases memory inside a long-lived app.


