# Builds the game data from YOUR OWN WoW Forever client (build 70707): maps, vmaps and the pathfinding data (mmaps) for EVERY map.
# The bots need the mmaps to walk; the server must not be started before this has finished.
#   .\extract-data.ps1 -Client "C:\WoW Forever Client"
# Safe to run again after an interruption: finished stages are skipped and the long stage (mmaps) continues where it stopped.
# Needs about 45 GB free while it runs (the intermediate Buildings folder is about 40 GB and is removed at the end); the finished data is about 2 GB.
# Threads: worker count of the map tools (vmap4extractor, vmap4assembler, mmaps_generator). Default: half of the logical cores (at least 1), so the
# computer stays usable; -Threads N or the environment variable FOREVER_EXTRACT_THREADS changes it. Fewer threads also need less memory.
param([Parameter(Mandatory)][string]$Client, [int]$Threads = 0, [string]$SeedFrom)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/platform.ps1"
if ($IsUnixLike) { Enter-SingleInstance 'install' 'Install' }
$root = Split-Path $PSScriptRoot -Parent
$server = Join-Path $root 'server'
$data = Join-Path $server 'data'
# Windows: the tools write next to themselves in server\ and the result is moved into server\data at the end. Linux: they run in
# server/data (their output and the stage markers go there) and the result is already in place.
$work = if ($IsUnixLike) { $data } else { $server }
$installCmd = if ($IsUnixLike) { "Install$CmdSuffix" } else { 'Install.cmd' }
if (-not (Test-Path -LiteralPath (Join-Path $Client '.build.info'))) { throw "$Client does not look like a WoW folder (.build.info missing)" }
$tool = Join-Path $PSScriptRoot 'extract_client_data.ps1'
if (-not (Test-Path $tool)) { $tool = Join-Path $root 'tools/extract_client_data.ps1' }
if (-not (Test-Path $tool)) { throw 'extract_client_data.ps1 is missing from the package.' }
. (Join-Path $PSScriptRoot 'ClientBuild.ps1')
. (Join-Path $PSScriptRoot 'mysql-helpers.ps1')
$advice = Get-VcRuntimeAdvice $root   # the map tools need the same Visual C++ runtime as the server
if ($advice) { Write-Warning $advice }
# nothing built yet and clearly too little room: say it now, not after half an hour with a full disk (and before a usable set loses its marker)
$freeGb = Get-FreeDiskGB $server
$noRoom = if ($freeGb -lt 40 -and -not (Test-Path (Join-Path $work '.extract-vmaps.done')) -and -not (Test-Path (Join-Path $work 'Buildings'))) {
    $where = if ($IsUnixLike) { "in $server" } else { "on drive $($server.Substring(0, 2))" }
    "Not enough free space $where for the game data: $freeGb GB free, about 45 GB are needed while it is built (about 2 GB stay). Free at least $(45 - $freeGb) GB more, or move this folder to a drive with more room, then run $installCmd again."
}
if (Test-Path (Join-Path $data '.extract-complete')) {
    # a marker left by an extraction that did not really finish (start-zone tiles missing) is removed, and the data is built again
    $gone = @(Get-MissingStartZoneData $data)
    if (-not $gone.Count -and -not (Test-DungeonDataStale $data)) { 'The game data is already complete. Nothing to do.'; return }
    if ($gone.Count) { Write-Warning ("The game data was marked complete, but the server can't start without these files: " + ($gone -join ', ') + '. Building the game data again.') }
    else { Write-Warning ("The game data was made before the game had the new WoW Forever dungeons (" + (@(Get-MissingDungeonData $data) -join '; ') + '). Building the game data again.') }
    if ($noRoom) { throw $noRoom }
    Remove-Item (Join-Path $data '.extract-complete') -Force
}

