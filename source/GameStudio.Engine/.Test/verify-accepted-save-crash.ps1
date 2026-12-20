param(
    [Parameter(Mandatory=$true)][string]$TestExecutable,
    [Parameter(Mandatory=$true)][string]$SourceProject,
    [Parameter(Mandatory=$true)][string]$EvidenceDirectory
)
$ErrorActionPreference='Stop'
$runner=[IO.Path]::GetFullPath($TestExecutable)
$sourceRoot=[IO.Path]::GetFullPath($SourceProject)
$evidenceRoot=[IO.Path]::GetFullPath($EvidenceDirectory)
$ancestor=[IO.DirectoryInfo]::new([IO.Path]::GetDirectoryName($runner))
while($null -ne $ancestor -and ($ancestor.Name -ne 'check' -or $ancestor.Parent.Name -ne 'artifacts')) {
    $ancestor=$ancestor.Parent
}
if($null -eq $ancestor -or -not $evidenceRoot.StartsWith($ancestor.FullName+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) {
    throw 'Crash-test evidence must remain under this isolated build''s artifacts/check tree.'
}
foreach($target in @($runner,$sourceRoot,$evidenceRoot)) {
    for($current=$target; $null -ne $current; $current=[IO.Path]::GetDirectoryName($current)) {
        if((Test-Path -LiteralPath $current) -and ((Get-Item -LiteralPath $current -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'Crash-test paths must not use filesystem links.'
        }
    }
}
if((Test-Path -LiteralPath $evidenceRoot) -and @(Get-ChildItem -LiteralPath $evidenceRoot -Force).Count -ne 0) {
    throw 'Use a fresh empty evidence directory.'
}
[IO.Directory]::CreateDirectory($evidenceRoot) | Out-Null
$fixture=Join-Path $evidenceRoot 'Workspace/games/Recovered'
$receipt=Join-Path $evidenceRoot 'accepted-receipt.json'
$psi=[Diagnostics.ProcessStartInfo]::new($runner)
$psi.UseShellExecute=$false
$psi.CreateNoWindow=$true
$psi.RedirectStandardOutput=$true
$psi.RedirectStandardError=$true
foreach($argument in @('--accepted-save-child',$sourceRoot,$fixture,$receipt)) { $psi.ArgumentList.Add($argument) }
$child=[Diagnostics.Process]::Start($psi)
$output=$child.StandardOutput.ReadToEndAsync()
$errors=$child.StandardError.ReadToEndAsync()
function Stop-OwnedChild {
    if($child.HasExited) { return }
    $identity=Get-CimInstance Win32_Process -Filter "ProcessId = $($child.Id)"
    if($null -eq $identity -or -not [string]::Equals($identity.ExecutablePath,$runner,[StringComparison]::OrdinalIgnoreCase) -or
        -not $identity.CommandLine.Contains('--accepted-save-child') -or -not $identity.CommandLine.Contains($fixture)) {
        throw 'Refusing to terminate an unidentified or unowned process.'
    }
    $child.Kill()
    if(-not $child.WaitForExit(10000)) { throw 'Owned crash-test child did not exit.' }
}
try {
    $clock=[Diagnostics.Stopwatch]::StartNew()
    while(-not (Test-Path -LiteralPath $receipt)) {
        if($child.HasExited) { throw 'The private child exited before publishing its receipt.' }
        if($clock.Elapsed.TotalSeconds -gt 60) { throw 'The private child did not publish its receipt within 60 seconds.' }
        Start-Sleep -Milliseconds 100
    }
    # The file can appear before its JSON is complete; retry until the full receipt parses.
    $accepted=$null
    while($null -eq $accepted) {
        try { $accepted=Get-Content -LiteralPath $receipt -Raw | ConvertFrom-Json }
        catch { if($clock.Elapsed.TotalSeconds -gt 60) { throw }; Start-Sleep -Milliseconds 50 }
    }
    if($accepted.processId -ne $child.Id -or $child.HasExited) { throw 'Receipt does not identify the owned live child.' }
    $before=(Get-FileHash -LiteralPath (Join-Path $fixture 'game.html') -Algorithm SHA256).Hash
    if($before -ne $accepted.beforeHash -or -not (Test-Path -LiteralPath (Join-Path $fixture 'state/transition.xml'))) {
        throw 'The test did not stop in the acknowledged-before-publication window.'
    }
    Stop-OwnedChild
    & $runner --recover-accepted-save $fixture $receipt > (Join-Path $evidenceRoot 'recovery.log') 2>&1
    if($LASTEXITCODE -ne 0) { throw 'Recovery failed; inspect recovery.log.' }
    @{passed=$true; terminatedOwnedProcess=$child.Id; source=$sourceRoot; fixture=$fixture; gameUnpublishedAtTermination=$true} |
        ConvertTo-Json | Set-Content -LiteralPath (Join-Path $evidenceRoot 'verification.json') -Encoding utf8
    Get-Content -LiteralPath (Join-Path $evidenceRoot 'recovery.log')
} finally {
    Stop-OwnedChild
    [IO.File]::WriteAllText((Join-Path $evidenceRoot 'child.log'),$output.GetAwaiter().GetResult()+$errors.GetAwaiter().GetResult())
    $child.Dispose()
}
