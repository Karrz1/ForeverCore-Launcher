# Makes sure the game data (maps and the bot pathfinding data, "mmaps") is finished. Runs on every first start and after every update.
# Complete = server\data\.extract-complete exists. If it is missing, the data is built (or finished) from your own client with
# extract-data.ps1 -Resume, which only builds what is missing, so an almost complete set only needs a short pass.
# You can close the window to stop; start again (menu 1, or Install.cmd) and it continues where it stopped.
# Returns $true when the data is complete.
#   -KeepUsable: the launcher's start. Data the server can run with is not built again from the beginning (10 to 20 minutes, 45 GB)
#   while the player waits for the server; it is said instead, and Install.cmd or the next update builds it.
param([string]$Client, [switch]$KeepUsable)
. "$PSScriptRoot/platform.ps1"
$root = Split-Path $PSScriptRoot -Parent
$marker = Join-Path $root 'server/data/.extract-complete'
$installCmd = if ($IsUnixLike) { "Install$CmdSuffix" } else { 'Install.cmd' }
. (Join-Path $PSScriptRoot 'ClientBuild.ps1')
# Older releases copied the Blackrock Depths map files (230) under map id 3200 for a custom arena that is no longer part of the
# server. Those copies are removed here, on every start and update: only a 3200 file that is byte for byte the same as its 230
# file goes, so data the extractor made for a real map 3200 is never touched.
function Remove-OldArenaMapData([string]$DataDir) {
    $from = '0230'; $to = '3200'; $n = 0
    function Test-SameFile([string]$A, [string]$B) {
        if (-not (Test-Path -LiteralPath $B)) { return $false }
        if ((Get-Item -LiteralPath $A).Length -ne (Get-Item -LiteralPath $B).Length) { return $false }
        return (Get-FileHash -LiteralPath $A).Hash -eq (Get-FileHash -LiteralPath $B).Hash
    }
    foreach ($sub in 'maps', 'mmaps') {
        foreach ($f in Get-ChildItem (Join-Path $DataDir $sub) -File -Filter "$to*" -ErrorAction SilentlyContinue) {
            $src = Join-Path $f.DirectoryName ($from + $f.Name.Substring(4))
            if (Test-SameFile $f.FullName $src) { Remove-Item -LiteralPath $f.FullName -Force; $n++ }
        }
    }
    $vDst = Join-Path $DataDir "vmaps/$to"
    if (Test-Path $vDst) {
        foreach ($f in Get-ChildItem $vDst -File) {
            $name = if ($f.Name.StartsWith($to)) { $from + $f.Name.Substring(4) } else { $f.Name }
            if (Test-SameFile $f.FullName (Join-Path $DataDir "vmaps/$from/$name")) { Remove-Item -LiteralPath $f.FullName -Force; $n++ }
        }
        if (-not (Get-ChildItem $vDst -Force -ErrorAction SilentlyContinue)) { Remove-Item -LiteralPath $vDst -Force }
    }
    if ($n) { Write-Host "Old arena map files removed: $n." }
}
# a marker is only believed when the start-zone files worldserver checks first are there; otherwise the server would stop at once with
# "Unable to load map and vmap data for starting zones", so the marker is removed and the data is built again below
if (Test-Path $marker) {
    $gone = @(Get-MissingStartZoneData (Join-Path $root 'server/data'))
    if ($gone.Count) {
        Write-Host ("The game data was marked complete, but these files are missing: " + ($gone -join ', ') + '. It is built again now.') -ForegroundColor Yellow
        Remove-Item $marker -Force -ErrorAction SilentlyContinue
    }
}
# the client may have been patched since the data was built: bring the server's DB2 tables to its build, then build the maps the patch
# added (add-new-maps.ps1 builds only maps server/data has no files for, in a few minutes, instead of the whole data set)
if (Test-Path $marker) {
    $null = & (Join-Path $PSScriptRoot 'refresh-db2.ps1') -Client $Client
    $null = & (Join-Path $PSScriptRoot 'add-new-maps.ps1') -Client $Client
}
# data built from an older client: the WoW Forever dungeons are missing. The whole data is built again from the current client
# (the navmesh pass alone can't help: it needs the maps and vmaps first).
$dungeonRebuild = $false
if ((Test-Path $marker) -and (Test-DungeonDataStale (Join-Path $root 'server/data'))) {
    $gone = @(Get-MissingDungeonData (Join-Path $root 'server/data'))
    $free = Get-FreeDiskGB $root
    if ($KeepUsable -or $free -lt 50) {
        Write-Host "Some WoW Forever dungeons are missing from the server's game data, so players fall through the floor there: $($gone -join '; '). Run $installCmd once (or the next update) to build the data again; it takes 10 to 20 minutes, needs about 50 GB free on this drive ($free GB now) and keeps your characters." -ForegroundColor Yellow
        Remove-OldArenaMapData (Join-Path $root 'server/data')
        return $true
    }
    Write-Host 'Your game data was made before the game had the new WoW Forever dungeons. It is built again now from your game, so they work:' -ForegroundColor Yellow
    foreach ($g in $gone) { Write-Host "  $g" -ForegroundColor Yellow }
    Remove-Item $marker -Force -ErrorAction SilentlyContinue
    $dungeonRebuild = $true
}
if (Test-Path $marker) {
    # DB2 tables and new maps were brought to the client's build above
    Remove-OldArenaMapData (Join-Path $root 'server/data')
    return $true
}
Write-Host ''
Write-Host 'Installing bot pathing: the pathfinding data the bots need to walk is not finished yet.' -ForegroundColor Yellow
if (-not $Client) {
    $saved = Join-Path $root 'config/client.txt'
    if (Test-Path $saved) { $Client = (Get-Content $saved -TotalCount 1).Trim() }
}
if (-not $Client -or -not (Test-Path (Join-Path $Client '.build.info'))) {
    Write-Host "The game folder is not known. Run ${installCmd}: it asks for your WoW Forever game folder and builds the data." -ForegroundColor Red
    return $false
}
$mm = @(Get-ChildItem (Join-Path $root 'server/data/mmaps') -Filter '*.mmap' -ErrorAction SilentlyContinue).Count
if ($mm -gt 0) { Write-Host "$mm maps already have pathing data; only the missing ones are built now, so this is shorter than a full install." -ForegroundColor Yellow }
# An install whose data was finished by an older version has the folders in server\data but no marker (the work files are gone).
# Then nothing is rebuilt from scratch: check each map in server\data and build only the ones that have game files but no navigation mesh.
$data = Join-Path $root 'server/data'
$gen = Join-Path $root "server/mmaps_generator$ExeSuffix"
if ((Test-Path (Join-Path $data 'maps')) -and (Test-Path (Join-Path $data 'vmaps')) -and (Test-Path (Join-Path $data 'dbc')) -and $mm -gt 0 -and (Test-Path $gen) -and -not @(Get-MissingStartZoneData $data).Count -and -not $dungeonRebuild -and -not (Test-DungeonDataStale $data)) {
    $ids = @()
    foreach ($f in Get-ChildItem (Join-Path $data 'maps') -Filter '*.tilelist' -ErrorAction SilentlyContinue) { if ($f.Name -match '^(\d{4})') { $ids += [int]$Matches[1] } }
    foreach ($d in Get-ChildItem (Join-Path $data 'vmaps') -Directory -ErrorAction SilentlyContinue) { if ($d.Name -match '^\d+$') { $ids += [int]$d.Name } }
    $ids = @($ids | Sort-Object -Unique)
    $missing = @($ids | Where-Object { -not (Test-Path (Join-Path $data ('mmaps/{0:D4}.mmap' -f $_))) })
    Write-Host "Checked $($ids.Count) maps in server${PathSep}data: $($missing.Count) have no pathing data yet."
    $n = 0
    foreach ($id in $missing) {
        $n++
        Write-Host "Pathfinding data: building map $id ($n of $($missing.Count))..."
        & $gen --input $data --output $data --silent $id | Out-Null
    }
    $still = @($missing | Where-Object { -not (Test-Path (Join-Path $data ('mmaps/{0:D4}.mmap' -f $_))) })
    if ($still.Count) { Write-Host ("No pathing data could be built for map(s): " + ($still -join ', ') + ". Usually these maps have no ground to walk on.") -ForegroundColor Yellow }
    Set-ExtractMarker $root $data
    Remove-OldArenaMapData (Join-Path $root 'server/data')
    Write-Host 'Bot pathing is complete.' -ForegroundColor Green
    return $true
}
$freeGb = Get-FreeDiskGB $root
if ($mm -eq 0 -and -not (Test-Path (Join-Path $root 'server/data/maps')) -and $freeGb -lt 50) {
    Write-Host "Not enough free space: about 50 GB are needed while the data is built (most of it is removed again at the end) and this drive has $freeGb GB free. Free some space, then start again." -ForegroundColor Red
    return $false
}
Write-Host 'This takes about 10 to 20 minutes on a modern PC (longer on an older one). Leave the computer running. To stop, close this window; starting again continues where it stopped.' -ForegroundColor Yellow
try { & (Join-Path $PSScriptRoot 'extract-data.ps1') -Client $Client | Out-Host } catch { Write-Host "The game data step stopped: $($_.Exception.Message)" -ForegroundColor Red }
if (Test-Path $marker) { Remove-OldArenaMapData (Join-Path $root 'server/data'); Write-Host 'Bot pathing is installed.' -ForegroundColor Green; return $true }
Write-Host 'The game data is not finished yet. Start again to continue.' -ForegroundColor Red
return $false
