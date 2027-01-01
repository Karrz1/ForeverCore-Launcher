namespace WowForeverLauncher.Core.Hosting;

/// <summary>Texts of the friend kit. @@NAME@@ placeholders are filled by <see cref="FriendKit"/>.</summary>
internal static class KitTexts
{
    public const string Readme = """
        WoW Forever - join "@@NAME@@"

        Server address:     @@ADDRESS@@
        Portal name:        @@PORTAL@@
        Server public key:  @@KEY@@
        Region group:       @@GROUP@@
        Ports (TCP):        @@LOGIN@@ login, @@REST@@ login web page, @@WORLD@@ world
        Certificate (ca.pem) fingerprint, SHA-256, compare it with the host:
        @@SHA256@@

        The game only talks to servers whose name ends in .actual.battle.net and checks the server's certificate. ca.pem is the public
        certificate of the host's own certificate authority. It is limited to names under actual.battle.net, so it cannot vouch for any
        other website. Install it once; it is removed again by the leave script.

        EASY WAY
        Open the WoW Forever launcher, add a server with the address, portal, public key and region group above, press PLAY. The
        launcher offers to trust the certificate and to set the hosts line.

        BY SCRIPT
        Windows: right-click join-server.bat > Run as administrator. It trusts ca.pem for this PC, adds
                 "@@ADDRESS@@ @@PORTAL@@" to the Windows hosts file and tests the three ports.
                 leave-server.bat undoes both.
        Linux:   ./join-server.sh
                 It adds the hosts line to /etc/hosts and ca.pem to the system's trusted certificates (update-ca-certificates, or
                 trust / update-ca-trust). Both ask for your password (sudo or pkexec). Programs that use the system's certificate
                 list, such as the game's compatibility layer, then trust the server.
                 ./leave-server.sh undoes both.
        macOS:   ./join-server.sh in Terminal
                 It adds the hosts line to /etc/hosts and ca.pem to the System keychain (security add-trusted-cert), and clears the
                 DNS cache. Both ask for your Mac's administrator password (sudo). ./leave-server.sh undoes both.

        BY HAND
        1. Trust ca.pem: Windows: double-click > Install Certificate > Local Machine > Place all certificates in the following store >
           Trusted Root Certification Authorities. Linux: copy it to /usr/local/share/ca-certificates/ and run update-ca-certificates,
           or run "sudo trust anchor --store ca.pem". macOS: run
           "sudo security add-trusted-cert -d -r trustRoot -k /Library/Keychains/System.keychain ca.pem".
        2. Hosts file (Windows: C:\Windows\System32\drivers\etc\hosts, Linux and macOS: /etc/hosts), add the line:
           @@ADDRESS@@ @@PORTAL@@
           (if the address is a name, use its IP address)
        3. Log in with an account the host made for you on their server.

        Only join servers of people you trust. Never ask for or send ca.key: it must stay on the host's PC.
        """;

    public const string JoinBatch = """
        @echo off
        net session >nul 2>&1
        if errorlevel 1 (
          echo Please right-click this file and choose "Run as administrator".
          pause
          exit /b 1
        )
        powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0join-server.ps1"
        echo.
        pause
        """;

    public const string LeaveBatch = """
        @echo off
        net session >nul 2>&1
        if errorlevel 1 (
          echo Please right-click this file and choose "Run as administrator".
          pause
          exit /b 1
        )
        powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0leave-server.ps1"
        echo.
        pause
        """;

    private const string PowerShellCommon = """
        $ErrorActionPreference = 'Stop'
        $address = '@@ADDRESS@@'
        $portal = '@@PORTAL@@'
        $marker = '@@MARKER@@'
        $hosts = Join-Path $env:SystemRoot 'System32\drivers\etc\hosts'
        function Test-NamesPortal([string]$text) {
            $names = @(($text -replace '#.*$', '') -split '\s+' | Where-Object { $_ })
            $names.Count -gt 1 -and ($names[1..($names.Count - 1)] -contains $portal)
        }
        # An antivirus that guards the hosts file may refuse the write for a moment: try a few times.
        function Save-Hosts([string[]]$lines) {
            $why = ''
            if ((Test-Path -LiteralPath $hosts) -and -not (Test-Path -LiteralPath "$hosts.wowforever.bak")) { Copy-Item -LiteralPath $hosts -Destination "$hosts.wowforever.bak" }
            for ($try = 1; $try -le 3; $try++) {
                try { Set-Content -LiteralPath $hosts -Value $lines -Encoding ascii -ErrorAction Stop; return $true }
                catch { $why = $_.Exception.Message; Start-Sleep -Seconds 2 }
            }
            Write-Warning "Windows did not let us write the hosts file ($why). Usually an antivirus protects it, or the file is set to Read-only."
            $false
        }
        function Get-OtherLines {
            if (Test-Path -LiteralPath $hosts) { @(Get-Content -LiteralPath $hosts | Where-Object { -not (Test-NamesPortal $_) }) } else { @() }
        }
        """;

