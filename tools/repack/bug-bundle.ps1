# Collects what we need to diagnose a bug into one zip on your Desktop. Account names, e-mails, passwords, keys,
# internet addresses, the user name and the PC's name are taken out of every file.
# Double-click Bug-Report.cmd in the main folder (or right-click this file, Run with PowerShell). The window stays open at the end
# and says where the zip is, or what went wrong; press Enter to close it.
param([switch]$NoPause)   # tests and scripts: do not wait for Enter
. "$PSScriptRoot/platform.ps1"
$root = Split-Path $PSScriptRoot -Parent
# Linux, macOS: the bundle is a .tar.gz (tar) instead of a zip. The user name is masked through $userRe ("never matches" when it is unknown).
$userName = if ($IsUnixLike) { [Environment]::UserName } else { $env:USERNAME }
$userRe = if ($userName) { [regex]::Escape($userName) } else { if ($IsUnixLike) { '(?!)' } else { '' } }
$tmpDir = if ($IsUnixLike) { [IO.Path]::GetTempPath() } else { $env:TEMP }
$zip = $null
try {
    $ErrorActionPreference = 'Stop'
    $stage = Join-Path $tmpDir ('wf-bundle' + $(if ($IsUnixLike) { "-$PID" })); Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Force $stage | Out-Null
    $found = New-Object System.Collections.Generic.List[string]
    function Scrub($path, $out) {
        if (-not (Test-Path -LiteralPath $path)) { return }   # literal: a game folder name may hold [ or ]
        # shared read: works while the server still has the log open
        $fs = [IO.File]::Open($path, 'Open', 'Read', 'ReadWrite')
        try { $lines = (New-Object IO.StreamReader($fs)).ReadToEnd() -split "`r?`n" } finally { $fs.Dispose() }
        # cleaned at the end, when the names of all files are known (Clean-Stage)
        $lines | Select-Object -Last 20000 | Set-Content -LiteralPath $out -Encoding UTF8
        $found.Add((Split-Path $out -Leaf))
    }
    # Takes out what is private (these rules are the same in the Windows and the Linux/macOS package). $names collects the account names the texts show, so a name goes from every file, also where no word says what it is.
    $name = '(?:''(?<n>[^''\r\n]+)''|"(?<n>[^"\r\n]+)"|\[?(?<n>[^\s,;\]\[()''"]+))'
    $mail = '[^\s@"''`<>()\[\]{},;:=|\\/]+@[^\s@"''`<>()\[\]{},;:=|\\/]+'
    $marks = @("(?i)\baccount(?:[ _]?name|\s+(?:created|deleted|changed))?\s*[:=]\s*$name", '(?i)\baccounts?\b(?:\s+(?:name|named|called))?[\s:=#(\d]{0,20}[''"](?<n>[^''"\r\n]+)[''"]',
        "(?i)\b(?:user(?:[ _]?name)?|(?<!\bat\s)login(?:[ _]?name)?|e-?mail)\s*[:=]\s*$name")
    $notNames = 'trinity', 'root', 'localhost', 'mysql', 'account', 'name', 'null', 'none', 'unknown', 'failed', 'player', 'character', 'server', 'auth', 'world', 'characters', 'hotfixes', 'info', 'session'
    $names = @{}
    function Learn-Names($text) {
        foreach ($m in [regex]::Matches($text, $mail)) {
            if ($m.Value -match '(?i)^(root|trinity)@|^mysql\.|playerbot') { continue }
            $names[$m.Value] = '<account>'; $names[($m.Value -split '@')[0]] = '<account>'
        }
        foreach ($p in $marks) { foreach ($m in [regex]::Matches($text, $p)) { foreach ($part in $m.Groups['n'].Value -split '\\') { $names[$part] = '<account>' } } }   # PC\name: both
    }
    function Clean-Text($text) {
        $o = [Text.RegularExpressions.RegexOptions]'IgnoreCase, Multiline, CultureInvariant'
        foreach ($rule in @(
            @('-----BEGIN [\s\S]*?(-----END [^\r\n]*|\z)', '<key>'),
            @('(DatabaseInfo\s*=\s*)[^\r\n]*', '$1<removed>'),
            @('([^\s;"'']+;\d{2,5};)[^;"''\r\n]*;[^;"''\r\n]*(?=;)', '$1<removed>'),
            @('(\b(?:bnet)?account\s+(?:create|delete|password|email|lock|2fa|gameaccountcreate|set\s+(?:sec\w*|password|email|gmlevel|2fa|addon)))[ \t]+[^\r\n]*', '$1 <removed>'),
            @('(--?[\w-]*(?:password|passwd|secret|token|key)[ =]+)(?:"[^"\r\n]*"|''[^''\r\n]*''|\S+)', '$1<removed>'),
            @('(\bmysql\w*(?:\.exe)?\b[^\r\n]*\s-p)[^\s-]\S*', '$1<removed>'),
            @('(\bidentified\s+by\s+|\bpassword\s+is\s+generated\s+for\s+\S+\s+|\bpassword(?:\s+(?:is|was|of|for|to))?\s+(?=[''"`]))[^\r\n]*', '$1<removed>'),
            @('((?<![\w.-])(?!PvPToken\.|Account\.PasswordChange|Network\.SkipBuild)[\w.-]*?(?:password|passwd|passphrase|pwd|secret|token|credential|ciphertext|verifier|authorization|cookie|(?:api|private|public|session|access|auth|master)[ _-]?key)[\w.-]*["'']?[ \t]*[:=][ \t]*)(?!(?:YES|NO)\s*\))[^\s][^\r\n]*', '$1<removed>'),
            @('\b(Bearer|Basic)\s+[\w.~+/=-]{8,}', '$1 <removed>'),
            @('(\w://)[^\s/@]+@', '$1<removed>@'),
            @('([?&][\w.-]+=)[^&\s"'']+', '$1<removed>'),
            @('\bWFB(?:[- ]?[0-9A-Z]{5}){3,}(?:-[0-9A-Z]{1,5})?\b', '<removed>'),
            @('(/wfb/)[^/\s"'']+', '$1<removed>'),
            @('([A-Z]:[\\/]+(?:Users|Documents and Settings)[\\/]+)(?!Public\b|Default\b)[^\\/:*?"<>|\r\n]+', '$1<user>'),
            @('(?<![\w.:])(/(?:home|Users)/)[^/\s:"''<>]+', '$1<user>'),
            @('(OneDrive - )[^\\/"<>|\r\n]+', '$1<user>'),
            @(('(?<![^\s@"''`<>()\[\]{},;:=|\\/])(?!root@|trinity@|mysql\.)' + $mail), '<email>'),
            @('(?<![\w:-])[0-9A-F]{2}(?:[:-][0-9A-F]{2}){5}(?![\w:-])', '<address>'),
            # addresses of the home network and version numbers stay
            @('(?<![\d.])(?<!\bv)(?<!\bversion[ =:]{1,2})(?!(?:0|10|127|192\.168|169\.254|172\.(?:1[6-9]|2\d|3[01])|22[4-9]|2[345]\d)\.)\d{1,3}(?:\.\d{1,3}){3}(?!\.?\d)', '<ip>'),
            @('(?<![\w:.])(?:[0-9a-f]{1,4}:){2,7}(?::[0-9a-f]{1,4}){1,6}(?:%\w+)?(?![\w:])|(?<![\w:.])(?:[0-9a-f]{1,4}:){7}[0-9a-f]{1,4}(?![\w:])|(?<![\w:.])[0-9a-f]{1,4}::(?:[0-9a-f]{1,4}:?)+(?:%\w+)?', '<ip>'),
            @('(?<![\w.-])(?:[\w-]+\.)+(?:trycloudflare\.com|duckdns\.org|ddns\.net|dynv6\.net|hopto\.org|zapto\.org|no-ip\.\w+|noip\.\w+|dyndns\.\w+|ply\.gg|playit\.gg|ts\.net)(?![\w-])', '<address>'),
            @('(?<![\w:\\.])\\\\[\w.-]+(?=\\)', '\\<pc>'),
            @('(?<![\w-])[0-9A-F]{8}(?:-[0-9A-F]{4}){3}-[0-9A-F]{12}(?![\w-])', '<key>'),
            @('(?<![0-9A-F])(?=[0-9A-F]*[A-F])(?=[0-9A-F]*\d)[0-9A-F]{20,}', '<key>')
        )) { $text = [regex]::Replace($text, $rule[0], $rule[1], $o) }
        # a name behind "account:" goes even when it is too short to look for everywhere; numbers and our own marks stay
        foreach ($p in $marks) {
            $text = [regex]::Replace($text, $p, [Text.RegularExpressions.MatchEvaluator] { param($m)
                $n = $m.Groups['n']
                if ($n.Value -match '^[\d#.:<>-]+$|^<|^(trinity|root)$') { return $m.Value }
                $m.Value.Remove($n.Index - $m.Index, $n.Length).Insert($n.Index - $m.Index, '<account>') })
        }
        # random text: big letters, small letters and figures keep changing, as they don't in words, paths and the names of settings
        $text = [regex]::Replace($text, '(?<![A-Za-z0-9+/=_-])[A-Za-z0-9+/=_-]{24,}', [Text.RegularExpressions.MatchEvaluator] { param($m)
            $t = $m.Value; $changes = [regex]::Matches($t, '(?<=[a-z][^A-Za-z0-9]*)[A-Z0-9]|(?<=[A-Z][^A-Za-z0-9]*)[a-z0-9]|(?<=[0-9][^A-Za-z0-9]*)[A-Za-z]').Count
            $pairs = [regex]::Matches($t, '[A-Za-z0-9]').Count - 1; $figures = [regex]::Matches($t, '[0-9]').Count
            if ($pairs -ge 16 -and $changes -gt $pairs * $(if ($figures -ge 3) { 0.36 } else { 0.5 })) { '<key>' } else { $t } })
        $known = @($names.Keys | Where-Object { $_.Length -ge 3 -and $_ -notmatch '^[\d#.:<>-]+$|^<' -and $notNames -notcontains $_ } | Sort-Object Length -Descending | ForEach-Object { [regex]::Escape($_) })
        $own = @([Environment]::UserName, $env:USERNAME, [Environment]::MachineName, $env:COMPUTERNAME | Where-Object { $_ -and $notNames -notcontains $_ } | Select-Object -Unique | ForEach-Object { [regex]::Escape($_) })
        foreach ($set in @{ list = $known; mark = '<account>' }, @{ list = $own; mark = '<user>' }) {
            if ($set.list.Count) { $text = [regex]::Replace($text, '(?<![\p{L}\p{N}])(?:' + ($set.list -join '|') + ')(?![\p{L}\p{N}])', $set.mark, $o) }
        }
        return $text
    }
    function Clean-Stage {
        $all = @(Get-ChildItem $stage -File | Where-Object { $_.Length -and $_.Name -ne 'version.json' })   # version.json is ours: the build it names is needed
        # this install's own passwords, wherever they stand
        $secrets = @(foreach ($f in @(Get-ChildItem -LiteralPath "$root/secrets" -Filter '*.txt' -File -ErrorAction SilentlyContinue) + @(Get-ChildItem -LiteralPath "$root/server" -Filter '*.conf' -File -ErrorAction SilentlyContinue)) {
            foreach ($m in [regex]::Matches([IO.File]::ReadAllText($f.FullName), '(?im)(?:password|^mysql \w+)\s*:\s*(?<s>\S{6,})|DatabaseInfo\s*=\s*"[^;"\r\n]*;[^;"\r\n]*;[^;"\r\n]*;(?<s>[^;"\r\n]{6,});')) { $m.Groups['s'].Value }
        }) | Where-Object { $notNames -notcontains $_ } | Select-Object -Unique
        foreach ($f in $all | Where-Object { $_.Extension -ne '.conf' }) { Learn-Names ([IO.File]::ReadAllText($f.FullName)) }
        foreach ($f in $all) { 
            $text = [IO.File]::ReadAllText($f.FullName)
            foreach ($x in $secrets) { $text = $text.Replace($x, '<removed>') }
            [IO.File]::WriteAllText($f.FullName, (Clean-Text $text))
        }
    }
    foreach ($l in 'Server.log', 'DBErrors.log', 'Bnet.log', 'Playerbot.log', 'Errors.log', 'config-check.txt') { Scrub "$root/server/logs/$l" "$stage/$l" }
    if ($IsUnixLike) {   # the servers have no window on Linux and macOS: their console output; the launcher's own log
        foreach ($l in 'worldserver.console.log', 'bnetserver.console.log') { Scrub "$root/server/logs/$l" "$stage/$l" }
        Scrub "$HOME/.cache/forever-launcher/launcher.log" "$stage/launcher.log"
    } else {
        # the launcher's own log (its starts and the error that stopped it), and what Windows noted when the launcher closed on an error:
        # a launcher that "does not open" leaves nothing else behind (issue #15)
        Scrub (Join-Path $env:USERPROFILE '.cache\forever-launcher\launcher.log') "$stage/launcher.log"
        try {
            $since = (Get-Date).AddDays(-7)
            $ev = @(Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = 'Application Error', '.NET Runtime', 'Windows Error Reporting'; StartTime = $since } -MaxEvents 300 -ErrorAction Stop |
                Where-Object { $_.Message -match '(?i)WoWForeverLauncher' } | Select-Object -First 10)
            if ($ev.Count) {
                $ev | ForEach-Object { "[$($_.TimeCreated.ToString('yyyy-MM-dd HH:mm:ss'))] $($_.ProviderName) $($_.Id)`r`n$($_.Message)`r`n" } | Set-Content "$stage/launcher-windows-events.raw.txt" -Encoding UTF8
                Scrub "$stage/launcher-windows-events.raw.txt" "$stage/launcher-windows-events.txt"
                Remove-Item "$stage/launcher-windows-events.raw.txt" -ErrorAction SilentlyContinue
            }
        } catch { }   # no such events, or the event log cannot be read: nothing to add
    }
    foreach ($l in 'install.log', 'update.log', 'autorestart.log') { Scrub "$PSScriptRoot/$l" "$stage/repack-$l" }
    Scrub "$root/mysql-data/mysql-error.log" "$stage/mysql-error.log"   # why the database did not start or an import failed
    foreach ($c in 'worldserver.conf', 'bnetserver.conf', 'playerbot.conf') { Scrub "$root/server/$c" "$stage/$c" }
    foreach ($c in Get-ChildItem "$root/server/worldserver.conf.d" -Filter '*.conf' -File -ErrorAction SilentlyContinue) { Scrub $c.FullName "$stage/conf.d-$($c.Name)" }
    foreach ($c in Get-ChildItem $stage -Filter '*.conf' -File) { (Get-Content $c.FullName) | Where-Object { $_ -notmatch 'DatabaseInfo' } | Set-Content $c.FullName -Encoding UTF8 }
    Copy-Item "$root/version.json" $stage -ErrorAction SilentlyContinue
    # the launcher's key scan (next to the launcher, or in %TEMP% when that folder is read-only): why the game key table was not found
    foreach ($k in "$root/keyscan.txt", "$PSScriptRoot/keyscan.txt", (Join-Path $tmpDir 'keyscan.txt')) {
        if (Test-Path -LiteralPath $k) { Scrub $k "$stage/keyscan-$((Split-Path (Split-Path $k -Parent) -Leaf) -replace '[^\w.-]', '_').txt" }
    }
    # the game's own Logs and Errors: only the names, sizes and times of the newest, which show whether the game crashed or hung. Their text stays
    # here: a crash report of the game holds raw memory and network data that cannot be cleaned. The game folder is the one config\client.txt names.
    $gameRoot = if (Test-Path "$root/config/client.txt") { (Get-Content "$root/config/client.txt" -TotalCount 1).Trim() } else { '' }
    if ($gameRoot -and (Test-Path -LiteralPath $gameRoot)) {
        $gameFiles = @(foreach ($prod in Get-ChildItem -LiteralPath $gameRoot -Directory -ErrorAction SilentlyContinue | Where-Object { $_.Name -like '_*_' }) {
            foreach ($sub in 'Logs', 'Errors') {
                Get-ChildItem -LiteralPath (Join-Path $prod.FullName $sub) -File -ErrorAction SilentlyContinue | Where-Object { $_.LastWriteTime -gt (Get-Date).AddDays(-3) } |
                    Sort-Object LastWriteTime -Descending | Select-Object -First 8 |
                    ForEach-Object { '{0:yyyy-MM-dd HH:mm:ss}  {1,12}  {2} {3} {4}' -f $_.LastWriteTime, $_.Length, $prod.Name, $sub, $_.Name }
            }
        })
        if ($gameFiles.Count) { $gameFiles | Set-Content "$stage/game-files.txt" -Encoding UTF8; $found.Add('game-files.txt') }
    }
    # the newest server crash report, if there is one (the .txt only; dumps are too big)
    $cr = Get-ChildItem "$root/server/Crashes" -Filter '*.txt' -File -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($cr) { Scrub $cr.FullName "$stage/crash-$($cr.Name)" }
    # MySQL's own error log says why it did not start or refused a login (its file name is the PC's name)
    $me = Get-ChildItem "$root/mysql-data" -Filter '*.err' -File -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($me) { Scrub $me.FullName "$stage/mysql-server.err" }
    # bot chat with the llm: the bot program's own log, the launcher's choice (config\ai-bots.txt) and the newest files the server and the
    # program trade in server\BotBridge, which show whether the players' lines reach the program at all (a player, 21 Nov 2026: bots gave
    # only their default reply). BotBridge\api.txt is left out: it can hold the key of the player's own service.
    # all of it is extra: a failure here (no bot chat set up, a file that cannot be read) never stops the report
    $ai = @{ on = $false; service = ''; model = ''; workers = '' }; $botProgram = '?'; $ollamaUp = '?'
    try {
        . "$PSScriptRoot/BotChat.ps1"
        $ai = Get-AiBots $root
        Scrub $(if ($ai.home) { Join-Path $ai.home 'program.log' } else { Join-Path $root 'ai-bots/program.log' }) "$stage/botchat-program.log"
        Scrub "$root/config/ai-bots.txt" "$stage/botchat-ai-bots.txt"
        $bridgeDir = Join-Path (Get-ServerDir $root) 'BotBridge'
        $bridgeFiles = @(Get-ChildItem -LiteralPath $bridgeDir -File -ErrorAction SilentlyContinue | Where-Object { $_.Name -ne 'api.txt' } | Sort-Object LastWriteTime -Descending)
        if ($bridgeFiles.Count) {
            $bridgeFiles | ForEach-Object { '{0:yyyy-MM-dd HH:mm:ss}  {1,12}  {2}' -f $_.LastWriteTime, $_.Length, $_.Name } | Set-Content "$stage/botchat-BotBridge-files.txt" -Encoding UTF8
            $found.Add('botchat-BotBridge-files.txt')
            $bridgeFiles | Where-Object { $_.Name -like 'events-*.jsonl' } | Select-Object -First 2 | ForEach-Object { Scrub $_.FullName "$stage/botchat-$($_.Name)" }
            Scrub (Join-Path $bridgeDir 'replies.jsonl') "$stage/botchat-replies.jsonl"
        }
        # Ollama's own logs (Windows: the Ollama app's, in %LOCALAPPDATA%\Ollama): its settings (OLLAMA_CONTEXT_LENGTH), how many layers of
        # the model went on the graphics card, and how long each answer took. One showed a context of 32768 set in the Ollama app, so
        # the Medium model got 22 of 33 layers on an 8 GB card and every answer ran out of time.
        if (-not $IsUnixLike -and $env:LOCALAPPDATA) {
            foreach ($l in 'server.log', 'app.log', 'server-1.log') { Scrub (Join-Path $env:LOCALAPPDATA "Ollama\$l") "$stage/ollama-$l" }
        }
        $botProgram = try { @(Get-AiProgram $root).Count } catch { '?' }
        $ollamaUp = try { Test-OllamaUp } catch { '?' }
    } catch { Write-Host "Bot chat files left out: $($_.Exception.Message)" -ForegroundColor Yellow }
    $data = Join-Path $root 'server/data'
    # -Recurse: the db2 files are in a locale folder (dbc\ruRU\...), so a flat count said dbc=0 for a complete extraction
    $count = { param($d, $f) @(Get-ChildItem (Join-Path $data $d) -Filter $f -File -Recurse -ErrorAction SilentlyContinue).Count }
    $client = if (Test-Path "$root/config/client.txt") { (Get-Content "$root/config/client.txt" -TotalCount 1) -replace $userRe, '<user>' } else { '(not set)' }
    # no config/my.ini in a folder that was never installed (or only joins other servers): Select-String stops the script on a missing
    # file even with -ErrorAction SilentlyContinue, so look first
    $port = 3307; $myIni = "$root/config/my.ini"
    $pm = if (Test-Path -LiteralPath $myIni) { Select-String -LiteralPath $myIni -Pattern '^\s*port\s*=\s*(\d+)' -ErrorAction SilentlyContinue | Select-Object -First 1 }
    if ($pm) { $port = [int]$pm.Matches[0].Groups[1].Value }
    # another install's MySQL on our port refuses this install's password, and the worldserver closes at once
    $owner = try { $o = Get-ListenerOwner $port; if (-not $o) { throw 'none' }; if ($o.Path) { "$($o.Path)" -replace $userRe, '<user>' } else { '(program not visible to this user)' } } catch { '(nothing listening)' }
    $osLine = if ($IsMacOS) { "macOS: $(& sw_vers -productVersion) ($(& uname -m))" } elseif ($IsUnixLike) { "Linux: $(& uname -sr)" } else { "Windows: $([Environment]::OSVersion.VersionString)" }
    $vcLine = if ($IsMacOS) { "Launcher (WoW Forever Launcher.app) present: $(Test-Path -LiteralPath "$root/WoW Forever Launcher.app")" } elseif ($IsUnixLike) { "Launcher (WowForeverLauncher) present: $(Test-Path -LiteralPath "$root/WowForeverLauncher")" } else { "VC++ 2015-2022 x64 runtime: $([bool](Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64' -ErrorAction SilentlyContinue))" }
    @"
