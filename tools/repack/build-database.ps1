# Builds the two game database dumps the package carries (sql/world.sql, sql/hotfixes.sql) from source, the way the Windows package's
# dumps were made ("from a FRESH install"): a throw-away MySQL, empty databases, the worldserver imports the base files and applies every
# file of sql/updates and sql/custom of the checkout (worldserver -u), then each database is dumped. Nothing needs the Windows zip.
#
#   pwsh build-database.ps1 [-OutDir DIR] [-MysqlDir DIR] [-Worldserver FILE] [-SourceDir DIR] [-Force]
#
#   -OutDir       where world.sql and hotfixes.sql go (default build/cache/db); they are reused while the inputs (the SQL files of the
#                 checkout, the worldserver, the base files, this script) are the same, -Force makes them again
#   -MysqlDir     a portable MySQL 8.4 folder (default: build/cache/mysql, unpacked from the same tarball build-package.ps1 uses)
#   -Worldserver  the worldserver program (default: the build of build-server.ps1)
#   -SourceDir    the TrinityCore checkout (default: $env:TRINITYCORE_DIR, else a karrz1-TrinityCore folder next to the repository); its sql/ folder is what the worldserver applies
#
# The base files are the "Forever database" release of the project (TrinityCore TDB 1210.26091 + every sql/updates and sql/custom file at
# the time of the release); they are downloaded once into build/cache/. The worldserver applies everything added to the checkout since.
# Needs about 6 GB of free disk space while it runs, and 7z (or bsdtar), curl. Runs on Linux and macOS (Homebrew: sevenzip, or the bsdtar that comes with macOS).
param(
    [string]$OutDir = '',
    [string]$MysqlDir = '',
    [string]$Worldserver = '',
    [string]$SourceDir = '',
    [switch]$Force
)
if (-not ($IsLinux -or $IsMacOS)) { throw 'build-database.ps1 is Linux and macOS only (the Windows package carries dumps made on Windows; use build-package.ps1 -WorldDumpZip there).' }
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/platform.ps1"
. "$PSScriptRoot/linux-common.ps1"

