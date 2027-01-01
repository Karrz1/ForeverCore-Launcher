# Administrator rights for the installer (it trusts the local certificate and adds the hosts line in make-certs.ps1).
#   elevate.ps1 -Test                       -> $true when this window already runs as administrator
#   elevate.ps1 -Who                        -> the Windows user (SID) this window runs as
#   elevate.ps1 -Script <path> [-Pass ...]  -> starts that script again as administrator (Windows asks once) and waits for it
#   elevate.ps1 -Script <path> [-Pass ...] -Relay -> the same without a window: what the script prints is printed here line by line,
#                                              and its exit code comes back (1 and an "Install stopped:" line when the answer was No)
# The launcher starts the install as the normal user and reads its output through a pipe. Windows gives an administrator process no
# pipe of ours, so with -Relay the script prints into a file in the temporary folder and this side follows the file (-Worker is the
# administrator side of it). When this side ends early (the launcher's Cancel), the worker stops the script and what it started.
param([switch]$Test, [switch]$Who, [string]$Script, [string[]]$Pass = @(), [switch]$Relay, [switch]$Worker, [string]$Line, [string]$Dir, [int]$Parent)

# Copies what was added to the file since $state.At to the screen, whole lines only (all of it with -Last).
function Copy-NewLines($state, [switch]$Last) {
    if (-not (Test-Path -LiteralPath $state.File)) { return }
    $f = New-Object IO.FileStream($state.File, [IO.FileMode]::Open, [IO.FileAccess]::Read, ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
    try {
        if ($f.Length -gt $state.At) {
            [void]$f.Seek($state.At, [IO.SeekOrigin]::Begin)
            $bytes = New-Object byte[] ($f.Length - $state.At)
            $n = $f.Read($bytes, 0, $bytes.Length)
            $state.At += $n
            $chars = New-Object char[] ($state.Decoder.GetCharCount($bytes, 0, $n))   # a decoder: a letter of two bytes can be cut in half here
            [void]$state.Decoder.GetChars($bytes, 0, $n, $chars, 0)
            $state.Rest += (-join $chars)
        }
    } finally { $f.Dispose() }
    while (($i = $state.Rest.IndexOf("`n")) -ge 0) {
        Write-Host $state.Rest.Substring(0, $i).TrimEnd("`r")
        $state.Rest = $state.Rest.Substring($i + 1)
    }
    if ($Last -and $state.Rest) { Write-Host $state.Rest; $state.Rest = '' }
}
function Stop-Tree([int]$Id) { & "$env:SystemRoot\System32\taskkill.exe" /F /T /PID $Id 2>&1 | Out-Null }

if ($Test) {
    return ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}
if ($Who) { return [Security.Principal.WindowsIdentity]::GetCurrent().User.Value }
if ($Worker) {
    $rest = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($Line))
    $boss = Get-Process -Id $Parent -ErrorAction SilentlyContinue
    [IO.File]::WriteAllText((Join-Path $Dir 'in.txt'), '')   # nobody types an answer
    $p = Start-Process powershell.exe -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$Script`" $rest" -NoNewWindow -PassThru `
        -RedirectStandardInput (Join-Path $Dir 'in.txt') -RedirectStandardOutput (Join-Path $Dir 'out.txt') -RedirectStandardError (Join-Path $Dir 'err.txt')
    $null = $p.Handle   # without it the exit code is gone when the process has ended
    while (-not $p.WaitForExit(500)) {
        if (-not $boss -or $boss.HasExited) { Stop-Tree $p.Id; exit 1 }
    }
    exit $p.ExitCode
}
$argList = "-NoProfile -ExecutionPolicy Bypass -File `"$Script`" -Elevated"
foreach ($a in $Pass) { $argList += ' ' + $a }
if (-not $Relay) {
    Write-Host 'Windows will ask for permission once: it is needed to trust the local certificate and add the hosts line.'
    Start-Process powershell.exe -ArgumentList $argList -Verb RunAs -Wait
    return
}
Write-Host 'Windows asks for permission now: it is needed to trust the local certificate and add the hosts line. Press Yes.'
$dir = Join-Path ([IO.Path]::GetTempPath()) "wfb-install-$PID-$([Guid]::NewGuid().ToString('N').Substring(0, 8))"
New-Item -ItemType Directory -Force $dir | Out-Null
$code = 1
try {
    $line = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes((@('-Elevated') + $Pass) -join ' '))
    try {
        $w = Start-Process powershell.exe -Verb RunAs -WindowStyle Hidden -PassThru -ErrorAction Stop -ArgumentList (
            "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Worker -Script `"$Script`" -Line $line -Dir `"$dir`" -Parent $PID")
    } catch {
        Write-Host "Install stopped: Windows did not give the permission ($($_.Exception.Message)) Nothing was changed. The install needs it once, to trust the server's certificate and to add the hosts line. Try again and press Yes when Windows asks. If Windows asks for a password, your Windows account has no administrator rights: type the name and password of an administrator of this PC there."
        return 1
    }
    $null = $w.Handle
    $out = @{ File = (Join-Path $dir 'out.txt'); At = [long]0; Rest = ''; Decoder = [Console]::OutputEncoding.GetDecoder() }
    $err = @{ File = (Join-Path $dir 'err.txt'); At = [long]0; Rest = ''; Decoder = [Console]::OutputEncoding.GetDecoder() }
    while (-not $w.WaitForExit(250)) { Copy-NewLines $out }
    Copy-NewLines $err -Last   # before the last lines: the launcher shows the last one when the script gave no reason
    Copy-NewLines $out -Last
    $code = $w.ExitCode
    if ($code -and $out.At -eq 0 -and $err.At -eq 0) {   # the other side never got to the script
        Write-Host "Install stopped: Windows gave the permission, but the script could not be opened as administrator (code $code). A network drive or a private folder does that. Move the whole folder to something like C:\WoWForever and try again."
    }
} finally { Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue }
return $code
