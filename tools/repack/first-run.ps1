# One-time database setup for the portable MySQL (port 3307, local only, so it never clashes with another MySQL).
# Creates the data dir, a random password for the 'trinity' user (stored in secrets\mysql.txt), the databases,
# and imports the world data from sql\world.sql and sql\hotfixes.sql (the full zip carries them; an install without them stops).
# Then writes the configs (make-tester-configs.ps1). Safe to re-run: it skips what exists, and a world or hotfixes dump that is
# there again (Install run again, or an update unpacked over the folder) replaces that whole database.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
. "$PSScriptRoot/platform.ps1"
if ($IsUnixLike) { Enter-SingleInstance 'install' 'Install' }
$mysqlBin = Join-Path (Join-Path $root 'mysql') 'bin'
New-Item -ItemType Directory -Force "$root/config", "$root/secrets" | Out-Null
if ($IsUnixLike) { & chmod 700 "$root/secrets" }   # the database password is kept there
if (-not (Test-Path "$root/config/my.ini")) {
    (Get-Content "$PSScriptRoot/templates/my.ini" -Raw).Replace('@ROOT@', ($root -replace '\\', '/')) | Set-Content "$root/config/my.ini" -Encoding ascii
}
# The mysql program reads a file in the character set of the Windows language unless told otherwise (gbk on Chinese Windows, for
# example). The dumps are utf8mb4, and read as gbk the Korean and Chinese texts swallow quotes: the import stops halfway, the world
# misses tables and the worldserver closes ("database structure is not up to date"). An install made before this line gets it here.
$ini = Get-Content "$root/config/my.ini"
if (-not ($ini -match '^\s*default-character-set\s*=')) {
    $ini = $ini -replace '^\[client\]\s*$', "[client]$([Environment]::NewLine)default-character-set=utf8mb4"
    Set-Content "$root/config/my.ini" $ini -Encoding ascii
}
. "$PSScriptRoot/mysql-helpers.ps1"
if ($IsUnixLike) {
    # The socket file goes to /tmp (the path of a socket may only be about 100 characters long, shorter than a path in the package can be);
    # the mysql program always uses the port. A my.ini without these lines gets them here.
    $ini = @(Get-Content "$root/config/my.ini"); $before = $ini -join "`n"
    if (-not ($ini -match '^\s*socket\s*=')) { $sock = "/tmp/forever-mysql-$(& id -u)-$(Get-OurMySqlPort $root).sock"; $ini = $ini | ForEach-Object { $_; if ($_ -match '^\[mysqld\]\s*$') { "socket=$sock" } } }
    if (-not ($ini -match '^\s*protocol\s*=')) { $ini = $ini | ForEach-Object { $_; if ($_ -match '^\[client\]\s*$') { 'protocol=tcp' } } }
    if (($ini -join "`n") -ne $before) { Set-Content "$root/config/my.ini" $ini -Encoding ascii }
}
# Feeds a dump to the mysql program (cmd and its < redirection do not exist on Linux: /bin/sh does the same).
function Import-SqlDump([string]$Db, [string]$Dump) {
    if ($IsUnixLike) {
        & /bin/sh -c 'dump=$1; shift; exec "$@" < "$dump"' sh $Dump "$mysqlBin/mysql" "--defaults-file=$root/config/my.ini" --default-character-set=utf8mb4 -u root $Db
        return
    }
    cmd /c "`"$mysqlBin\mysql.exe`" --defaults-file=`"$root\config\my.ini`" --default-character-set=utf8mb4 -u root $Db < `"$Dump`""
}
Repair-MovedFolder $root   # says so plainly when the folder path has letters MySQL cannot read, instead of "mysql initialize failed"
if (-not $IsUnixLike) { Update-VcRuntime $root }   # if mysqld still cannot run, the code below says so
if (-not (Test-Path "$root/mysql-data/mysql")) {
    # A data folder without the mysql system folder is what an earlier try that stopped halfway leaves (closed window, antivirus).
    # mysqld refuses to set up a folder with files in it, so every new try failed the same way. No database can be in it yet
    # (those are made after this step), so it is set aside, never deleted.
    $data = Join-Path $root 'mysql-data'
    $dbDirs = @('auth', 'characters', 'world', 'hotfixes', 'playerbot' | Where-Object { Test-Path (Join-Path $data $_) })
    if ((Test-Path $data) -and @(Get-ChildItem $data -Force -ErrorAction SilentlyContinue).Count -and -not $dbDirs) {
        $aside = "$data-unfinished-$(Get-Date -Format 'yyyyMMdd-HHmmss')"
        Rename-Item $data (Split-Path $aside -Leaf)
        Write-Host "Set aside the mysql-data folder of an earlier try that did not finish ($aside)."
    }
    # Its text goes into install.log too: printed straight to the console it is missing there, and the window closes with it.
    $eap = $ErrorActionPreference; $ErrorActionPreference = 'Continue'   # Windows PowerShell 5.1 stops on a native program's error text under 'Stop'
    $initArgs = @("--defaults-file=$root/config/my.ini", '--initialize-insecure', '--console')
    $logLines = @()
    if ($IsUnixLike) {
        # mysqld refuses a data folder that has any file in it, so its error log is kept outside it while the folder is set up and copied in afterwards
        $initLog = [IO.Path]::GetTempFileName()
        $initArgs = @("--defaults-file=$root/config/my.ini", "--log-error=$initLog", '--initialize-insecure')
        if ((& id -u) -eq '0') { $initArgs += '--user=root' }
    }
    $initOut = @(& "$mysqlBin/mysqld$ExeSuffix" @initArgs 2>&1 | ForEach-Object { "$_" })
    $code = $LASTEXITCODE
    $ErrorActionPreference = $eap
    if ($IsUnixLike) { $logLines = @(Get-Content $initLog -ErrorAction SilentlyContinue | ForEach-Object { "$_" }); Remove-Item $initLog -ErrorAction SilentlyContinue; $initOut += $logLines }
    $initOut | ForEach-Object { Write-Host $_ }
    if ($code) {
        if ($IsMacOS -and (($code -in 126, 127, 132, 133, 137) -or ($initOut -match 'dyld|Library not loaded|code signature|Operation not permitted'))) {
            throw "mysql/bin/mysqld could not run (code $code): macOS did not let it start (Gatekeeper blocks programs downloaded with a browser, or a library is missing). In Terminal run:  xattr -dr com.apple.quarantine `"$root`"   then run Install$CmdSuffix again."
        }
        if ($IsUnixLike -and (($code -in 126, 127) -or ($initOut -match 'error while loading shared libraries|cannot open shared object'))) {
            throw "mysql/bin/mysqld could not run (code $code): a system library is missing ($(@($initOut | Where-Object { $_ -match 'error while loading shared libraries|cannot open shared object' })[0])). Install it (on Debian/Ubuntu: libaio1 libnuma1; on Fedora: libaio numactl-libs; on Arch: libaio numactl), then run Install$CmdSuffix again."
        }
        if ($code -in $script:VcRuntimeExitCodes) {
            throw "mysql\bin\mysqld.exe could not run (code $('0x{0:X8}' -f $code)): a part of the Microsoft Visual C++ runtime (x64) is missing or damaged. Install it from https://aka.ms/vs/17/release/vc_redist.x64.exe (run the file, choose Repair or Install), restart the PC, then run Install.cmd again."
        }
        $why = Get-MySqlReason $initOut
        if (-not $initOut) { $why.Text = if ($IsMacOS) { 'MySQL printed nothing: macOS (Gatekeeper, quarantine) may have blocked mysql/bin/mysqld. In Terminal run:  xattr -dr com.apple.quarantine <this folder>  and run Install.command again.' } elseif ($IsUnixLike) { 'MySQL printed nothing: a security module (AppArmor, SELinux) or a noexec mount may have blocked mysql/bin/mysqld.' } else { 'MySQL printed nothing: an antivirus program may have blocked mysql\bin\mysqld.exe. Allow the WoW Forever Bots folder in it and run Install.cmd again.' } }
        $msg = "MySQL could not set up its data folder (code $code). $($why.Text)"
        if ($why.Line) { $msg += " MySQL said: $($why.Line)" }
        if ($why.Kind -eq 'leftover') { $msg += " Close every WoW Forever Bots window, restart the PC and run Install$CmdSuffix again." }
        throw $msg
    }
    if ($IsUnixLike -and $logLines.Count) { Add-Content "$root/mysql-data/mysql-error.log" $logLines }
}
Start-OurMySql $root
$pwFile = "$root/secrets/mysql.txt"
if (-not (Test-Path $pwFile)) {
    $pw = -join ((48..57) + (65..90) + (97..122) | Get-Random -Count 24 | ForEach-Object { [char]$_ })
    "mysql trinity: $pw" | Set-Content $pwFile -Encoding ascii
    if ($IsUnixLike) { & chmod 600 $pwFile }
}
Sync-TrinityUser $root
# optional prebuilt world data (wow-forever-db-*.zip unpacks sql\world.sql and sql\hotfixes.sql)
foreach ($db in 'world', 'hotfixes') {
    $dump = "$root/sql/$db.sql"
    if (Test-Path $dump) {
        # The dump replaces only the tables it carries. Over an earlier install (Install run again on a server folder, or an update
        # unpacked over it) every other table stayed, with rows from the old world: a later sql/custom file then read the old
        # forever_wf035_receipt, stopped with "wf035_unexpected_world_data" and the worldserver closed (a player, 2026-12-21).
        # The world and hotfixes databases hold only game data (characters and accounts are in their own databases), so each is
        # made new and empty before its dump goes in, and the result is the same as on a fresh install.
        $eap = $ErrorActionPreference; $ErrorActionPreference = 'Continue'   # Windows PowerShell 5.1 stops on a native program's error text under 'Stop'
        $reset = & "$mysqlBin/mysql$ExeSuffix" "--defaults-file=$root/config/my.ini" -u root -e "DROP DATABASE IF EXISTS $db; CREATE DATABASE $db DEFAULT CHARSET utf8mb4 COLLATE utf8mb4_unicode_ci;" 2>&1
        $code = $LASTEXITCODE; $ErrorActionPreference = $eap
        if ($code) { throw "Could not empty the $db database before the import: $(($reset | Out-String).Trim()) Close every WoW Forever Bots window (the server must not be running) and run Install$CmdSuffix again." }
        Sync-TrinityUser $root   # the database user's rights on the new database
        "Importing $db (a few minutes)..."
        Import-SqlDump $db $dump
        if ($LASTEXITCODE) { throw "Importing $db failed (the error is shown above). Run Install$CmdSuffix again; if it stops here again, post repack${PathSep}install.log in our Discord." }
    }
}
# Without the dump the world stays empty, and the worldserver's own import needs a TDB_full_world_forever file that no package
# carries: it closed at its first start with "Could not populate the World database" (a player, 2026-10-31). Say it here instead.
$haveWorld = & "$mysqlBin/mysql$ExeSuffix" "--defaults-file=$root/config/my.ini" -u root -N -e "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema='world'"
if ([int]$haveWorld -eq 0) {
    throw "The world database is empty and $root${PathSep}sql${PathSep}world.sql is missing, so the server cannot start. Unpack the full WoW-Forever-Bots zip again into this folder (choose to replace the files; your characters are kept), make sure sql${PathSep}world.sql is there, then run Install$CmdSuffix again."
}
# Shared bot database (roads, talent builds, names ...): the worldserver reads it while loading, before any migration runs,
# so it must exist before the first start. Only imported when still empty.
$haveShared = & "$mysqlBin/mysql$ExeSuffix" "--defaults-file=$root/config/my.ini" -u root -N -e "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema='playerbot'"
if ([int]$haveShared -eq 0) {
    foreach ($f in 'playerbot_shared_schema.sql', 'playerbot_shared_data.sql') {
        $p = "$root/sql/playerbot_shared/$f"
        if (Test-Path $p) {
            "Importing $f..."
            Import-SqlDump 'playerbot' $p
            if ($LASTEXITCODE) { throw "importing $f failed" }
        }
    }
}
# Admin account for the owner of this install: random password, saved only here. Testers get no GM and no default account;
# nothing is created in the database from this script (the account is made in the worldserver console, see README).
$adminFile = "$root/secrets/admin.txt"
if (-not (Test-Path $adminFile)) {
    $apw = -join ((48..57) + (65..90) + (97..122) | Get-Random -Count 20 | ForEach-Object { [char]$_ })
    "admin account: admin@local$([Environment]::NewLine)admin password: $apw" | Set-Content $adminFile -Encoding ascii
    if ($IsUnixLike) { & chmod 600 $adminFile }
    "Admin login written to $adminFile (keep it private)."
}
& "$PSScriptRoot/make-tester-configs.ps1"
try { & "$PSScriptRoot/make-shortcuts.ps1" -NoDesktop } catch { Write-Warning "Start Menu shortcuts not created: $($_.Exception.Message)" }
"First-run setup done. Next: Start-WoWForever.ps1"
