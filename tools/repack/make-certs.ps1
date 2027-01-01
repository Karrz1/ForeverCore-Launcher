# One-time setup (runs as the normal user; Windows asks for administrator rights once, for the two steps that need them): own
# name-constrained CA + certificate for trinity.actual.battle.net, trusts the CA for this PC, adds the hosts entry. Keys stay on THIS PC;
# never share certs\ca.key.
# Remove everything again with Uninstall.cmd (repack\uninstall.ps1).
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
. "$PSScriptRoot/platform.ps1"
$certs = Join-Path $root 'certs'
New-Item -ItemType Directory -Force $certs | Out-Null
# Use the openssl that ships with the package (tools\openssl). One found on the PATH (Git, other installs) may look for a
# config file that does not exist on this PC ("Can't open ...\SSL/openssl.cnf"), so every call below gets its own -config.
$openssl = Join-Path $root "tools/openssl/openssl$ExeSuffix"
if ($IsMacOS -and -not (Test-Path $openssl)) {
    # macOS ships LibreSSL as /usr/bin/openssl (it lacks `verify -verify_hostname`, handled below); a Homebrew OpenSSL is preferred when it is installed
    foreach ($c in '/opt/homebrew/opt/openssl@3/bin/openssl', '/opt/homebrew/bin/openssl', '/usr/local/opt/openssl@3/bin/openssl', '/usr/local/bin/openssl') { if (Test-Path $c) { $openssl = $c; break } }
}
if (-not (Test-Path $openssl)) { $openssl = (Get-Command openssl -ErrorAction SilentlyContinue).Source }
if (-not $openssl -or -not (Test-Path $openssl)) {
    if ($IsMacOS) { throw 'openssl not found (macOS has /usr/bin/openssl; with Homebrew: brew install openssl). Install it, then run this again.' }
    if ($IsUnixLike) { throw 'openssl not found. Install it with your package manager (for example: sudo apt install openssl, sudo pacman -S openssl), then run this again.' }
    throw 'openssl not found (the package should include tools\openssl).'
}
Set-Location $certs
function Run-OpenSsl {
    param([string]$What, [string[]]$OpenSslArgs)
    $old = $ErrorActionPreference; $ErrorActionPreference = 'Continue'   # openssl writes its progress to stderr; that is not an error
    $out = & $openssl @OpenSslArgs 2>&1
    $ErrorActionPreference = $old
    if ($LASTEXITCODE -ne 0) {
        throw "Could not create the certificate ($What failed). openssl said: $(($out | Out-String).Trim())"
    }
}
# Every install makes its own CA. A friend's PC trusts its own CA and the host's, so each CA gets this PC's name and the date in
# its name (still starting "WoW Forever Local CA", which Uninstall looks for), and the server certificate names its CA by key
# (authorityKeyIdentifier): Windows then never mixes up two CAs with the same name when it checks a friend's server.
$computer = if ($IsUnixLike) { [Environment]::MachineName } else { $env:COMPUTERNAME }
$caTag = (($computer -replace '[^A-Za-z0-9-]', '') + ' ' + (Get-Date -Format 'yyyy-MM-dd')).Trim()
@"
[req]
distinguished_name=dn
x509_extensions=ca
prompt=no
[dn]
CN=WoW Forever Local CA $caTag
[ca]
basicConstraints=critical,CA:TRUE
keyUsage=critical,keyCertSign,cRLSign
subjectKeyIdentifier=hash
nameConstraints=critical,permitted;DNS:actual.battle.net
"@ | Set-Content ca.cnf -Encoding ascii
@"
[req]
distinguished_name=dn
prompt=no
[dn]
CN=trinity.actual.battle.net
"@ | Set-Content server.cnf -Encoding ascii
@"
subjectAltName=DNS:trinity.actual.battle.net
extendedKeyUsage=serverAuth
authorityKeyIdentifier=keyid:always
"@ | Set-Content leaf.ext -Encoding ascii
if ($IsUnixLike) { Add-Content leaf.ext @('basicConstraints=critical,CA:FALSE', 'keyUsage=critical,digitalSignature,keyEncipherment', 'subjectKeyIdentifier=hash') -Encoding ascii }
# The server certificate lasts 395 days: browsers and system TLS stacks (Apple's above all) refuse a server certificate valid for more than
# 398 days, which showed as connection problems with the 825 days used before. The CA may live longer (825 days). A certificate that is
# about to expire (30 days) or lasts longer than 398 days is made again under the same CA, so nobody has to trust anything new; a CA
# that is about to expire is made again with everything under it.
$leafDays = 395
$haveCa = (Test-Path ca.pem) -and (Test-Path ca.key)
if ($haveCa) {
    & $openssl x509 -in ca.pem -noout -checkend 2592000 *> $null
    if ($LASTEXITCODE -ne 0) { $haveCa = $false }
}
# a date of an openssl -startdate / -enddate line ("notAfter=Feb  1 10:00:00 2029 GMT")
function Get-CertDate([string]$File, [string]$Field) {
    $t = ((& $openssl x509 -in $File -noout "-$Field") -replace '^not(Before|After)=', '' -replace '\s+GMT$', '' -replace '\s+', ' ').Trim()
    [datetime]::ParseExact($t, 'MMM d HH:mm:ss yyyy', [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::None)
}
if ($haveCa -and (Test-Path chain.pem) -and (Test-Path server.pem)) {
    $leafStale = $false
    & $openssl x509 -in server.pem -noout -checkend 2592000 *> $null
    if ($LASTEXITCODE -ne 0) { $leafStale = $true }
    else {
        try {
            $from = Get-CertDate 'server.pem' 'startdate'
            $to = Get-CertDate 'server.pem' 'enddate'
            if (($to - $from).TotalDays -gt 398) { $leafStale = $true }
        } catch { }
    }
    if ($leafStale) { Remove-Item server.key, server.csr, server.pem, chain.pem -ErrorAction SilentlyContinue }
}
# done only when the finished chain exists; a half-finished earlier try is thrown away and made again
if (-not (Test-Path chain.pem)) {
    if (-not $haveCa) {
        Remove-Item ca.key, ca.pem, ca.srl, server.key, server.csr, server.pem, chain.pem -ErrorAction SilentlyContinue
        Run-OpenSsl 'making the CA' @('req', '-x509', '-newkey', 'rsa:3072', '-nodes', '-keyout', 'ca.key', '-out', 'ca.pem', '-days', '825', '-config', 'ca.cnf')
    }
    Remove-Item server.key, server.csr, server.pem -ErrorAction SilentlyContinue
    Run-OpenSsl 'making the server key' @('req', '-new', '-newkey', 'rsa:2048', '-nodes', '-keyout', 'server.key', '-out', 'server.csr', '-config', 'server.cnf')
    if (-not (Test-Path server.csr)) { throw 'Could not create the certificate: openssl did not write server.csr.' }
    Run-OpenSsl 'signing the server certificate' @('x509', '-req', '-in', 'server.csr', '-CA', 'ca.pem', '-CAkey', 'ca.key', '-CAcreateserial', '-out', 'server.pem', '-days', "$leafDays", '-extfile', 'leaf.ext')
    if (-not (Test-Path server.pem)) { throw 'Could not create the certificate: openssl did not write server.pem.' }
    if ($IsUnixLike) {
        # LibreSSL (macOS) has no -verify_hostname: its check is the server purpose (the name is in the certificate's subjectAltName either way)
        $verify = if ((& $openssl version) -match '^LibreSSL') { @('verify', '-CAfile', 'ca.pem', '-purpose', 'sslserver', 'server.pem') } else { @('verify', '-CAfile', 'ca.pem', '-verify_hostname', 'trinity.actual.battle.net', 'server.pem') }
        Run-OpenSsl 'checking the server certificate against the CA' $verify
    }
    Get-Content server.pem, ca.pem | Set-Content chain.pem
    if ($IsUnixLike) { & chmod 600 ca.key server.key; & chmod 644 ca.pem chain.pem }   # the keys stay private to this user
}
if ($IsUnixLike) {
    # Linux: the CA goes into the system certificate store and the hosts line into /etc/hosts, both through root (pkexec or sudo, asked once).
    # macOS: the CA goes into the System keychain (security add-trusted-cert) and the hosts line into /etc/hosts (sudo, or the system password window).
    $portal = 'trinity.actual.battle.net'
    function Invoke-RootStep([string]$Program, [string[]]$Arguments) {   # runs a command as root, shows what it printed, returns its exit code (Invoke-AsRoot gives the output, then the code)
        try { $r = @(Invoke-AsRoot $Program $Arguments) } catch { Write-Warning $_.Exception.Message; return 1 }
        if ($r.Count -gt 1) { $r[0..($r.Count - 2)] | ForEach-Object { Write-Host $_ } }
        [int]$r[-1]
    }
    function Test-Tool([string]$Name) { [bool](Get-Command $Name -ErrorAction SilentlyContinue) -or (Test-Path "/usr/sbin/$Name") -or (Test-Path "/sbin/$Name") }
    # true when the system certificate bundle holds this CA
    function Test-CaInSystemStore([string]$CaPem) {
        if ($IsMacOS) {   # the System keychain holds a certificate with this SHA-1
            $sha1 = (New-Object Security.Cryptography.X509Certificates.X509Certificate2 $CaPem).Thumbprint
            return [bool](@(& security find-certificate -a -Z -c 'WoW Forever Local CA' /Library/Keychains/System.keychain 2>$null) -match "SHA-1 hash:\s*$sha1")
        }
        $body = ((Get-Content -LiteralPath $CaPem | Where-Object { $_ -notmatch '-----' }) -join '') -replace '\s', ''
        if (-not $body) { return $false }
        foreach ($b in '/etc/ssl/certs/ca-certificates.crt', '/etc/pki/tls/certs/ca-bundle.crt', '/etc/ca-certificates/extracted/tls-ca-bundle.pem', '/etc/ssl/cert.pem') {
            if (-not (Test-Path -LiteralPath $b -PathType Leaf)) { continue }
            if (((Get-Content -LiteralPath $b -Raw) -replace '\s', '').Contains($body)) { return $true }
        }
        $false
    }
    # update-ca-certificates (Debian, Ubuntu), else p11-kit's `trust anchor` (Fedora, Arch, openSUSE), else the anchors folder plus update-ca-trust. 2 when there is no such tool.
    function Add-CaToSystemStore([string]$CaPem) {
        if ($IsMacOS) { return (Invoke-RootStep '/usr/bin/security' @('add-trusted-cert', '-d', '-r', 'trustRoot', '-k', '/Library/Keychains/System.keychain', $CaPem)) }
        $sha = ((& $openssl x509 -in $CaPem -noout -fingerprint -sha256) -replace '^.*=', '' -replace ':', '').ToLower().Substring(0, 16)
        $name = "wow-forever-$sha.crt"
        if (Test-Tool 'update-ca-certificates') {
            return (Invoke-RootStep '/bin/sh' @('-c', 'set -e; mkdir -p "$1"; cp "$3" "$1/$2"; chmod 644 "$1/$2"; update-ca-certificates', 'sh', '/usr/local/share/ca-certificates', $name, $CaPem))
        }
        if (Test-Tool 'trust') {
            return (Invoke-RootStep '/bin/sh' @('-c', 'set -e; trust anchor --store "$1"; if command -v update-ca-trust >/dev/null 2>&1; then update-ca-trust extract; fi', 'sh', $CaPem))
        }
        if (Test-Tool 'update-ca-trust') {
            $dir = '/etc/pki/ca-trust/source/anchors'
            if (-not (Test-Path $dir) -and (Test-Path '/etc/ca-certificates/trust-source/anchors')) { $dir = '/etc/ca-certificates/trust-source/anchors' }
            return (Invoke-RootStep '/bin/sh' @('-c', 'set -e; mkdir -p "$1"; cp "$3" "$1/$2"; chmod 644 "$1/$2"; update-ca-trust', 'sh', $dir, $name, $CaPem))
        }
        2
    }
    if (Test-CaInSystemStore "$certs/ca.pem") { 'The CA is already trusted by the system certificate store.' }
    else {
        'Trusting the CA in the system certificate store (asks for your password once)...'
        $rc = Add-CaToSystemStore "$certs/ca.pem"
        if ($rc -eq 2) { Write-Warning 'No tool to change the system certificate store was found (update-ca-certificates, trust or update-ca-trust). Add certs/ca.pem to the system store by hand.' }
        elseif ($rc) { Write-Warning "The system certificate store was not changed (exit ${rc}: the root rights were refused, or the tool failed). Run Install$CmdSuffix again, or add $certs/ca.pem to the system store by hand." }
        elseif (Test-CaInSystemStore "$certs/ca.pem") { 'The CA is trusted now.' }
        else { 'The store tool finished; this system keeps its trusted CAs somewhere this script does not read, so the result could not be checked here.' }
    }
    $hostsFile = '/etc/hosts'
    $hostsLine = "127.0.0.1 $portal # wow-forever-local"
    $addr = $null
    try {
        $m = Get-Content -LiteralPath $hostsFile -ErrorAction Stop | Where-Object { $_ -match "^[^#]*\s$([regex]::Escape($portal))(\s|$)" } | Select-Object -First 1
        if ($m) { $addr = ($m.Trim() -split '\s+')[0] }
    } catch { }
    if ($addr) {
        if ($addr -eq '127.0.0.1') { "$portal already points to 127.0.0.1 in $hostsFile." }
        else { Write-Warning "$hostsFile sends $portal to $addr (a friend's server). Your own server needs 127.0.0.1: change that line by hand ($hostsLine) when you want to play on this PC." }
    } else {
        # a copy of the original is kept once as hosts.wowforever.bak; the file is appended to in place (symbolic links and bind mounts survive)
        $append = 'f=$1; if [ -e "$f" ] && [ ! -e "$f.wowforever.bak" ]; then cp -p "$f" "$f.wowforever.bak"; fi; if [ -s "$f" ] && [ -n "$(tail -c1 "$f")" ]; then echo >> "$f"; fi; printf "%s\n" "$2" >> "$f"'
        if ($IsMacOS) { $append += ' && { dscacheutil -flushcache; killall -HUP mDNSResponder; true; }' }   # macOS caches names: the new line is only seen after that
        $writable = $false
        try { $fs = [IO.File]::Open($hostsFile, 'Append', 'Write'); $fs.Close(); $writable = $true } catch { }
        if ($writable) { & /bin/sh -c $append sh $hostsFile $hostsLine; $rc = $LASTEXITCODE }
        else { $rc = Invoke-RootStep '/bin/sh' @('-c', $append, 'sh', $hostsFile, $hostsLine) }
        if ($rc -eq 0) { "Added `"$hostsLine`" to $hostsFile." }
        else {
            Write-Warning "The hosts file ($hostsFile) was not changed (the root rights were refused or are not available)."
            Write-Host "Add this line yourself at the end of $hostsFile (for example: sudo nano $hostsFile), then run Install$CmdSuffix again:" -ForegroundColor Yellow
            Write-Host "    127.0.0.1 $portal" -ForegroundColor Yellow
        }
    }
    $conf = "$root/server/bnetserver.conf"
    if (Test-Path -LiteralPath $conf) {
        $lines = @(Get-Content -LiteralPath $conf); $orig = $lines -join "`n"
        foreach ($want in @(@('CertificatesFile', "$certs/chain.pem"), @('PrivateKeyFile', "$certs/server.key"))) {
            $new = "$($want[0]) = `"$($want[1])`""; $hit = $false
            $lines = @($lines | ForEach-Object { if ($_ -match "^\s*$($want[0])\s*=") { $hit = $true; $new } else { $_ } })
            if (-not $hit) { $lines += $new }
        }
        if (($lines -join "`n") -ne $orig) { Set-Content -LiteralPath $conf $lines -Encoding ascii }
    }
    if ($IsMacOS) { Write-Host "Note for Wine, CrossOver and Whisky: the game runs inside a Wine prefix with its own certificate store. The step above trusts the CA for macOS; the WoW Forever launcher also imports certs/ca.pem as a trusted root CA into the game's prefix when it sets the game up. If the game still reports a certificate error at the login screen, import certs/ca.pem into that prefix by hand as a trusted root CA, then start the game again." }
    else { Write-Host "Note for Wine and Proton: the game runs inside a Wine prefix. Wine and Proton read the system certificate store (/etc/ssl/certs/ca-certificates.crt or your distribution's file), so the step above is normally enough. If the game still reports a certificate error at the login screen, the prefix does not see the system store: import certs/ca.pem as a trusted root CA into that prefix (the WowForeverLauncher setup does this for you), then start the game again." }
    "Done. bnetserver.conf points CertificatesFile at $certs/chain.pem and PrivateKeyFile at $certs/server.key."
    return
}
# Windows: trusting the CA (certificate store of this PC) and the hosts line need administrator rights. Everything above ran as the normal
# user; these two steps run in a separate administrator process (one Windows prompt) and what it printed comes back through a file.
$adminLog = Join-Path $certs 'trust-windows.log'
Remove-Item -LiteralPath $adminLog -ErrorAction SilentlyContinue
Write-Host 'Windows asks for permission now: it is needed to trust the local certificate and add the hosts line.'
$rc = @(Invoke-AsRoot 'powershell.exe' @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $PSScriptRoot 'trust-certs-windows.ps1'), '-Certs', $certs, '-Log', $adminLog))[-1]
$said = @(if (Test-Path -LiteralPath $adminLog) { Get-Content -LiteralPath $adminLog })
Remove-Item -LiteralPath $adminLog -ErrorAction SilentlyContinue
foreach ($line in $said) {
    if ($line -like 'WARNING: *') { Write-Warning $line.Substring(9) } elseif ($line -notlike 'ERROR: *') { Write-Host $line }
}
if ($rc -eq 1223) { throw 'The Windows permission was refused, so the certificate is not trusted and the hosts line is not added. Run Install again and answer Yes.' }
if ($rc -ne 0) {
    $why = @($said | Where-Object { $_ -like 'ERROR: *' } | ForEach-Object { $_.Substring(7) })
    throw "The local certificate could not be trusted ($(if ($why) { $why[0] } else { "exit code $rc" })). Run Install again."
}
