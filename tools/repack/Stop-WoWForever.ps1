# Stops worldserver (saves every character first), then bnetserver, then MySQL. Also ends a running auto-restart.
New-Item -ItemType File -Force (Join-Path $PSScriptRoot 'stop.flag') | Out-Null
. "$PSScriptRoot/platform.ps1"
try { . "$PSScriptRoot/console-send.ps1" } catch { Write-Warning "console-send.ps1: $($_.Exception.Message)" }
# worldserver first, so a player cannot log in again while it saves; with many bots saving can take a few minutes
if (Get-ServerProcess worldserver) { 'Saving characters and stopping worldserver (can take a few minutes with many bots)...' }
$how = 'not running'
if (Get-Command Stop-WorldserverSaved -ErrorAction SilentlyContinue) { $how = Stop-WorldserverSaved 600 }
elseif ($w = Get-ServerProcess worldserver | Select-Object -First 1) {
    # the console helper could not load: close the window as before (characters may not be saved)
    if ($IsUnixLike) { & kill -TERM $w.Id 2>$null; $how = 'timeout'; for ($i = 0; $i -lt 60; $i++) { if (Test-ProcessGone $w) { $how = 'stopped'; break }; Start-Sleep 1 } }
    else {
        $null = $w.CloseMainWindow()
        $how = if ($w.WaitForExit(60000)) { 'stopped' } else { 'timeout' }
    }
}
switch ($how) {
    'not running' { 'worldserver not running' }
    'stopped'     { 'worldserver saved and stopped' }
    default       {
        $w = Get-ServerProcess worldserver
        if ($w) { $w | Stop-Process -Force }
        'worldserver did not stop in time and was force-stopped; the last minutes of play may be lost'
    }
}
$p = Get-ServerProcess bnetserver
if (-not $p) { 'bnetserver not running' }
elseif ($IsUnixLike) {
    $p = $p | Select-Object -First 1
    # SIGTERM, then SIGKILL after a minute
    & kill -TERM $p.Id 2>$null
    for ($i = 0; $i -lt 60 -and -not (Test-ProcessGone $p); $i++) { Start-Sleep 1 }
    if (Test-ProcessGone $p) { 'bnetserver stopped' } else { Stop-Process -Id $p.Id -Force; 'bnetserver force-stopped' }
}
else {
    $null = $p.CloseMainWindow()
    if ($p.WaitForExit(60000)) { 'bnetserver stopped' } else { Stop-Process -Id $p.Id -Force; 'bnetserver force-stopped' }
}
$root = Split-Path $PSScriptRoot -Parent
# mysqladmin runs as a plain child process with its own redirected input and output. Started from the launcher (no console
# window), the old "& mysqladmin.exe" call failed with "The handle is invalid ... while getting the console mode" and MySQL
# kept running.
$admin = Join-Path $root "mysql/bin/mysqladmin$ExeSuffix"
. "$PSScriptRoot/mysql-helpers.ps1"
# Only the mysqld of this folder. One whose program the system does not show (run as administrator, or somebody's service) counts
# only when it listens on our port and its data is in this folder.
$mysqldPath = Get-OurMysqldPath $root
$refusal = $null; $hiddenPid = 0
$running = @(Get-ServerProcess mysqld)
if ($running) { $refusal = Get-MySqlStopRefusal $root }
if ($running | Where-Object { -not $_.Path }) {
    $port = Get-OurMySqlPort $root
    if ($IsUnixLike) { $o = Get-ListenerOwner $port; if ($o) { $hiddenPid = $o.Pid } }
    else { try { $hiddenPid = @(Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction Stop)[0].OwningProcess } catch { } }
}
function Get-OurMysqld { Get-ServerProcess mysqld | Where-Object { if ($_.Path) { Get-SamePath $_.Path $mysqldPath } else { -not $refusal -and $_.Id -eq $hiddenPid } } }
if (-not (Get-OurMysqld)) { 'MySQL not running' }
elseif ($refusal -and (Test-MySqlPort (Get-OurMySqlPort $root))) { Write-Warning "MySQL was not stopped: $refusal" }
else {
    if (-not $refusal) {
        try {
            $psi = New-Object System.Diagnostics.ProcessStartInfo $admin
            $psi.Arguments = "`"--defaults-file=$root/config/my.ini`" -u root shutdown"
            $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
            $psi.RedirectStandardInput = $true; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
            $m = [System.Diagnostics.Process]::Start($psi)
            $m.StandardInput.Close()
            $null = $m.StandardOutput.ReadToEndAsync(); $null = $m.StandardError.ReadToEndAsync()
            if (-not $m.WaitForExit(120000)) { try { $m.Kill() } catch { } }
        } catch { Write-Warning "mysqladmin: $($_.Exception.Message)" }
    }   # else it is starting or already shutting down: only wait for it
    $d = Get-OurMysqld
    if ($d) { $null = $d | Wait-Process -Timeout 120 -ErrorAction SilentlyContinue }
    if (Get-OurMysqld) { Write-Warning "MySQL is still running; close it with the Stop button again or restart $(if ($IsUnixLike) { 'the PC' } else { 'Windows' })." }
    else { 'MySQL stopped' }
}
. "$PSScriptRoot/BotChat.ps1"
Stop-BotChat $root   # Ollama, when the launcher installed it for bot chat
"Stopped."
