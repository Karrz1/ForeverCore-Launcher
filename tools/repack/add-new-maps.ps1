# Builds the server data (maps, vmaps, pathfinding) for maps that a newer game client added, and only for those.
# A Battle.net patch can bring whole new maps (71346: Hyjal Summit 2981, The Barrow Deeps 3052). The data of an install was built from
# the client it had then, so these maps have no terrain, no collision and no navmesh: players fall through the floor and bots can't walk.
# The full rebuild (extract-data.ps1) takes 10-20 minutes and 45 GB; this reads the client's map list (Map.db2), keeps the maps whose
# server\data\maps\<id>.tilelist is missing, and builds just those into a work folder. Then only files server\data does not have yet
# are copied in (nothing the install has is replaced, except the game object model list, which the extractor writes in full).
# Runs from ensure-data.ps1 when the client build differs from the one this last ran for (server\data\.new-maps-build).
# Returns the map ids it added (none when there was nothing new, the tools are too old for it, or the server is running).
param([string]$Client)
. "$PSScriptRoot/platform.ps1"
$root = Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'ClientBuild.ps1')
$server = Join-Path $root 'server'
$data = Join-Path $server 'data'
$stampFile = Join-Path $data '.new-maps-build'
if (-not (Test-Path -LiteralPath (Join-Path $data 'maps'))) { return @() }   # no data yet: the full extraction builds every map
if (-not $Client) {
    $saved = Join-Path (Join-Path $root 'config') 'client.txt'
    if (Test-Path -LiteralPath $saved) { $Client = "$(Get-Content -LiteralPath $saved -TotalCount 1)".Trim() }
}
if (-not $Client) { return @() }
$use = Select-ClientProduct $root $Client
if (-not $use) { return @() }
# an untested build may have changed the Map table layout the extractor reads: wait for a release that knows the build
if (@(Get-KnownBuilds $root) -notcontains $use.Build) { return @() }
# The map tools can crash on a client (vmap4extractor, 0xC0000005 while it reads the game object models: a player, 0.1.43.2). Every start
# then ran them again for minutes for nothing. After two failed tries they rest until the game or the package has a new version.
$triesFile = Join-Path $data '.new-maps-tries'
$pkg = ''; try { $pkg = "$((Get-Content -LiteralPath (Join-Path $root 'version.json') -Raw | ConvertFrom-Json).version)" } catch { }
$tryKey = "$($use.Build) $pkg"
$tryLines = @(if (Test-Path -LiteralPath $triesFile) { Get-Content -LiteralPath $triesFile | ForEach-Object { "$_".Trim() } | Where-Object { $_ } })
$tries = if ($tryLines.Count -ge 2 -and $tryLines[0] -eq $tryKey -and $tryLines[1] -match '^\d+$') { [int]$tryLines[1] } else { 0 }
$stamp = if (Test-Path -LiteralPath $stampFile) { "$(Get-Content -LiteralPath $stampFile -TotalCount 1)".Trim() } else { '' }
if ($stamp -eq "$($use.Build)") { return @() }
if (Get-ServerProcess 'worldserver') { return @() }   # the server reads these files: next start
if ($tries -ge 2) {
    Write-Host 'The new maps of your game could not be built twice, so they are left out until the next update of the game or the server. Everything else works; only the newest raids cannot be entered.' -ForegroundColor Yellow
    return @()
}
$tools = @{}
foreach ($t in 'mapextractor', 'vmap4extractor', 'vmap4assembler', 'mmaps_generator') {
    $p = Join-Path $server "$t$ExeSuffix"
    if (-not (Test-Path -LiteralPath $p)) { Write-Warning "server${PathSep}$t$ExeSuffix is missing; new maps of the game were not checked."; return @() }
    $tools[$t] = $p
}
$base = Split-Path $use.Dir -Parent
$locale = (Get-ClientLocale $use.Dir $use.Product).Locale
$work = Join-Path $server 'new-maps-work'
Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $work | Out-Null
$added = @()
Push-Location $work
# the map tools write why they stopped to extract-error.txt in the folder they run in
function Get-ToolReason {
    $why = try { ((Get-Content -LiteralPath (Join-Path $work 'extract-error.txt') -Encoding UTF8 -ErrorAction Stop) -join ' ').Trim() } catch { '' }
    if ($why) { ": $($why.TrimEnd('.'))" } else { '' }
}
try {
    # 1. terrain of the maps server\data has no tile list for (seconds when there are none: only Map.db2 and the WDTs are read)
    $out = & $tools.mapextractor -i "$base" -o "$work" -e 1 -f 1 -l $locale -p $use.Product --new-only "$data" 2>&1
    $code = $LASTEXITCODE
    if ($code -ne 0 -and ($out | Out-String) -match '(?m)^Usage:') {
        # a mapextractor from before this option stops at the unknown argument (it prints its usage). Left to a release that has it.
        return @()
    }
    $ids = @(Get-ChildItem (Join-Path $work 'maps') -Filter '*.tilelist' -File -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match '^(\d{4})\.tilelist$' } | ForEach-Object { [int]$_.Name.Substring(0, 4) } | Sort-Object -Unique)
    if ($code -ne 0 -and -not $ids.Count) { Write-Warning "Checking the game for new maps failed (mapextractor exit code $code)$(Get-ToolReason); the server keeps the maps it has."; return @() }
    if (-not $ids.Count) { Set-Content -LiteralPath $stampFile "$($use.Build)" -Encoding ascii; return @() }
    Write-Host "Your game has $($ids.Count) map(s) the server data doesn't have yet ($($ids -join ', ')). Building them now (a few minutes)..." -ForegroundColor Yellow
    Set-Content -LiteralPath $triesFile @($tryKey, ($tries + 1)) -Encoding ascii   # counted before the tools run; removed when they finish
    # 2. collision: the spawns of these maps only (the game object models are always extracted), then assembled into vmaps
    $list = $ids -join ','
    & $tools.vmap4extractor -d "$base" -p $use.Product -dl $locale --maps $list | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Warning "vmap4extractor stopped (exit code $LASTEXITCODE)$(Get-ToolReason); the new maps are left for the next start."; return @() }
    & $tools.vmap4assembler 'Buildings' 'vmaps' | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Warning "vmap4assembler stopped (exit code $LASTEXITCODE)$(Get-ToolReason); the new maps are left for the next start."; return @() }
    # 3. copy in what server\data lacks. vmaps\ holds the per-map folders and, one level up, the model files their tiles name (a map
    # copied without them puts every creature at height 0). temp_gameobject_models is the full list from this client: it replaces the old one.
    foreach ($sub in 'maps', 'vmaps') {
        $from = Join-Path $work $sub
        if (-not (Test-Path -LiteralPath $from)) { continue }
        foreach ($f in Get-ChildItem -LiteralPath $from -Recurse -File) {
            $rel = $f.FullName.Substring($from.Length).TrimStart('\', '/')
            $to = Join-Path (Join-Path $data $sub) $rel
            if ((Test-Path -LiteralPath $to) -and $f.Name -ne 'temp_gameobject_models') { continue }
            New-Item -ItemType Directory -Force (Split-Path $to -Parent) | Out-Null
            Copy-Item -LiteralPath $f.FullName -Destination $to -Force
        }
    }
    # 4. pathfinding, map by map, from the data that now holds them
    foreach ($id in $ids) {
        Write-Host "Pathfinding data: building map $id..."
        & $tools.mmaps_generator --input "$data" --output "$data" --silent $id | Out-Null
        if ($LASTEXITCODE -eq 4) { & $tools.mmaps_generator --input "$data" --output "$data" --silent $id --threads 1 | Out-Null }   # 4 = not enough memory
        if ($LASTEXITCODE -in 3, 4) {   # 3 = the disk is full or a file is blocked
            Write-Warning "mmaps_generator stopped at map $id (exit code $LASTEXITCODE)$(Get-ToolReason); the new maps are left for the next start."
            # without its tile list a map counts as new again at the next start; its pathfinding tiles that are ready are kept
            foreach ($i in $ids) { if ($i -ge $id) { Remove-Item -LiteralPath (Join-Path $data ('maps/{0:D4}.tilelist' -f $i)) -Force -ErrorAction SilentlyContinue } }
            return @()
        }
    }
    $added = $ids
    Remove-Item -LiteralPath $triesFile -Force -ErrorAction SilentlyContinue
    $noMesh = @($ids | Where-Object { -not (Test-Path -LiteralPath (Join-Path $data ('mmaps/{0:D4}.mmap' -f $_))) })
    if ($noMesh.Count) { Write-Host ("No pathing data could be built for map(s): " + ($noMesh -join ', ') + ". Usually these maps have no ground to walk on.") -ForegroundColor Yellow }
    Set-Content -LiteralPath $stampFile "$($use.Build)" -Encoding ascii
    Write-Host "New maps added: $($ids -join ', ')." -ForegroundColor Green
} finally {
    Pop-Location
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
$added