$Cache = Get-ForeverCacheDir
if (-not $OutDir) { $OutDir = "$Cache/db" }
$OutDir = [IO.Path]::GetFullPath($OutDir)
$Src = if ($SourceDir) { [IO.Path]::GetFullPath($SourceDir).TrimEnd('/', '\') } else { Find-TrinityCoreSource }
if ($MysqlDir) { $MysqlDir = [IO.Path]::GetFullPath($MysqlDir) }
if ($Worldserver) { $Worldserver = [IO.Path]::GetFullPath($Worldserver) } else { $Worldserver = "$Src/build/bin/Release/bin/worldserver" }

$TdbTag = 'forever-tdb-2026-10-14'
$TdbArchive = 'TDB_full_forever_2026_10_14.7z'
$TdbUrl = "https://github.com/Karrz1/TrinityCore/releases/download/$TdbTag/$TdbArchive"
$TdbSha256 = '373cdca7963927d4d67933032b4b858a811eae0af960d4de4ff19833a88d4f41'

function Test-TcpPortFree([int]$Port) {
    if ($IsLinux -and (Get-Command ss -ErrorAction SilentlyContinue)) { return -not (& ss -H -ltn "sport = :$Port" 2>$null) }
    # macOS has no ss, and a minimal Linux may lack it (iproute2): binding the port is the test
    $l = New-Object Net.Sockets.TcpListener([Net.IPAddress]::Loopback, $Port)
    try { $l.Start(); return $true } catch { return $false } finally { $l.Stop() }
}
function Test-Executable([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return $false }
    & test -x $Path
    $LASTEXITCODE -eq 0
}

if (-not (Test-Executable $Worldserver)) { Fail "$Worldserver not built (run build-server.ps1)." }
if (-not ((Test-Path -LiteralPath "$Src/sql/updates" -PathType Container) -and (Test-Path -LiteralPath "$Src/sql/custom" -PathType Container))) {
    Fail "$Src/sql is not a checkout of the forever-bots branch."
}

# The base files the worldserver asks for come from revision_data.h.in.cmake; the release must carry exactly those.
$revText = Get-Content -LiteralPath "$Src/revision_data.h.in.cmake" -Raw
$worldBase = $null; $hotfixesBase = $null
if ($revText -match '(?m)^#define DATABASE_FULL_DATABASE *"([^"\r\n]*)"') { $worldBase = $Matches[1] }
if ($revText -match '(?m)^#define DATABASE_HOTFIXES_DATABASE *"([^"\r\n]*)"') { $hotfixesBase = $Matches[1] }
if (-not $worldBase -or -not $hotfixesBase) { Fail "base file names not found in $Src/revision_data.h.in.cmake." }

# ---- up to date? --------------------------------------------------------------------------------------------------------------
$lines = New-Object Collections.Generic.List[string]
$lines.Add((Get-Sha256Hex $Worldserver))
$lines.Add((Get-Sha256Hex $PSCommandPath))
$lines.Add("$TdbSha256 $worldBase $hotfixesBase")
$rels = New-Object Collections.Generic.List[string]
foreach ($sub in 'base', 'updates', 'custom') {
    if (-not (Test-Path -LiteralPath "$Src/sql/$sub")) { continue }
    foreach ($f in Get-ChildItem -LiteralPath "$Src/sql/$sub" -Recurse -File -Force) { $rels.Add($f.FullName.Substring($Src.Length + 5)) }
}
$relArr = $rels.ToArray()
[Array]::Sort($relArr, [StringComparer]::Ordinal)
foreach ($r in $relArr) { $lines.Add("$(Get-Sha256Hex "$Src/sql/$r")  $r") }
$sha = [Security.Cryptography.SHA256]::Create()
$Stamp = ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes(($lines -join "`n") + "`n"))) -replace '-', '').ToLowerInvariant()
$sha.Dispose()
$oldStamp = ''
if (Test-Path -LiteralPath "$OutDir/stamp") { $oldStamp = (Get-Content -LiteralPath "$OutDir/stamp" -Raw).Trim() }
$haveDumps = $true
foreach ($n in 'world.sql', 'hotfixes.sql') {
    if (-not ((Test-Path -LiteralPath "$OutDir/$n") -and (Get-Item -LiteralPath "$OutDir/$n").Length -gt 0)) { $haveDumps = $false }
}
if (-not $Force -and $haveDumps -and $oldStamp -eq $Stamp) {
    Write-Host "Database dumps are up to date: $OutDir"
    return
}

# ---- tools and downloads --------------------------------------------------------------------------------------------------------
$unpack = $null
foreach ($c in '7zz', '7z', '7za') { if (Get-Command $c -ErrorAction SilentlyContinue) { $unpack = $c; break } }
if (-not $unpack -and -not (Get-Command bsdtar -ErrorAction SilentlyContinue)) { Fail '7z (p7zip; Homebrew: sevenzip) or bsdtar is needed to unpack the base files.' }
function Expand-BaseArchive([string]$Archive, [string]$Dest) {
    if ($unpack) { & $unpack x -y "-o$Dest" $Archive *> $null } else { & bsdtar -xf $Archive -C $Dest *> $null }
    if ($LASTEXITCODE -ne 0) { Fail "could not unpack $Archive." }
}

New-Item -ItemType Directory -Force -Path $Cache | Out-Null
if ((Get-FreeDiskGB $Cache) -lt 6) { Fail "less than 6 GB free on the disk of $Cache; the database build needs about 6 GB." }
Save-Download -Url $TdbUrl -Path "$Cache/$TdbArchive"
if ((Get-Sha256Hex "$Cache/$TdbArchive") -ne $TdbSha256) { Fail "$Cache/$TdbArchive does not match its SHA-256; delete it and run again." }

if (-not $MysqlDir) {
    $MysqlDir = "$Cache/mysql"
    if (-not (Test-Executable "$MysqlDir/bin/mysqld")) {
        if (Test-Path -LiteralPath $MysqlDir) { Remove-Item -LiteralPath $MysqlDir -Recurse -Force }
        Expand-PortableMysql -Dest $MysqlDir
    }
}
foreach ($p in 'mysqld', 'mysql', 'mysqladmin', 'mysqldump') {
    if (-not (Test-Executable "$MysqlDir/bin/$p")) { Fail "$MysqlDir/bin/$p missing." }
}