$osLine
CPUs: $([Environment]::ProcessorCount)
Free GB on install drive: $(Get-FreeDiskGB $root)
Install folder has spaces: $($root -match ' ')
Game folder (config\client.txt): $client
Game table languages: $((Get-ChildItem (Join-Path $data 'dbc') -Directory -ErrorAction SilentlyContinue | ForEach-Object Name) -join ', ') | $((Get-Content (Join-Path $data 'dbc/.client-locale') -ErrorAction SilentlyContinue) -join ' | ')
server\data: dbc=$(& $count 'dbc' '*.db2') maps=$(& $count 'maps' '*.map') mmaps=$(& $count 'mmaps' '*.mmap') extract-complete=$(Test-Path (Join-Path $data '.extract-complete'))
MySQL port $port is used by: $owner
Running: $((Get-Process worldserver, bnetserver, mysqld, WoWForeverLauncher -ErrorAction SilentlyContinue | ForEach-Object ProcessName) -join ', ')
Bot chat: on=$($ai.on) service=$($ai.service) model=$($ai.model) workers=$($ai.workers) | bot program running: $botProgram | Ollama answering: $ollamaUp | Ollama processes: $((Get-Process -Name 'ollama*' -ErrorAction SilentlyContinue | ForEach-Object ProcessName) -join ', ')
$vcLine
Files found: $($found -join ', ')
"@ | Set-Content "$stage/system.txt" -Encoding UTF8
    Clean-Stage
    $desk = Get-DesktopFolder
    if (-not $desk -or -not (Test-Path $desk)) { $desk = $root }
    $what = if ($IsUnixLike) { 'archive' } else { 'zip' }
    if ($IsUnixLike) {
        $zip = Join-Path $desk ("wf-bugbundle-{0:yyyyMMdd-HHmm}.tar.gz" -f (Get-Date))
        & tar -C $stage -czf $zip .
        if ($LASTEXITCODE -ne 0) { throw "the archive $zip could not be written." }
    } else {
        $zip = Join-Path $desk ("wf-bugbundle-{0:yyyyMMdd-HHmm}.zip" -f (Get-Date))
        Compress-Archive "$stage\*" $zip -Force
    }
    Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host ''
    Write-Host "Created $zip" -ForegroundColor Green
    Write-Host "Post that $what in our Discord. Account names, e-mails, passwords and addresses were taken out, but please open it and check first."
    if (-not $found.Contains('Server.log')) { Write-Host "No server${PathSep}logs${PathSep}Server.log was found: the server never got far enough to write one. Say so when you post the $what." -ForegroundColor Yellow }
    if ($IsMacOS) { if (-not $NoPause) { try { & open -R $zip 2>$null } catch { } } }   # shows the archive in Finder
    elseif ($IsUnixLike) { if (-not $NoPause -and ($env:DISPLAY -or $env:WAYLAND_DISPLAY) -and (Get-Command xdg-open -ErrorAction SilentlyContinue)) { try { Open-Default (Split-Path $zip -Parent) } catch { } } }
    else { try { Start-Process explorer.exe "/select,`"$zip`"" } catch { } }
} catch {
    Write-Host ''
    Write-Host "The bug report could not be made: $($_.Exception.Message)" -ForegroundColor Red
    Write-Host "Please post a screenshot of this window in our Discord."
}
if (-not $NoPause -and -not ($IsUnixLike -and [Console]::IsInputRedirected)) { Write-Host ''; Read-Host 'Press Enter to close this window' | Out-Null }
