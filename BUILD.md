# Build the launcher and a repack

Commands are run from the repository root. Linux is the main example; Windows differences are in each section.

## 0. Install the tools

Only the .NET SDK is needed for the launcher (section 1). The rest is for a Linux repack (section 2).

**Arch / CachyOS** (these names match a machine that built the server successfully):
```
sudo pacman -S --needed base-devel cmake git boost libmysqlclient84 openssl openssl-3 readline zlib bzip2 ncurses \
    patchelf zip unzip curl libarchive 7zip python iproute2
```
PowerShell 7 is in the AUR: `yay -S powershell-bin`.

**Debian / Ubuntu 24.04** (gcc 13 is Ubuntu 24.04's default; Debian 12 needs a newer gcc):
```
sudo apt install build-essential cmake git libboost-all-dev libmysqlclient-dev libssl-dev libreadline-dev zlib1g-dev libbz2-dev \
    libncurses-dev patchelf zip unzip curl libarchive-tools p7zip-full python3 python3-venv iproute2
```

**Fedora:**
```
sudo dnf install gcc-c++ cmake git boost-devel mysql-devel openssl-devel readline-devel zlib-devel bzip2-devel ncurses-devel \
    patchelf zip unzip curl bsdtar p7zip p7zip-plugins python3 iproute
```

**.NET 10 SDK or newer** (any distribution; skip if `dotnet --version` already says 10.x or higher). Your distribution's `dotnet-sdk` package may be older. The launcher targets .NET 10 (LTS), not 11: .NET 11 refuses to start on x86-64 CPUs without SSE4.2 and POPCNT (older than about 2009 to 2011), .NET 10 still starts on them.
```
curl -sSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 10.0
export DOTNET_ROOT="$HOME/.dotnet" PATH="$HOME/.dotnet:$PATH"      # add to ~/.bashrc
```

**PowerShell 7** (where your distribution has no package; also needs ICU, or run with `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1`):
```
mkdir -p ~/.local/pwsh ~/.local/bin
curl -fL https://github.com/PowerShell/PowerShell/releases/download/v7.7.0/powershell-7.7.0-linux-x64.tar.gz | tar -xz -C ~/.local/pwsh
chmod +x ~/.local/pwsh/pwsh && ln -sf ~/.local/pwsh/pwsh ~/.local/bin/pwsh      # ~/.local/bin must be on PATH
```

The other tools the packager uses (`bash`, `tar`, `ldd`) are part of every base system. `patchelf` may be missing: the packager then installs it into `build/cache` with `python3 -m venv`.

**To run an installed repack** (players, not needed to build): `openssl`, `iproute2` (`ss`), `polkit` (`pkexec`, for the certificate and hosts entry), and for the folder window one of `zenity`, `kdialog` or `yad`. The game itself runs under Wine or Proton.

## 1. The launcher

Needs the .NET 10 SDK or newer (Windows or Linux).

```
dotnet build                                          # all projects (WowForeverLauncher.slnx)
dotnet test                                           # xunit tests: fake processes, ports and files, nothing touches a real server
dotnet run --project src/WowForeverLauncher.App       # add --play to start the game at once
```

A standalone program:

```
dotnet publish src/WowForeverLauncher.App -c Release -r linux-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

- Use `-r win-x64` for Windows (the result is `publish/WowForeverLauncher.exe`).
- Publish the App project, not the solution (the single-file options do not apply to libraries and tests).
- The output is `publish/WowForeverLauncher` plus `forever-launcher.png` and `install-desktop-entry.sh` (Linux: run the script once for the menu entry and icon).
- Release builds carry no `.pdb` path and no folder of the build machine (`Directory.Build.props`).
- Not needed for a repack: `build-package.ps1` publishes the launcher itself.

The launcher's own documentation is `docs/crossplatform.md`.

## 2. A Linux repack

The repack is the package players download: server programs, portable MySQL, PowerShell 7, the launcher, the scripts of `tools/repack`, add-ons and SQL.

### Needs

- PowerShell 7 (`pwsh`), the .NET 10 SDK (or newer), `git`.
- To build the server: cmake, gcc 13 or newer (C++20), boost, openssl, the MySQL 8 client library, readline, zlib, bzip2.
- To package: `patchelf` (or `python3`, which installs it into `build/cache`), `zip`, `unzip`, `curl`, `tar`, `7z` or `bsdtar` (for the base database), `ldd`, `bash`.
- About 50 GB of free disk while the game data is built.
- The server source: <https://github.com/Karrz1/TrinityCore>, branch `forever-bots`. It is found in `$TRINITYCORE_DIR`, else in a `karrz1-TrinityCore` folder next to this repository or one level above it. `build-server.ps1` clones it next to the repository when it is missing.

### Steps

```
pwsh tools/repack/build-server.ps1
pwsh tools/repack/build-package.ps1 -Version 0.1.36 -Client 70938
```

1. `build-server.ps1` applies `tools/repack/patches/*.patch` to the source checkout (patches that are already applied are skipped) and builds Release (servers and extraction tools) into `<source>/build/bin/Release`. Options: `-Jobs N`, `-Source <dir>`, `-BuildType Release|RelWithDebInfo|Debug` (default Release, in `<source>/build`; another type builds in its own folder `<source>/build-<type>`, so each type stays incremental, keeps its debug symbols and is much larger).
2. `build-package.ps1` then:
   - publishes the launcher (`build/launcher`),
   - checks that the client build is in `tools/repack/client-builds.txt` and has a `build_info` row in the source's `sql/custom/auth`, and that every server program was built,
   - stages the server programs and the libraries they need (only glibc comes from the system), portable MySQL, PowerShell 7, the scripts, add-ons and SQL,
   - builds `sql/world.sql` and `sql/hotfixes.sql` by running `build-database.ps1`,
   - checks that no file carries the user name, host name or build folders of this machine (it stops with `TRACE (...)` lines when one does),
   - writes `build/dist/WoW-Forever-Bots-<version>-linux-x64/` and the `.zip` next to it.

   `-Client` is the preferred client build (it goes first in the package's `client-builds.txt`).

Options of `build-package.ps1`:

| Option | Meaning |
|---|---|
| `-Source <dir>` | the TrinityCore checkout (default: as above) |
| `-WorldDumpZip <zip>` | take `world.sql` and `hotfixes.sql` out of a Windows package instead of building them (much faster) |
| `-NoLauncher` | reuse the launcher already published to `build/launcher` |
| `-NoArchive` | stage the folder, no zip |
| `-StageDir <dir>` | write the package here instead of `build/dist` |
| `-BuildType <type>` | `Release` (default), `RelWithDebInfo` or `Debug`: the same value goes to `build-server.ps1` with `-Docker`, the package takes the programs from that type's build folder (and runs `build-server.ps1 -BuildType <type>` itself when that folder has no build yet; a build that is there is packaged as it is), and for a type other than Release the Linux package is not stripped (macOS packages are always stripped). Not for the Windows flow |

### A package for Ubuntu 22.04 and newer (release build)

The programs need the glibc they were linked against; every other library travels in the package. A package built on a current distribution (Arch: glibc 2.43) does not start on Ubuntu 22.04 (glibc 2.35): `version 'GLIBC_2.xx' not found`. The release is therefore built on Ubuntu 22.04 in a container, with the oldest toolchain the server source accepts (cmake 3.24, gcc 11, Boost 1.74; see `tools/repack/docker/Dockerfile.ubuntu2204`). One command compiles the server and makes the package:

```
pwsh tools/repack/build-package.ps1 -Docker -Version 0.1.36 -Client 70938
```

`-Docker` runs `build-server.ps1` and then `build-package.ps1` in the `wow-forever-build` image (built on first use), with the options you gave, so all of them work; compiling again after a change only rebuilds what changed. `pwsh tools/repack/build-server.ps1 -Docker [-Jobs N]` compiles the server alone. Needs only Docker and `pwsh` on the host; paths given as options (`-DbZip`, `-StageDir` ...) must lie in the repository, the server source or the build folder. The package step stops when a file of the package needs a glibc newer than 2.35 (`docker/check-glibc.sh`; `MAX_GLIBC` changes the limit). The package lands in `build/dist/` like a host build (same name: it replaces one built on this machine) and shares `build/cache/`; only the compiler output and the container's home are kept apart in `build/docker/`, so the CMake cache of this machine is not shared with another compiler.

### Where things go

`build/` (git-ignored; `FOREVER_BUILD_DIR` overrides it) holds `cache/` (downloads, database dumps) and `dist/` (the packages). Nothing in the repository depends on a path of the machine it was built on. Delete `build/` to start from nothing.

First run downloads, once, into `build/cache/`: MySQL 8.4.11, PowerShell 7.7.0 and the 147 MB base database of the project's *Forever database* release (checked against its SHA-256). Building the dumps takes several minutes and about 6 GB of disk; the result is cached in `build/cache/db/` and reused until the worldserver, the SQL files, the base files or `build-database.ps1` change. `pwsh tools/repack/build-database.ps1 -Force` rebuilds them on their own.

## 3. A Windows repack

`build-package.ps1` keeps its Windows flow: this folder is `<TrinityCore>/repack`, next to `server-bot/` (the installed build) and `mysql-portable/` (see the header of the script). Windows PowerShell 5.1 runs it.

```
.\build-package.ps1 -Version 0.1.36 [-DbZip <wow-forever-db-*.zip>] [-Source <TrinityCore checkout>] [-LauncherExe <path>]
```

The launcher is published from `src/WowForeverLauncher.App` (`dotnet publish -r win-x64`, needs the .NET SDK) when the script is `tools/repack` of this repository. In `<TrinityCore>/repack` there is no launcher source: publish it here first and pass `-LauncherExe <exe>`. Output: `release/<version>/WoW-Forever-Bots-<version>.zip`, the update zip and `SHA256SUMS.txt`.

## 4. macOS (Apple Silicon)

Everything is native arm64. The game is the Mac client from Battle.net (`/Applications/World of Warcraft/_forever_/World of Warcraft.app`), started by the launcher with no Wine; a Windows client under Wine is the secondary path.

```
xcode-select --install                                   # compiler, git, codesign tools
brew install cmake boost openssl@3 mysql-client@8.4 readline git     # server build only
dotnet build && dotnet test                              # launcher
tools/mac/build-app.sh                                   # publish/mac/WoW Forever Launcher.app (ad-hoc signed, see tools/mac/README.md)
pwsh tools/repack/build-server.ps1                       # server (AppleClang, arm64, Homebrew libraries)
pwsh tools/repack/build-package.ps1 -Version 0.1.36 -Client 70938   # WoW-Forever-Bots-<version>-osx-arm64.zip
```

- The .NET 10 SDK (or newer) and PowerShell 7 must be on `PATH` (any install method); `pwsh` runs all scripts here.
- The packager downloads MySQL 8.4.11 (macOS arm64) and PowerShell 7.7.0 (osx-arm64) once into `build/cache/`, checked against pinned SHA-256 values, bundles the Homebrew libraries the server programs need next to them (`otool`/`install_name_tool`, `@loader_path`) and signs every Mach-O ad hoc, since an arm64 program with a broken signature does not start. It checks the package for traces of the build machine as on Linux.
- Source patches `0004` (OpenSSL legacy provider loaded from the programs' folder) and `0005` (resident memory through Mach) are macOS-only.
- The package has `.sh` entry points and `.command` twins for Finder; the player runs `xattr -dr com.apple.quarantine <folder>` once for a downloaded zip (Install does it).
- Not verified: a full TrinityCore compile on macOS (the patches apply, the packager ran against a stand-in build tree), the world/hotfix dump on macOS, and the game itself. See the notes at the end of tools/mac/README.md.

## More

`tools/repack/README.md` has the folder map, the rules the scripts follow (PowerShell 5.1 compatible, ASCII, Linux code in `$IsLinux` branches), the Windows/Linux package differences, the database dump details, the source patches and the "no trace of the build machine" rules.
