# Starts MySQL, bnetserver and worldserver from the repack folder and waits until the world is up.
# Package layout: <root>\{server\, mysql\, config\my.ini, repack\ (this script), certs\, data\}
#   -PrepareOnly: everything before the servers start (MySQL, game data, passwords, settings, accepted client builds, port check),
#   then stop. The launcher runs this before it starts the servers itself, so its start is the same as this one. It looks for this
#   switch in the file: without it (0.1.39 to 0.1.44) the launcher skips all of this. A problem that does not keep the server from
#   running is only reported here, so this never stops a start that would have worked.
param([switch]$PrepareOnly)
$root = Split-Path $PSScriptRoot -Parent
# Write-Warning itself can stop a script: run hidden by the launcher, Windows PowerShell 5.1 sometimes cannot read the console it
# writes the warning to ("invalid handle" 0x6, GetConsoleScreenBufferInfo) and the warning becomes the error that ends the update
# (a player, 0.1.43 update, 16 Dec 2026). A warning must never stop anything: when the console fails, it goes out as plain text.
function Write-Warning { param([Parameter(Position = 0, ValueFromPipeline = $true)][string]$Message) process { try { Microsoft.PowerShell.Utility\Write-Warning $Message } catch { "WARNING: $Message" } } }
Remove-Item (Join-Path $PSScriptRoot 'stop.flag') -ErrorAction SilentlyContinue
. "$PSScriptRoot/platform.ps1"
. "$PSScriptRoot/mysql-helpers.ps1"
. "$PSScriptRoot/ClientBuild.ps1"   # first: on Windows without a console it replaces Write-Host by one that leaves the colours out
# A folder moved or copied after the install (F:\Games2\wowforever to F:\wowforever, D:\forever to C:\forever: player reports
# 11-01) still has the old place in its settings and shortcuts, and on another PC lacks the certificate trust and the hosts entry.
# Only Install.cmd puts all of that right, so nothing is started until it ran once here.
$movedFrom = Get-MovedFrom $root
if ($movedFrom) {
    if (-not $PrepareOnly) { throw (Get-MovedMessage $root $movedFrom) }
    Repair-MovedFolder $root   # the paths in the settings; the server runs with that
    Write-Warning (Get-MovedMessage $root $movedFrom)
}
$advice = Get-VcRuntimeAdvice $root   # said, never a reason not to start: a server that runs today keeps running
if ($advice) { Write-Warning $advice }
# the bots need the pathfinding data (mmaps); without it they walk in straight lines and fall through the ground.
# If it is not finished, build it now (shows progress), then start the server.
$dataOk = $false
try { $dataOk = [bool](& "$PSScriptRoot/ensure-data.ps1" -KeepUsable:$PrepareOnly | Select-Object -Last 1) } catch { if (-not $PrepareOnly) { throw }; Write-Warning "Checking the game data: $($_.Exception.Message)" }
if (-not $dataOk -and $PrepareOnly -and (Test-Path "$root/server/data/dbc") -and -not @(Get-MissingStartZoneData "$root/server/data").Count) {
    Write-Warning 'The game data is not complete (see above). The server can run with it, so it is started; bots may walk badly in some places.'
    $dataOk = $true
}
if (-not $dataOk) { throw "The game data is not finished, so the server was not started. Start again (menu 1) to continue, or run Install$CmdSuffix." }
# Under -PrepareOnly a login that works already is left as it is (a player's own database or password).
if ($PrepareOnly -and (Test-Path "$root/mysql/bin/mysql$ExeSuffix") -and -not (Test-WorldDbLogin $root)) { 'The database is running and lets the server in.' }
elseif ($PrepareOnly -and -not (Test-Path "$root/mysql/bin/mysqld$ExeSuffix") -and (Test-MySqlPort (Get-OurMySqlPort $root))) { Write-Warning "The database program (mysql${PathSep}bin${PathSep}mysqld$ExeSuffix) is not in this folder, but a database is running on its port, so that one is used as it is." }
else {
    Start-OurMySql $root
    if (-not $PrepareOnly -or (Test-WorldDbLogin $root)) {
        Sync-TrinityUser $root   # repairs an install whose first database step left the user without its password
        Sync-ConfDbPassword $root   # and the servers' settings log in with that same password
    }
}
. "$PSScriptRoot/HostForOthers.ps1"
Sync-HostForOthers $root   # only while Host-For-Others.cmd has hosting on: settings an update rewrote, a changed internet address
$dir = Join-Path $root 'server'
$logDir = Join-Path $dir 'logs'
. "$PSScriptRoot/ClientLanguage.ps1"
Set-ClientLanguageConf $dir
. "$PSScriptRoot/WorldUp.ps1"
Repair-OldWorldLeftovers $root
Repair-ServerConf $dir   # a bnetserver.conf/worldserver.conf with no [section] line is written again from its .dist
try { & "$PSScriptRoot/conf-update-0145.ps1" -Conf (Join-Path $dir 'worldserver.conf') } catch { Write-Warning "Could not bring worldserver.conf to the 0.1.45 defaults: $($_.Exception.Message)" }   # once per install
Repair-ConfDir $dir
Sync-NetworkKeys $dir
Sync-LocalSettings $dir
Sync-BotClothesSettings $dir
Remove-ShippedLeftovers $root   # files of the build PC that 0.1.34 to 0.1.39.1 shipped (server\BotBridge), while still unchanged
. "$PSScriptRoot/ConfigCheck.ps1"
# the same setting twice in one file (or a broken line) makes the server close at once with the reason only in its own window
$cfg = Test-ServerConfig $dir
$cfg.Lines
if (-not $cfg.Ok -and -not (Get-ServerProcess worldserver)) { throw "A settings file has a problem the server stops on (see PROBLEM above: file and line number). Fix that line, save, and start again. Check-Config$CmdSuffix in the main folder runs this check on its own." }
$dups = @(Test-ConfDuplicates $dir)
if ($dups.Count) { $dups | ForEach-Object { Write-Warning $_ }; throw "The server was not started: a setting is in two files of server${PathSep}worldserver.conf.d (see above)." }
. "$PSScriptRoot/ClientBuild.ps1"
Sync-AlsoAcceptBuilds $root
Sync-UntestedBuildRows $root
. "$PSScriptRoot/BotChat.ps1"
Start-BotChat $root   # Ollama, only when bot chat is switched on
Test-GamePorts $root   # 1119/8081/8085 free and not kept by Windows (else a clear reason instead of a server that closes)
if ($PrepareOnly) { 'Ready to start.'; exit 0 }
foreach ($exe in 'worldserver', 'bnetserver') {
    if (Get-ServerProcess $exe) { "$exe already running"; continue }
    $since = (Get-Date).AddMinutes(-1)
    if ($IsUnixLike) {
        New-Item -ItemType Directory -Force $logDir | Out-Null
        Start-ServerProgram "$dir/$exe" (Get-ServerArguments "$dir/$exe.conf") $dir "$logDir/$exe.console.log"
    } else { Start-Process "$dir/$exe.exe" -WorkingDirectory $dir -WindowStyle Minimized }
    "$exe started"
    if ($exe -eq 'worldserver') {
        # bnetserver must start after worldserver has applied the DB updates
        "The worldserver $(if ($IsUnixLike) { 'is' } else { 'window stays' }) quiet while it loads; progress is in server${PathSep}logs${PathSep}Server.log. The first start can take several minutes."
        $deadline = (Get-Date).AddMinutes(30)
        do { Start-Sleep 5 } until ((Test-WorldInitialized $logDir $since) -or
                                    -not (Get-ServerProcess worldserver) -or (Get-Date) -gt $deadline)
        if (-not (Get-ServerProcess worldserver)) {
            # the worldserver could not log in to the database: another MySQL on our port (an older install still running) is the usual reason
            if (Select-String -Path (Join-Path $logDir 'Server.log') -Pattern 'DatabasePool .* NOT opened' -Quiet -ErrorAction SilentlyContinue) {
                $why = Select-String -Path (Join-Path $logDir 'DBErrors.log'), (Join-Path $logDir 'Server.log') -Pattern 'Could not connect to MySQL database at .*' -ErrorAction SilentlyContinue | Select-Object -Last 1
                if ($why) { "MySQL said: $($why.Matches[0].Value)" }
                else { $why = Test-WorldDbLogin $root; if ($why) { "Logging in the way the worldserver does, MySQL said: $why" } else { 'Logging in the way the worldserver does works now: something on this PC blocked or broke the worldserver''s own connection (a VPN, zapret/GoodbyeDPI or another traffic filter, or a firewall).' } }
                throw "worldserver could not open its databases and closed. Usually another MySQL is running on port $(Get-OurMySqlPort $root), most often from an older WoW Forever Bots folder: stop it (option 2 in its menu, or restart the PC) and start again. If that does not help, $(if ($IsUnixLike) { 'run' } else { 'double-click' }) Bug-Report$CmdSuffix in the main folder and post the $(if ($IsUnixLike) { 'archive' } else { 'zip' }) in our Discord."
            }
            if ($advice) { throw "worldserver exited. $advice" }
            throw "worldserver exited; $(if ($IsUnixLike) { 'run' } else { 'double-click' }) Bug-Report$CmdSuffix in the main folder and post the $(if ($IsUnixLike) { 'archive' } else { 'zip' }) in our Discord"
        }
        if (-not (Test-WorldInitialized $logDir $since)) { Write-Warning "No ""World initialized"" line after 30 minutes. Starting bnetserver anyway so you can try to log in; check server${PathSep}logs${PathSep}Server.log." }
        else { 'World initialized. Starting bnetserver (the login server)...' }
        # The base database adds the PvP, RP and Hardcore realms (71, 72, 73) too, but this package runs one realm (Trinity, id 70).
        # A realmlist flag cannot hide a realm (an offline one is still listed, greyed out), so remove those three rows.
        # Only these ids are touched. Safe to run every start.
        # Under the update (ErrorActionPreference Stop, output to the launcher) any text mysql writes to its error output was a stop here,
        # before bnetserver started: run it with Continue, keep its text and only say what went wrong.
        $eapSaved = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        try {
            $out = & "$root/mysql/bin/mysql$ExeSuffix" "--defaults-file=$root/config/my.ini" -u root auth -e "DELETE FROM realmcharacters WHERE realmid IN (71,72,73); DELETE FROM realmlist WHERE id IN (71,72,73)" 2>&1
            if ($LASTEXITCODE -ne 0) { "Could not remove the unused realms (the server works anyway): $((@($out) | ForEach-Object { "$_" }) -join ' ')" }
        } catch { "Could not remove the unused realms (the server works anyway): $($_.Exception.Message)" }
        finally { $ErrorActionPreference = $eapSaved }
    }
}
. "$PSScriptRoot/ClientBuild.ps1"
Test-ClientBuild $root
"Server is up. Now start the game with the WoW Forever launcher (WowForeverLauncher$ExeSuffix) and keep its window open."
# friendly hint only; never blocks or fails the start
try {
    if ($IsUnixLike) { & (Get-PsHostPath) -NoProfile -File "$PSScriptRoot/update.ps1" -Quiet *> $null; $code = $LASTEXITCODE }
    else { $code = (Start-Process powershell -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSScriptRoot\update.ps1`"", '-Quiet' -Wait -PassThru -WindowStyle Hidden).ExitCode }
    if ($code -eq 10) { "A new version is available. $(if ($IsUnixLike) { 'Run' } else { 'Double-click' }) Update-WoWForever$CmdSuffix (in the main folder) to install it." }
} catch { }