# -SeedFrom <server\data of an earlier install>: its data is copied first (a clone where the file system has one), so a complete set needs no
# extraction at all and a partial one only the stages whose files are missing.
$seedStatus = $null
if ($SeedFrom) {
    $seedStatus = Get-GameDataStatus $SeedFrom $root
    if ($seedStatus.State -notin 'complete', 'partial') {
        Write-Warning "No usable game data in ${SeedFrom}$(if ($seedStatus.Note) { ': ' + $seedStatus.Note }); extracting from the client."
        $seedStatus = $null
    }
}
if ($seedStatus -and $seedStatus.State -eq 'complete' -and -not (Test-Path -LiteralPath (Join-Path $data 'maps'))) {
    Write-Host "Game data of an earlier install found in $SeedFrom ($($seedStatus.Maps) map files, $($seedStatus.Mmaps) pathing maps). Copying it; no extraction needed."
    if ((Import-GameData $SeedFrom $data) -and -not @(Get-MissingStartZoneData $data).Count) {
        Set-ExtractMarker $root $data
        $global:LASTEXITCODE = 0
        "Done. The game data is in $data."
        return
    }
    Write-Warning 'Copying the game data failed; extracting it from the client instead.'
    foreach ($d in $script:GameDataFolders) { Remove-Item -LiteralPath (Join-Path $data $d) -Recurse -Force -ErrorAction SilentlyContinue }
    $seedStatus = $null
}

Write-Host ''
Write-Host 'GAME DATA: this takes about 10 to 20 minutes on a modern PC, longer on an older one (maps, then the pathfinding data for every map).' -ForegroundColor Yellow
Write-Host "It needs about 45 GB free while it runs and leaves about 2 GB. Free on this drive now: $freeGb GB." -ForegroundColor Yellow
Write-Host "You can leave the computer running and do something else. If it is interrupted, run $installCmd again: it continues where it stopped." -ForegroundColor Yellow
Write-Host 'The server is started only after the data is finished.' -ForegroundColor Yellow
if ($noRoom -and -not $seedStatus) { throw $noRoom }   # data of an earlier install needs less
if ($freeGb -lt 45) { Write-Warning "Only $freeGb GB free; the intermediate files need about 45 GB. Free some space or this may fail part way (it can then be resumed)." }
Write-Host ''

