# Verify a normal App build or a published directory without starting Studio.
param([Parameter(Mandatory)][string]$OutputDirectory, [switch]$Release)
$ErrorActionPreference = 'Stop'
$output = (Resolve-Path -LiteralPath $OutputDirectory).Path
$source = Split-Path -Parent $PSScriptRoot
$build = Join-Path $source 'GameStudio.Content/Build'
$standalone = Join-Path $source 'GameStudio.StudioExplorer/StudioExplorer.html'

function Assert-StudioResource([string]$Project, [string]$Name, [string]$File) {
    $path = Join-Path $output "$Project.dll"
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

if (Get-ChildItem -LiteralPath $output -Filter 'StudioExplorer-*.html' -File) {
    throw 'Unexpected additional Explorer page.'
}
foreach ($private in 'GameStudioAuthoring', 'authoring-data', 'GameStudio.Docs') {
    if (Test-Path -LiteralPath (Join-Path $output $private)) { throw "Unexpected private output: $private" }
}
if (!(Test-Path -LiteralPath (Join-Path $output 'GameStudio.exe') -PathType Leaf)) { throw 'Missing GameStudio.exe.' }
if ((Get-FileHash (Join-Path $output 'StudioExplorer.html')).Hash -ne (Get-FileHash $standalone).Hash) {
    throw 'Standalone Studio Explorer is out of date.'
}

$version = (Get-Content -LiteralPath "$source/StudioVersion.txt" -Raw).Trim()
$metadata = (Get-Item -LiteralPath "$output/GameStudio.exe").VersionInfo
if (($metadata.ProductVersion -split '\+')[0] -ne $version) { throw 'Executable version mismatch.' }
if ((Get-Content -LiteralPath "$source/GameStudio.Content/Data/version.json" -Raw | ConvertFrom-Json).version -ne $version) {
    throw 'Data version mismatch.'
}
$page = Get-Content -LiteralPath $standalone -Raw
if (!$page.Contains('<meta name="studio-version" content="' + $version + '">') -or
    !$page.Contains('const launchProfile=/* LAUNCH_PROFILE */null;') -or $page.Contains('id="owner-indicator"')) {
    throw 'Unexpected Explorer version or private authoring configuration.'
}
Write-Output "PASS Game Studio $version and public Explorer"

if ($Release) {
    $assemblies = @(Get-ChildItem -LiteralPath $output -File -Filter 'GameStudio*.dll')
    if (!$assemblies.Count) { throw 'No Studio assemblies found.' }
    foreach ($assembly in $assemblies) { Assert-ReleasePaths $assembly.FullName }
    Write-Output "PASS Release paths in $($assemblies.Count) assemblies and available symbols"
}

foreach ($name in 'GameStudio.Build.dll', 'Acornima.dll') {
    if (Test-Path (Join-Path $output $name)) { throw "Build-only dependency in Studio output: $name" }
}

# Recreate expected bytes from the checkout, independent of the build's intermediate files.
$directory = [IO.Directory]::CreateTempSubdirectory('GameStudio-build-')
$expected = $directory.FullName
Push-Location $source
try {
    dotnet build GameStudio.Build --artifacts-path $expected -p:RestoreLockedMode=true -c Release -v:q
    if ($LASTEXITCODE) { throw 'Failed to compile GameStudio.Build.' }
    $generator = Join-Path $expected 'bin/GameStudio.Build/release/GameStudio.Build.dll'
    $targets = @{app = $expected; api = "$expected/game-api.json"; shell = "$expected/index.html"; explorer = "$expected/StudioExplorer.html"}
    foreach ($task in $targets.Keys) {
        dotnet $generator $task $targets[$task]
        if ($LASTEXITCODE) { throw "Failed to generate $task." }
    }
    if ((Get-FileHash $targets.explorer).Hash -ne (Get-FileHash $standalone).Hash) { throw 'Rebuild Studio Explorer.' }
    if ((Get-FileHash $targets.shell).Hash -ne (Get-FileHash "$build/../Data/index.html").Hash) { throw 'Rebuild the Content shell.' }
    Assert-StudioResource GameStudio GameStudio.StudioExplorer.html $targets.explorer
    Assert-StudioResource GameStudio GameStudio.ResourcePreview.html "$expected/resource-preview.html"
    Assert-StudioResource GameStudio GameStudio.EngineBridge.html "$expected/engine-bridge.html"
    Assert-StudioResource GameStudio.Engine GameStudio.Engine.Runtime.game-api.json $targets.api
}
finally {
    Pop-Location
    $directory.Delete($true)
}
