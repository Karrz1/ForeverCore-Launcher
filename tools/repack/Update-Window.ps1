# A small window with an "Update" button. It runs update.ps1 and shows what it does. Windows PowerShell 5.1.
# Linux, macOS: no window. The same checks in the terminal: looks for a newer release with update.ps1 -CheckOnly, shows what it says and asks
# before it installs ("Update now? (Y/N)"; -Yes / --yes: no question; with input redirected it only checks and -Yes is needed to install).
# Other options (-NoStart, -AcceptDbReset, or --no-start ...) go to update.ps1.
#   -Auto: the launcher already asked the player and knows a new version is out: the update starts at once (no second button) and the
#   window closes by itself when it finished. When it did not finish, it stays open so the reason can be read.
param([switch]$Auto)
if ($IsLinux -or $IsMacOS) {
    . "$PSScriptRoot/platform.ps1"
    $yes = [bool]$Auto; $extra = @()
    foreach ($a in $args) {
        if ($a -match '^--?(yes|y)$') { $yes = $true }
        elseif ($a -match '^--([a-z][a-z-]*)$') { $extra += '-' + (($Matches[1] -split '-' | ForEach-Object { $_.Substring(0, 1).ToUpper() + $_.Substring(1) }) -join '') }
        else { $extra += $a }
    }
    $ps = Get-PsHostPath
    $update = Join-Path $PSScriptRoot 'update.ps1'
    Write-Host ''
    Write-Host 'WoW Forever Bots - Update' -ForegroundColor Cyan
    'Checking for updates...'
    $log = (& $ps -NoProfile -File $update -CheckOnly 2>&1 | Out-String).TrimEnd()
    if ($log) { $log }
    $status = if ($log -match 'An update is available') { 'A new version is ready.' }
              elseif ($log -match 'up to date') { 'You are up to date.' }
              elseif ($log -match 'no (Linux|macOS) package') { "The newest release has no $($Matches[1]) package yet; nothing to install." }
              else { 'Could not check. Are you online?' }
    Write-Host ''
    Write-Host $status -ForegroundColor Cyan
    if ($log -notmatch 'An update is available') { exit 0 }
    if (-not $yes) {
        if ([Console]::IsInputRedirected) { 'Run again with -Yes to install it.'; exit 0 }
        $answer = Read-Host 'Update now? (Y/N)'
        if ($answer -notmatch '^\s*([Yy]|\u0414|\u0434|\u041D|\u043D)') { 'Nothing was changed.'; exit 0 }
    }
    Write-Host ''
    Write-Host 'Updating: please do not close this window...' -ForegroundColor Cyan
    Write-Host ''
    & $ps -NoProfile -File $update @extra
    $rc = $LASTEXITCODE
    Write-Host ''
    if ($rc -eq 0) {
        if ($extra -contains '-NoStart') { Write-Host 'Done.' -ForegroundColor Cyan } else { Write-Host 'Done. The server is running the new version.' -ForegroundColor Cyan }
    } else { Write-Host 'The update did not finish. See the text above.' -ForegroundColor Red }
    exit $rc
}
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
$here = $PSScriptRoot
$form = New-Object System.Windows.Forms.Form
$form.Text = 'WoW Forever Bots - Update'; $form.Size = New-Object System.Drawing.Size(640, 460); $form.StartPosition = 'CenterScreen'
$status = New-Object System.Windows.Forms.Label
$status.Location = New-Object System.Drawing.Point(12, 12); $status.Size = New-Object System.Drawing.Size(600, 24); $status.Text = 'Checking for updates...'
$status.Font = New-Object System.Drawing.Font('Segoe UI', 10, [System.Drawing.FontStyle]::Bold)
$btn = New-Object System.Windows.Forms.Button
$btn.Location = New-Object System.Drawing.Point(12, 44); $btn.Size = New-Object System.Drawing.Size(180, 34); $btn.Text = 'Update now'; $btn.Enabled = $false
$log = New-Object System.Windows.Forms.TextBox
$log.Location = New-Object System.Drawing.Point(12, 90); $log.Size = New-Object System.Drawing.Size(600, 320)
$log.Multiline = $true; $log.ScrollBars = 'Vertical'; $log.ReadOnly = $true; $log.Font = New-Object System.Drawing.Font('Consolas', 9)
$form.Controls.AddRange(@($status, $btn, $log))