    public const string JoinPowerShell = PowerShellCommon + """


        $ports = @(@@LOGIN@@, @@REST@@, @@WORLD@@)
        $ca = Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) 'ca.pem'

        Write-Host 'Trusting the server certificate (limited to names under actual.battle.net)...'
        & certutil.exe -addstore -f Root $ca | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Windows did not accept the certificate.' }

        $ip = $null
        if (-not [Net.IPAddress]::TryParse($address, [ref]$ip)) {
            $ip = [Net.Dns]::GetHostAddresses($address) | Where-Object { $_.AddressFamily -eq 'InterNetwork' } | Select-Object -First 1
        }
        if (-not $ip) { throw "Could not find the address '$address'. Check your internet connection." }

        $line = "$ip $portal # $marker"
        Write-Host "Adding the hosts line: $line"
        if (-not (Save-Hosts (@(Get-OtherLines) + $line))) {
            Write-Host "Add this line yourself at the end of $hosts (Notepad, run as administrator):" -ForegroundColor Yellow
            Write-Host "    $line" -ForegroundColor Yellow
            exit 1
        }

        foreach ($port in $ports) {
            $client = New-Object Net.Sockets.TcpClient
            $open = $client.BeginConnect($ip.ToString(), $port, $null, $null).AsyncWaitHandle.WaitOne(2500) -and $client.Connected
            $client.Close()
            if ($open) { Write-Host "Port ${port}: reachable" -ForegroundColor Green }
            else { Write-Host "Port ${port}: no answer (the server is off, or the port is not forwarded / allowed in its firewall)" -ForegroundColor Yellow }
        }
        Write-Host 'Done. Add the server in the launcher (or start the game) and log in.'
        """;

    public const string LeavePowerShell = PowerShellCommon + """


        Write-Host 'Removing the certificate...'
        & certutil.exe -delstore Root @@SHA1@@ | Out-Null
        Write-Host 'Removing the hosts line...'
        if (-not (Save-Hosts (Get-OtherLines))) { exit 1 }
        Write-Host 'Done.'
        """;

