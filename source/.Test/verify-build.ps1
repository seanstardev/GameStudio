# Verify a normal App build or a published directory without starting Studio.
param([Parameter(Mandatory)][string]$OutputDirectory, [switch]$Release)
$ErrorActionPreference = 'Stop'
$output = (Resolve-Path -LiteralPath $OutputDirectory).Path
$source = Split-Path -Parent $PSScriptRoot
$build = Join-Path $source 'GameStudio.Content/Build'
$explorer = Join-Path $source 'GameStudio.StudioExplorer/build.mjs'
$standalone = Join-Path (Split-Path -Parent $source) 'StudioExplorer.html'

function Assert-StudioResource([string]$Project, [string]$Name, [string]$File) {
    $path = Join-Path $output "GameStudio.$Project.dll"
    $assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($path))
    $stream = $assembly.GetManifestResourceStream($Name)
    if (!$stream) { throw "Missing $Name in $path" }
    try {
        $embedded = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash
        $expected = (Get-FileHash -LiteralPath $File -Algorithm SHA256).Hash
        if ($embedded -ne $expected) { throw "$Name in $path differs from $File" }
        Write-Output "PASS $Name $embedded"
    }
    finally { $stream.Dispose() }
}

function Assert-ReleasePaths([string]$AssemblyPath) {
    $assembly = [IO.Path]::GetFileName($AssemblyPath)
    $image = [Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($AssemblyPath))
    try {
        foreach ($entry in $image.ReadDebugDirectory()) {
            if ($entry.Type -ne 'CodeView') { continue }
            $path = $image.ReadCodeViewDebugDirectoryData($entry).Path
            if (!$path.StartsWith('/_/source/')) { throw "Unmapped debug path in $assembly" }
        }
    }
    finally { $image.Dispose() }

    $symbols = [IO.Path]::ChangeExtension($AssemblyPath, '.pdb')
    if (![IO.File]::Exists($symbols)) { return }
    $provider = [Reflection.Metadata.MetadataReaderProvider]::FromPortablePdbStream([IO.File]::OpenRead($symbols))
    try {
        $reader = $provider.GetMetadataReader()
        foreach ($handle in $reader.Documents) {
            $name = $reader.GetString($reader.GetDocument($handle).Name)
            if (!$name.StartsWith('/_/source/')) { throw "Unmapped source path in symbols for $assembly" }
        }
    }
    finally { $provider.Dispose() }
}

function Assert-HistoryNotices {
    # Compare the shipped inventory with the resolved versions, including transitive dependencies.
    $history = Join-Path $source 'GameStudio.History'
    $lock = Get-Content -LiteralPath (Join-Path $history 'packages.lock.json') -Raw | ConvertFrom-Json -AsHashtable
    $expected = $lock.dependencies['.NETStandard,Version=v2.0']
    $folder = Join-Path $output 'ThirdParty/GameStudio.History'
    $packages = @(Get-Content -LiteralPath (Join-Path $folder 'packages.json') -Raw | ConvertFrom-Json)
    if (!$expected.Count -or $packages.Count -ne $expected.Count) { throw 'History dependency notice count differs from the lockfile.' }
    foreach ($entry in $packages) {
        $id = $entry.package
        if (!$expected.Contains($id) -or $expected[$id].resolved -ne $entry.version) {
            throw "Unexpected or outdated History notice for $id"
        }
        $expected.Remove($id)
        foreach ($file in $entry.retained) {
            if (!(Test-Path -LiteralPath (Join-Path $folder $file) -PathType Leaf)) { throw "Missing History notice for $id" }
        }
    }
    foreach ($file in Get-ChildItem -LiteralPath (Join-Path $history 'ThirdParty') -File) {
        $copy = Join-Path $folder $file.Name
        if ((Get-FileHash -LiteralPath $copy).Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash) {
            throw "History notice differs from source: $($file.Name)"
        }
    }
    Write-Output "PASS History notices for $($packages.Count) locked dependencies"
}

Assert-HistoryNotices

if ($Release) {
    $assemblies = @(Get-ChildItem -LiteralPath $output -File -Filter 'GameStudio.*.dll')
    if (!$assemblies.Count) { throw 'No Studio assemblies found.' }
    foreach ($assembly in $assemblies) { Assert-ReleasePaths $assembly.FullName }
    Write-Output "PASS Release paths in $($assemblies.Count) assemblies and available symbols"
}

& node $explorer --check
if ($LASTEXITCODE) { throw 'Rebuild Studio Explorer.' }
Assert-StudioResource App GameStudio.StudioExplorer.html $standalone

$directory = [IO.Directory]::CreateTempSubdirectory('GameStudio-build-')
$bridge = Join-Path $directory.FullName 'engine-bridge.html'
$api = Join-Path $directory.FullName 'game-api.json'
$viewer = Join-Path $directory.FullName 'resource-preview.html'
try {
    & node "$build/Highlighting/resource-preview.mjs" $viewer
    if ($LASTEXITCODE) { throw 'Resource preview generation failed.' }
    Assert-StudioResource App GameStudio.ResourcePreview.html $viewer
    & node "$build/Shell/build.mjs" --output $bridge
    if ($LASTEXITCODE) { throw 'Shell generation failed.' }
    if ((Get-FileHash $bridge).Hash -ne (Get-FileHash "$build/../Data/index.html").Hash) {
        throw 'Rebuild the Content shell.'
    }
    & node "$build/Shell/build.mjs" --engine-bridge $bridge
    if ($LASTEXITCODE) { throw 'Bridge generation failed.' }
    & node "$build/game-api.mjs" $api
    if ($LASTEXITCODE) { throw 'Game API generation failed.' }
    Assert-StudioResource App GameStudio.EngineBridge.html $bridge
    Assert-StudioResource Engine GameStudio.Engine.Runtime.game-api.json $api
}
finally {
    [IO.File]::Delete($viewer)
    [IO.File]::Delete($bridge)
    [IO.File]::Delete($api)
    $directory.Delete()
}
