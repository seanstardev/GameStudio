param([switch]$Check)
$ErrorActionPreference = 'Stop'
$document = Join-Path $PSScriptRoot 'IconLab.html'
$packages = Join-Path $env:USERPROFILE '.nuget\packages\microsoft.web.webview2'
$sdk = Get-ChildItem -LiteralPath $packages -Directory -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -as [version] -and (Test-Path (Join-Path $_.FullName 'lib\net462\Microsoft.Web.WebView2.WinForms.dll')) } |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (!$sdk) {
    if ($Check) { throw 'Local WebView2 SDK unavailable' }
    Start-Process -FilePath $document
    return
}

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
$env:PATH = (Join-Path $sdk.FullName 'runtimes\win-x64\native') + ';' + $env:PATH
foreach ($name in 'Core','WinForms') {
    [void][Reflection.Assembly]::LoadFrom((Join-Path $sdk.FullName "lib\net462\Microsoft.Web.WebView2.$name.dll"))
}
[Windows.Forms.Application]::EnableVisualStyles()
$form = New-Object Windows.Forms.Form
$form.Text = 'Game Studio - Icon lab'
$form.StartPosition = 'CenterScreen'
$form.ClientSize = New-Object Drawing.Size(1320, 962)
$form.MinimumSize = New-Object Drawing.Size(780, 580)
$form.BackColor = [Drawing.Color]::FromArgb(16,19,24)
$tray = New-Object Windows.Forms.NotifyIcon
$tray.Text = 'Game Studio - Icon lab'
$tray.add_Click({$form.WindowState = 'Normal'; $form.Activate()})
$browser = New-Object Microsoft.Web.WebView2.WinForms.WebView2
$browser.CreationProperties = New-Object Microsoft.Web.WebView2.WinForms.CoreWebView2CreationProperties
$browser.CreationProperties.UserDataFolder = Join-Path $env:LOCALAPPDATA 'GameStudioIconLab\WebView2'
$browser.Dock = 'Fill'
$form.Controls.Add($browser)
$uri = [Uri]::new($document)
$script:currentIcon = $null
$script:smallIcon = $null
$script:success = $false
$script:failure = ''
$script:changes = 0
$assetDir = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\Assets'))
$svgPath = Join-Path $assetDir 'game-studio.svg'
$icoPath = Join-Path $assetDir 'game-studio.ico'
$script:stamp = ''
function Send-IconArtwork([bool]$Reset) {
    try {
        $svgStamp = [IO.File]::GetLastWriteTimeUtc($svgPath).Ticks
        $icoStamp = [IO.File]::GetLastWriteTimeUtc($icoPath).Ticks
        $stamp = "$svgStamp/$icoStamp"
        if (!$Reset -and $stamp -eq $script:stamp) { return }
        $payload = @{ reset = $Reset }
        if ($Reset -or $svgStamp -ne $script:lastSvg) {
            $payload.svg = [IO.File]::ReadAllText($svgPath)
        }
        if ($Reset -or $icoStamp -ne $script:lastIco) {
            $payload.ico = $null
            if ([IO.File]::Exists($icoPath)) {
                $payload.ico = [Convert]::ToBase64String([IO.File]::ReadAllBytes($icoPath))
            }
        }
        $browser.CoreWebView2.PostWebMessageAsJson(($payload | ConvertTo-Json -Compress))
        $script:lastSvg = $svgStamp
        $script:lastIco = $icoStamp
        $script:stamp = $stamp
    } catch {
        $browser.CoreWebView2.PostWebMessageAsJson('{"error":"Cannot read the Studio artwork. Retrying..."}')
    }
}
$browser.add_CoreWebView2InitializationCompleted({
    param($sender,$eventArgs)
    if (!$eventArgs.IsSuccess) {
        $script:failure = $eventArgs.InitializationException.Message
        $form.Close()
        return
    }
    $sender.CoreWebView2.add_NewWindowRequested({param($source,$request) $request.Handled = $true})
    $sender.CoreWebView2.add_NavigationStarting({
        param($source,$request)
        if ($request.Uri -ne $uri.AbsoluteUri) { $request.Cancel = $true }
    })
})
$browser.add_WebMessageReceived({
    param($sender,$message)
    if ($message.Source -ne $uri.AbsoluteUri) { return }
    try {
        $data = $message.TryGetWebMessageAsString()
        if ($data -eq 'load' -or $data -eq 'poll') {
            Send-IconArtwork ($data -eq 'load')
            return
        }
        if ($data.Length -gt 1500000) { throw 'Unexpected icon size' }
        $bytes = [Convert]::FromBase64String($data)
        $stream = [IO.MemoryStream]::new($bytes)
        try {
            $next = [Drawing.Icon]::new($stream,[Windows.Forms.SystemInformation]::IconSize)
            $stream.Position = 0
            $small = [Drawing.Icon]::new($stream,[Windows.Forms.SystemInformation]::SmallIconSize)
        } finally { $stream.Dispose() }
        $previous = $script:currentIcon
        $oldSmall = $script:smallIcon
        $script:smallIcon = $small
        $script:currentIcon = $next
        $form.Icon = $next
        $tray.Icon = $small
        $tray.Visible = !$Check
        if ($previous) { $previous.Dispose() }
        if ($oldSmall) { $oldSmall.Dispose() }
        $script:changes++
        if ($Check) {
            if ($script:changes -eq 1) {
                [void]$sender.ExecuteScriptAsync("document.querySelectorAll('.preset')[2].click()")
            } else {
                $script:success = $form.Icon.Handle -ne [IntPtr]::Zero -and $tray.Icon.Handle -ne [IntPtr]::Zero
                $form.Close()
            }
        }
    } catch {
        $script:failure = $_.Exception.Message
        $form.Close()
    }
})
$timer = New-Object Windows.Forms.Timer
if ($Check) {
    $form.Opacity = 0
    $form.ShowInTaskbar = $false
    $timer.Interval = 45000
    $timer.add_Tick({$script:failure = 'Timed out waiting for rendered icons'; $form.Close()})
    $timer.Start()
}
try {
    $browser.Source = $uri
    [Windows.Forms.Application]::Run($form)
} finally {
    $timer.Dispose()
    $tray.Visible = $false
    $tray.Dispose()
    $form.Dispose()
    if ($script:currentIcon) { $script:currentIcon.Dispose() }
    if ($script:smallIcon) { $script:smallIcon.Dispose() }
}
if ($Check) {
    if (!$script:success) { throw "Icon lab failed. $script:failure" }
    Write-Output "PASS $script:changes live updates to window and tray icon handles"
} elseif ($script:failure) {
    Start-Process -FilePath $document
}