# The updater runs as a hidden child process that writes to a file; a timer on the window tails that file
# (event handlers on process output do not work reliably in Windows PowerShell).
$script:proc = $null; $script:outFile = $null; $script:pos = 0; $script:onLine = $null; $script:onDone = $null
$timer = New-Object System.Windows.Forms.Timer; $timer.Interval = 400
function Read-NewText {
    if (-not (Test-Path $script:outFile)) { return '' }
    $fs = [IO.File]::Open($script:outFile, 'Open', 'Read', 'ReadWrite')
    try {
        [void]$fs.Seek($script:pos, 'Begin')
        $sr = New-Object IO.StreamReader($fs, [Text.Encoding]::UTF8)
        $t = $sr.ReadToEnd(); $script:pos = $fs.Position; return $t
    } finally { $fs.Dispose() }
}
$timer.Add_Tick({
    $t = Read-NewText
    if ($t) { & $script:onLine $t }
    if ($script:proc.HasExited) {
        $timer.Stop()
        $t = Read-NewText; if ($t) { & $script:onLine $t }
        $script:proc.WaitForExit()   # without this Windows PowerShell 5.1 can leave ExitCode empty for a process started with redirected output
        & $script:onDone $script:proc.ExitCode
    }
})
function Run-Updater($extraArgs, $onLine, $onDone) {
    $script:outFile = Join-Path $env:TEMP ('wf-update-' + [guid]::NewGuid().ToString('N') + '.txt'); $script:pos = 0
    $script:onLine = $onLine; $script:onDone = $onDone
    $argList = "-NoProfile -ExecutionPolicy Bypass -File `"$here\update.ps1`" $extraArgs"
    $script:proc = Start-Process powershell.exe -ArgumentList $argList -WindowStyle Hidden -PassThru -RedirectStandardOutput $script:outFile -RedirectStandardError ($script:outFile + '.err')
    $null = $script:proc.Handle   # Windows PowerShell 5.1 leaves ExitCode empty unless the process handle is read right after the start
    $timer.Start()
}

$script:updateAvailable = $false
function Check {
    $log.Text = ''
    Run-Updater '-CheckOnly' { param($t) $log.AppendText($t.Replace("`n", "`r`n")); if ($t -match 'An update is available') { $script:updateAvailable = $true } } {
        param($code)
        if ($script:updateAvailable) { $status.Text = 'A new version is ready.'; $btn.Enabled = $true }
        elseif ($log.Text -match 'up to date') { $status.Text = 'You are up to date.' }
        else { $status.Text = 'Could not check. Are you online?' }
    }
}
function Start-Update {
    $btn.Enabled = $false; $status.Text = 'Updating: please do not close this window...'; $log.Text = ''
    Run-Updater '' { param($t) $log.AppendText($t.Replace("`n", "`r`n")) } {
        param($code)
        $finished = ($code -eq 0) -or (($null -eq $code -or "$code" -eq '') -and $log.Text -match 'Installed version' -and $log.Text -notmatch 'Update stopped')
        if ($finished -and $log.Text -match 'You are up to date') { $status.Text = 'You are up to date.' } elseif ($finished) { $status.Text = 'Done. The server is running the new version.' } else { $status.Text = 'The update did not finish. See the text below.' }
        if ($finished -and $Auto) {
            $script:close = New-Object System.Windows.Forms.Timer; $script:close.Interval = 3000
            $script:close.Add_Tick({ $script:close.Stop(); $form.Close() })
            $script:close.Start()
        }
    }
}
$btn.Add_Click({ Start-Update })
$form.Add_Shown({ if ($Auto) { Start-Update } else { Check } })
[void]$form.ShowDialog()
