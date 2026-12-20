$ErrorActionPreference = 'Stop'
$taskRepoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$taskProject = Join-Path $taskRepoRoot 'source/GameStudio.App/.Test/NativeUi/NativeUi.csproj'
$taskOutput = Join-Path $taskRepoRoot 'artifacts/check/alignment-viewer/native'

$taskExecutable = Join-Path $taskOutput 'NativeUi.exe'
$taskRunning = Get-CimInstance Win32_Process -Filter "Name = 'NativeUi.exe'" | Where-Object { $_.ExecutablePath -eq $taskExecutable -and $_.CommandLine -like '*--alignment-viewer*' }
if ($taskRunning) {
    throw 'The alignment viewer is already open. Close its window before rebuilding it with this launcher.'
}

& dotnet build $taskProject -c Release --no-restore -o $taskOutput -v quiet
if ($LASTEXITCODE -ne 0) {
    throw 'The alignment viewer build failed.'
}

Start-Process -FilePath (Join-Path $taskOutput 'NativeUi.exe') -ArgumentList '--alignment-viewer' -WorkingDirectory $taskRepoRoot -WindowStyle Normal