# extractors and generator live in server\; the tool writes dbc, maps, vmaps, mmaps ... next to them
# only from a client build the server accepts (Battle.net can have the beta and the Forever release side by side)
$wrong = Test-ClientFolder $root $Client
if ($wrong) { throw $wrong }
# the language the game shows its texts in (a French client has no enUS data; a Russian one needs ruRU tables for Russian names)
$use = Select-ClientProduct $root $Client
$locale = 'enUS'; $lang = $null
if ($use -and $use.Dir) { $lang = Get-ClientLocale $use.Dir $use.Product; $locale = $lang.Locale }
$langLine = "Client language: $locale" + $(if ($lang) { " (from $($lang.Source); installed: $(if ($lang.Installed.Count) { $lang.Installed -join ', ' } else { 'not readable' }))" } else { '' })
Write-Host $langLine
$stages = '.extract-maps.done', '.extract-vmaps.done', '.extract-mmaps.done'
$dataDirs = 'dbc', 'gt', 'maps', 'vmaps', 'mmaps', 'cameras'
if (-not @($stages | Where-Object { -not (Test-Path (Join-Path $work $_)) }).Count) {
    # every map tool finished last time and the window was closed while the files were moved into server\data (the tools print
    # DONE before that move): only the move is left. Running the tools again would find dbc already moved away and stop with
    # "'dbc' directory is empty" (a zhTW player, 21 Nov 2026: dbc in server\data, maps half there, mmaps still in server\)
    if (-not $IsUnixLike) { Write-Host 'The map tools finished last time; moving the rest of the game data into server\data.' }
}
else {
    $global:ExtractFailReason = ''
    if ($IsUnixLike) {
        if ($Threads -le 0 -and $env:FOREVER_EXTRACT_THREADS -match '^\d+$') { $Threads = [int]$env:FOREVER_EXTRACT_THREADS }
        if ($Threads -le 0) { $Threads = [Math]::Max(1, [int][Math]::Floor([Environment]::ProcessorCount / 2)) }
        New-Item -ItemType Directory -Force $data | Out-Null
        & $tool -ClientPath $Client -OutputPath $data -ToolsPath $server -Resume -Locale $locale -Builds (Get-AcceptedBuilds $root) -Threads $Threads
    } else {
        $more = @{}; if ($Threads -gt 0) { $more.Threads = $Threads }   # Windows: automatic unless -Threads is given
        & $tool -ClientPath $Client -OutputPath $server -Resume -Locale $locale -Builds (Get-AcceptedBuilds $root) @more
    }
    if ($LASTEXITCODE -ne 0) {
        # the launcher shows only this message, so the reason has to be in it
        $why = if ($global:ExtractFailReason) { " $($global:ExtractFailReason)" -replace '\s*\r?\n\s*', ' ' } else { " (exit code $LASTEXITCODE)." }
        throw "The game data step failed.$why Run $installCmd again to continue; finished stages are kept."
    }
    foreach ($f in $stages) {
        if (-not (Test-Path (Join-Path $work $f))) { throw "The game data step did not finish ($f missing). Run $installCmd again to continue." }
    }
}
if (-not $IsUnixLike) { Write-Host 'Moving the game data into server\data. Do not close this window yet: it is finished when it says "Done".' -ForegroundColor Yellow }
New-Item -ItemType Directory -Force $data | Out-Null
foreach ($d in $dataDirs) {
    $from = Join-Path $server $d
    if (Test-Path $from) {
        robocopy $from (Join-Path $data $d) /E /MOVE /NFL /NDL /NJH /NJS | Out-Null
        if ($LASTEXITCODE -ge 8) { throw "Moving $d into server\data failed." }
    }
}
foreach ($m in $stages) { Remove-Item (Join-Path $work $m) -Force:([bool]$IsUnixLike) -ErrorAction SilentlyContinue }   # Linux: a name with a dot in front counts as hidden
# the client build the DB2 tables came from; refresh-db2.ps1 extracts them again when Battle.net patches the client
if ($use) { Set-Content (Join-Path $data 'dbc\.client-build') @("$($use.Build)", (Get-TableKeysStamp (Join-Path $data 'dbc'))) -Encoding ascii }
# which language really landed (server\data\dbc\<language>), kept for the bug report next to the one asked for
$landed = @(Get-ChildItem (Join-Path $data 'dbc') -Directory -ErrorAction SilentlyContinue | ForEach-Object Name)
Set-Content (Join-Path $data 'dbc/.client-locale') @($langLine, "Extracted: $(if ($landed.Count) { $landed -join ', ' } else { 'none' })") -Encoding ascii
Write-Host "Game tables extracted in: $(if ($landed.Count) { $landed -join ', ' } else { 'none' })"
if ($locale -notin 'enUS', 'enGB' -and $landed -notcontains $locale) {
    Write-Warning "Your game is in $locale, but the server's game tables came out in $($landed -join ', '). NPC and quest names will be in English. In Battle.net, check that the game's text language is $locale (Settings, Game Settings), let it download, then run $installCmd again."
}
# the marker is written only when the files worldserver checks first are really there; without it the next Install.cmd or start
# builds the data again (the stage markers are already removed, so every stage runs)
$gone = @(Get-MissingStartZoneData $data)
if ($gone.Count) {
    throw ("The game data is not complete: " + ($gone -join ', ') + ' missing in ' + $data + '. The map tools did not finish (see the lines above; ' + $(if ($IsUnixLike) { 'a full disk is the usual cause' } else { 'an antivirus or a full disk are the usual causes' }) + "). Run $installCmd again to build the data again.")
}
Set-ExtractMarker $root $data
# the WoW Forever dungeons: built from this client now. Whatever is still missing is reported once and not rebuilt again for this build.
$noDungeon = @(Get-MissingDungeonData $data)
$built = if ($use) { "$($use.Build)" } else { 'unknown' }
Set-Content (Join-Path $data '.dungeon-data') (@($built) + $noDungeon) -Encoding ascii
if ($noDungeon.Count) { Write-Warning ("Your game has no files for part of these dungeons, so they can't be played on this server yet: " + ($noDungeon -join '; ')) }
$global:LASTEXITCODE = 0
"Done. The game data is in $data."
