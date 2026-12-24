# PowerShell 7 on Windows. Exercise what a contributor receives, including staged changes.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$dotnet = (Get-Command dotnet.exe).Source
$originalPath = $env:Path
$originalReuse = $env:MSBUILDDISABLENODEREUSE
$check = Join-Path $root 'artifacts/check'
[IO.Directory]::CreateDirectory($check) | Out-Null
$directory = [IO.DirectoryInfo]::new((Join-Path $check ("clean build " + [guid]::NewGuid())))
$directory.Create()
Push-Location $root
try {
    # Git on Windows also matches lower-case ignore patterns against source folders.
    git check-ignore --quiet --no-index -- source/GameStudio.Engine/Session/Example.cs
    if ($LASTEXITCODE -ne 1) { throw 'A Session source directory could be hidden from Git.' }
    git check-ignore --quiet --no-index -- source/GameStudio.App/bin/Debug/net10.0-windows/session
    if ($LASTEXITCODE -ne 0) { throw 'A developer session file could be published.' }

    git check-ignore --quiet --no-index -- GameStudioAuthoring/Workspace/agents.xml
    if ($LASTEXITCODE -ne 0) { throw 'The nested private checkout must be ignored.' }
    $private = git ls-files -- GameStudioAuthoring source/GameStudio.Content/Workspace source/GameStudio.App/Properties/launchSettings.json
    if ($LASTEXITCODE -or $private) { throw 'An Authoring workspace or local launch profile is tracked.' }
    foreach ($path in 'source/GameStudio.Content/Workspace/games/Example/game.html', 'source/GameStudio.App/Properties/launchSettings.json') {
        git check-ignore --quiet --no-index -- $path
        if ($LASTEXITCODE -ne 0) { throw "Private developer path is not ignored. Check $path" }
    }

    $prefix = $directory.FullName.Replace('\', '/') + '/'
    git checkout-index --all "--prefix=$prefix"
    if ($LASTEXITCODE) { throw 'Could not export the Git index.' }
    Set-Location -LiteralPath $directory.FullName
    # Restore workers can otherwise keep their current project directory open after the tests exit.
    $env:MSBUILDDISABLENODEREUSE = '1'
    $env:Path = "$env:SystemRoot\System32;$env:SystemRoot;$(Split-Path -Parent $dotnet)"
    if (Get-Command node, npm -ErrorAction SilentlyContinue) { throw 'Node or npm is still visible.' }

    # A stale checked-in copy must never be enough to make this pass.
    $expected = @{}
    foreach ($file in @('source/GameStudio.StudioExplorer/StudioExplorer.html', 'source/GameStudio.Content/Data/index.html',
        'source/GameStudio.App/Assets/game-studio.ico', 'source/GameStudio.App/Assets/game-studio.png',
        'source/GameStudio.App/Assets/studio-explorer.ico', 'source/GameStudio.App/Assets/studio-explorer.png')) {
        $copy = Join-Path $directory.FullName $file
        $expected[$file] = (Get-FileHash -LiteralPath $copy).Hash
        [IO.File]::Delete($copy)
    }

    # Exercise the repository default, without overriding it on the command line.
    $mode = dotnet msbuild source/GameStudio.Engine/GameStudio.Engine.csproj -getProperty:RestoreLockedMode
    if ($LASTEXITCODE -or $mode -ne 'true') { throw 'Expected locked NuGet restore by default.' }
    $locks = Get-ChildItem source -Recurse -Force -File -Filter packages.lock.json | Get-FileHash
    dotnet restore GameStudio.sln --disable-build-servers
    if ($LASTEXITCODE) { throw 'Locked restore failed.' }
    foreach ($lock in $locks) {
        if ((Get-FileHash -LiteralPath $lock.Path).Hash -ne $lock.Hash) { throw "Restore rewrote $($lock.Path)" }
    }
    foreach ($configuration in 'Debug', 'Release') {
        dotnet build GameStudio.sln --no-restore --disable-build-servers -c $configuration
        if ($LASTEXITCODE) { throw "$configuration build failed." }
        foreach ($file in $expected.Keys) {
            if ((Get-FileHash -LiteralPath $file).Hash -ne $expected[$file]) { throw "Regenerated file differs from Git: $file" }
        }
        & ./source/.Test/verify-build.ps1 "source/GameStudio.App/bin/$configuration/net10.0-windows" -Release:($configuration -eq 'Release')
        dotnet "source/GameStudio.Content/.Test/bin/$configuration/net10.0/Content.Tests.dll"
        if ($LASTEXITCODE) { throw 'Content checks failed.' }
        dotnet "source/GameStudio.App/.Test/bin/$configuration/net10.0/Test.dll" --agent-catalog
        if ($LASTEXITCODE) { throw 'Agent catalogue checks failed.' }
    }
}
finally {
    $env:Path = $originalPath
    $env:MSBUILDDISABLENODEREUSE = $originalReuse
    Pop-Location
    for ($attempt = 1; $directory.Exists; $attempt++) {
        try {
            $directory.Delete($true)
            break
        }
        catch [IO.IOException] {
            if ($attempt -ge 20) { throw }
            Start-Sleep -Milliseconds 500
            $directory.Refresh()
        }
    }
}
Write-Output 'PASS clean solution builds without Node or npm on PATH'