    private const string ShellCommon = """
        set -eu
        ADDRESS='@@ADDRESS@@'
        PORTAL='@@PORTAL@@'
        MARKER='@@MARKER@@'
        HERE=$(cd "$(dirname "$0")" && pwd)

        if [ "$(id -u)" -eq 0 ]; then ASROOT=
        elif command -v sudo >/dev/null 2>&1; then ASROOT=sudo
        elif command -v pkexec >/dev/null 2>&1; then ASROOT=pkexec
        else ASROOT=
        fi

        # the same tools the launcher uses: security add-trusted-cert (macOS), update-ca-certificates (Debian, Ubuntu), trust anchor (Fedora, Arch,
        # openSUSE), update-ca-trust
        store_ca() {
          name="wow-forever-@@SHA16@@.crt"
          if [ "$(uname -s)" = Darwin ]; then
            if [ "$1" = add ]; then
              $ASROOT /usr/bin/security add-trusted-cert -d -r trustRoot -k /Library/Keychains/System.keychain "$HERE/ca.pem"
            else
              $ASROOT /usr/bin/security remove-trusted-cert -d "$HERE/ca.pem" || true
              $ASROOT /usr/bin/security delete-certificate -Z @@SHA1@@ /Library/Keychains/System.keychain
            fi
          elif command -v update-ca-certificates >/dev/null 2>&1; then
            if [ "$1" = add ]; then
              $ASROOT sh -c 'mkdir -p /usr/local/share/ca-certificates && cp "$1" "/usr/local/share/ca-certificates/$2" && update-ca-certificates' sh "$HERE/ca.pem" "$name"
            else
              $ASROOT sh -c 'rm -f "/usr/local/share/ca-certificates/$1" && update-ca-certificates --fresh' sh "$name"
            fi
          elif command -v trust >/dev/null 2>&1; then
            if [ "$1" = add ]; then verb=store; else verb=remove; fi
            $ASROOT sh -c 'trust anchor "--$1" "$2" && { ! command -v update-ca-trust >/dev/null 2>&1 || update-ca-trust extract; }' sh "$verb" "$HERE/ca.pem"
          elif command -v update-ca-trust >/dev/null 2>&1; then
            dir=/etc/pki/ca-trust/source/anchors
            [ -d "$dir" ] || dir=/etc/ca-certificates/trust-source/anchors
            if [ "$1" = add ]; then
              $ASROOT sh -c 'cp "$1" "$2/$3" && update-ca-trust' sh "$HERE/ca.pem" "$dir" "$name"
            else
              $ASROOT sh -c 'rm -f "$1/$2" && update-ca-trust' sh "$dir" "$name"
            fi
          else
            echo "No tool for the system certificate store found."; return 1
          fi
        }

        # every hosts line that names the portal is dropped (the other lines stay as they are)
        hosts_without_portal() {
          awk -v p="$PORTAL" '{ c = $0; sub(/#.*/, "", c); n = split(c, t, /[ \t]+/); hit = 0; for (i = 2; i <= n; i++) if (tolower(t[i]) == p) hit = 1; if (!hit) print }' /etc/hosts
        }

        write_hosts() {
          if [ -z "$ASROOT" ] && [ "$(id -u)" -ne 0 ]; then
            echo "No sudo or pkexec found. Make /etc/hosts say:"; cat "$1"; return 1
          fi
          if [ ! -e /etc/hosts.wowforever.bak ]; then $ASROOT cp -p /etc/hosts /etc/hosts.wowforever.bak; fi
          $ASROOT sh -c 'cat "$1" > /etc/hosts' sh "$1"
          # macOS keeps looked-up names in a cache: without this the new line is not seen for a while
          if [ "$(uname -s)" = Darwin ]; then dscacheutil -flushcache; $ASROOT killall -HUP mDNSResponder || true; fi
        }
        """;

    public const string JoinShell = "#!/bin/sh\n# WoW Forever: join @@NAME@@. Usage: ./join-server.sh\n" + ShellCommon + """


        case $ADDRESS in
          *:*) IP=$ADDRESS ;;
          *[!0-9.]*)
            if command -v getent >/dev/null 2>&1; then IP=$(getent ahostsv4 "$ADDRESS" | awk 'NR == 1 { print $1 }')
            else IP=$(dscacheutil -q host -a name "$ADDRESS" | awk '/^ip_address:/ { print $2; exit }'); fi ;;
          *) IP=$ADDRESS ;;
        esac
        [ -n "$IP" ] || { echo "Could not find the address '$ADDRESS'."; exit 1; }

        echo "Adding the hosts line: $IP $PORTAL # $MARKER"
        TMP=$(mktemp)
        hosts_without_portal > "$TMP"
        echo "$IP $PORTAL # $MARKER" >> "$TMP"
        write_hosts "$TMP" || { rm -f "$TMP"; exit 1; }
        rm -f "$TMP"

        echo "Trusting the server certificate in the system store (limited to names under actual.battle.net)..."
        store_ca add || { echo "Add ca.pem to your system's trusted certificates yourself."; exit 1; }

        if command -v nc >/dev/null 2>&1; then
          for port in @@LOGIN@@ @@REST@@ @@WORLD@@; do
            if nc -z -w 3 "$IP" "$port" 2>/dev/null; then echo "Port $port: reachable"
            else echo "Port $port: no answer (the server is off, or the port is not forwarded / allowed in its firewall)"; fi
          done
        fi
        echo "Done. Add the server in the launcher (or start the game) and log in."
        """;

    public const string LeaveShell = "#!/bin/sh\n# WoW Forever: leave @@NAME@@. Usage: ./leave-server.sh\n" + ShellCommon + """


        echo "Removing the hosts line..."
        TMP=$(mktemp)
        hosts_without_portal > "$TMP"
        write_hosts "$TMP" || { rm -f "$TMP"; exit 1; }
        rm -f "$TMP"

        echo "Removing the certificate from the system store..."
        store_ca remove || { echo "Remove the certificate yourself: it is the file wow-forever-@@SHA16@@ in your system's CA store."; exit 1; }
        echo "Done."
        """;
}