# ---- throw-away MySQL ----------------------------------------------------------------------------------------------------------
$rnd = New-Object Random
$tag = -join (1..6 | ForEach-Object { 'abcdefghijklmnopqrstuvwxyz0123456789'[$rnd.Next(36)] })
$W = "$Cache/db-work.$tag"
$Sock = "/tmp/forever-db-$tag.sock"   # a socket path may only be about 100 characters long
$mysqld = $null
try {
    New-Item -ItemType Directory -Force -Path $W | Out-Null

    $port = 0
    for ($i = 0; $i -lt 50; $i++) {
        $p = 20000 + $rnd.Next(30000)
        if (Test-TcpPortFree $p) { $port = $p; break }
    }
    if ($port -eq 0) { Fail 'no free TCP port found.' }
    $pwBytes = New-Object byte[] 12
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($pwBytes)
    $pw = ([BitConverter]::ToString($pwBytes) -replace '-', '').ToLowerInvariant()
    $userArgs = @(); if ((& id -u) -eq '0') { $userArgs = @('--user=root') }
    $myBin = "$MysqlDir/bin"
    $clientArgs = @('--no-defaults', '--protocol=tcp', '-h127.0.0.1', "-P$port", '-uroot')

    Write-Host "Setting up a temporary MySQL (port $port)..."
    foreach ($d in 'data', 'run', 'conf.d', 'logs') { New-Item -ItemType Directory -Path "$W/$d" | Out-Null }
    & "$myBin/mysqld" --no-defaults --initialize-insecure "--basedir=$MysqlDir" "--datadir=$W/data" "--log-error=$W/init.log" @userArgs *> $null
    if ($LASTEXITCODE -ne 0) {
        if (Test-Path -LiteralPath "$W/init.log") { [Console]::Error.WriteLine((Get-Content -LiteralPath "$W/init.log" -Raw)) }
        if ($IsMacOS) { Fail 'mysqld could not set up its data folder (see above).' }
        Fail 'mysqld could not set up its data folder (a missing system library? Debian/Ubuntu: libaio1 libnuma1; Arch: libaio numactl).'
    }
    $mysqld = Start-DetachedProgram -ExePath "$myBin/mysqld" -WorkDir $W -Log "$W/mysqld.out" -Arguments (@(
        '--no-defaults', "--basedir=$MysqlDir", "--datadir=$W/data", "--port=$port", '--bind-address=127.0.0.1', "--socket=$Sock", '--mysqlx=0',
        '--skip-log-bin', '--character-set-server=utf8mb4', '--collation-server=utf8mb4_unicode_ci', '--max_allowed_packet=256M',
        '--innodb_buffer_pool_size=1G', '--innodb_flush_log_at_trx_commit=2', "--log-error=$W/mysqld.log") + $userArgs)
    for ($i = 1; $i -le 120; $i++) {
        & "$myBin/mysqladmin" @clientArgs ping *> $null
        if ($LASTEXITCODE -eq 0) { break }
        if (Test-ProcessGone $mysqld) {
            if (Test-Path -LiteralPath "$W/mysqld.log") { [Console]::Error.WriteLine((Get-Content -LiteralPath "$W/mysqld.log" -Raw)) }
            Fail 'mysqld stopped.'
        }
        if ($i -ge 120) { Fail 'mysqld did not come up.' }
        Start-Sleep -Seconds 1
    }
    $cs = 'DEFAULT CHARSET utf8mb4 COLLATE utf8mb4_unicode_ci'
    & "$myBin/mysql" @clientArgs --default-character-set=utf8mb4 -e "CREATE USER 'trinity'@'%' IDENTIFIED BY '$pw'; GRANT ALL ON *.* TO 'trinity'@'%'; CREATE DATABASE auth $cs; CREATE DATABASE characters $cs; CREATE DATABASE world $cs; CREATE DATABASE hotfixes $cs;"
    if ($LASTEXITCODE -ne 0) { Fail 'could not create the databases.' }

    # ---- worldserver: import the base files, apply every update -----------------------------------------------------------------
    Write-Host 'Unpacking the base files...'
    Expand-BaseArchive "$Cache/$TdbArchive" "$W/run"
    foreach ($f in $worldBase, $hotfixesBase) {
        if (-not ((Test-Path -LiteralPath "$W/run/$f") -and (Get-Item -LiteralPath "$W/run/$f").Length -gt 0)) {
            Fail "$TdbArchive does not hold $f (named in revision_data.h.in.cmake): set `$TdbTag, `$TdbArchive, `$TdbSha256 in this script to the release the branch expects."
        }
    }
    # the four databases are opened with updates on: auth and characters get their base files (the worldserver cannot start without their tables)
    $conf = @"
[worldserver]
LoginDatabaseInfo     = "127.0.0.1;$port;trinity;$pw;auth"
WorldDatabaseInfo     = "127.0.0.1;$port;trinity;$pw;world"
CharacterDatabaseInfo = "127.0.0.1;$port;trinity;$pw;characters"
HotfixDatabaseInfo    = "127.0.0.1;$port;trinity;$pw;hotfixes"
SourceDirectory       = "$Src"
MySQLExecutable       = "$myBin/mysql"
Updates.EnableDatabases = 15
Updates.AutoSetup       = 1
DataDir = "."
LogsDir = "$W/logs"
Appender.Console = 1,3,0
Logger.root = 4,Console
Logger.server = 3,Console
Logger.sql.updates = 3,Console

"@
    [IO.File]::WriteAllText("$W/worldserver.conf", $conf)
    Write-Host 'Importing the base files and applying the updates (several minutes)...'
    & /bin/sh -c 'cd "$1" || exit 1; log=$2; shift 2; exec "$@" </dev/null >"$log" 2>&1' forever-ws "$W/run" "$W/worldserver.log" $Worldserver -c "$W/worldserver.conf" --config-dir "$W/conf.d" -u
    if ($LASTEXITCODE -ne 0) {
        Get-Content -LiteralPath "$W/worldserver.log" -Tail 40 | ForEach-Object { [Console]::Error.WriteLine($_) }
        Fail 'worldserver -u failed (see above).'
    }
    if (-not (Select-String -LiteralPath "$W/worldserver.log" -Pattern 'World database is up-to-date|Applied .* quer' -Quiet)) {
        Get-Content -LiteralPath "$W/worldserver.log" -Tail 40 | ForEach-Object { [Console]::Error.WriteLine($_) }
        Fail 'worldserver -u did not update the world database.'
    }

    # ---- dumps -------------------------------------------------------------------------------------------------------------------
    # One database each, without CREATE DATABASE / USE (the installer picks the database), without the updater's own check table.
    New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
    foreach ($db in 'world', 'hotfixes') {
        Write-Host "Dumping $db..."
        & "$myBin/mysqldump" @clientArgs --default-character-set=utf8mb4 --skip-comments --single-transaction --quick --hex-blob `
            --set-gtid-purged=OFF --no-tablespaces "--ignore-table=$db.updates_apply_check" "--result-file=$OutDir/$db.sql.part" $db
        if ($LASTEXITCODE -ne 0) { Fail "mysqldump of $db failed." }
        if (-not ((Test-Path -LiteralPath "$OutDir/$db.sql.part") -and (Get-Item -LiteralPath "$OutDir/$db.sql.part").Length -gt 0)) { Fail "dump of $db is empty." }
        Move-Item -LiteralPath "$OutDir/$db.sql.part" -Destination "$OutDir/$db.sql" -Force
    }
    [IO.File]::WriteAllText("$OutDir/stamp", "$Stamp`n")
    Write-Host "Database dumps: $OutDir/world.sql, $OutDir/hotfixes.sql"
} finally {
    # stop the throw-away mysqld (it gets 60 s to shut down cleanly), then remove its folder and socket
    if ($mysqld -and -not (Test-ProcessGone $mysqld)) {
        & kill $mysqld.Id 2>$null
        for ($i = 0; $i -lt 60; $i++) { if (Test-ProcessGone $mysqld) { break }; Start-Sleep -Seconds 1 }
        if (-not (Test-ProcessGone $mysqld)) { & kill -9 $mysqld.Id 2>$null }
    }
    Remove-Item -LiteralPath $W, $Sock, "$Sock.lock" -Recurse -Force -ErrorAction SilentlyContinue
}
