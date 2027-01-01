# tools/repack

The scripts of the WoW Forever + Bots package (install, play, update, host, uninstall, backup, bug report) and the packager that builds
the release zips. **This folder is the only copy, and `build-package.ps1` is the only build, for Windows (PowerShell 5.1), Linux and macOS
(PowerShell 7, `pwsh`).** A change made anywhere else (for example in `<TrinityCore>/repack`) reaches no package.

## Rules for the scripts

- Stay **PowerShell 5.1 compatible**: no `??`, `?.`, ternary, `&&`/`||`, `-Parallel`. Use `$IsLinux` (it is `$null` on 5.1, so `if ($IsLinux)` works on both).
- Stay **pure ASCII** (Windows PowerShell 5.1 reads a file without BOM as ANSI; `build-package.ps1` refuses non-ASCII scripts without a BOM).
  Exceptions are files that already carry a BOM or Russian text.
- Use forward slashes in paths: they work on both systems.
- Linux code lives in `if ($IsLinux)` branches or in `platform.ps1` helpers (dot-sourced as `. "$PSScriptRoot/platform.ps1"`). Do not rewrite a
  Windows line unless the new one is equivalent.
- Linux-only build scripts (`build-server.ps1`, `build-database.ps1`, `linux-common.ps1`) stop at once when `$IsLinux` is false.

## Folder map

| File | What it is |
|---|---|
| `Install.cmd` / `Install.sh`, `Play-WoWForever.*`, `WoW-Forever-Bots.*`, `Update-WoWForever.*`, `Uninstall.*`, `Bug-Report.*`, `Check-Config.*`, `Host-For-Others.*` | Player entry points that go to the package's main folder. `.cmd` on Windows, `.sh` on Linux (they call `repack/run-ps.sh <script>.ps1`). `FirstStart.cmd` is Windows only |
| `*.ps1` (install, first-run, extract-data, make-certs, Start/Stop-WoWForever, update, restore-backup, bug-bundle, HostForOthers, Menu, ...) | The scripts the entry points run. One set for both systems |
| game data reuse (`install.ps1 -DataFrom <folder> -Data reuse\|missing\|rebuild`, `extract-data.ps1 -SeedFrom <server/data>`) | Step 4 of the install looks for `server/data` of an earlier install (`-DataFrom`, `$FOREVER_DATA_DIR`, and the install folders next to this one). A complete set (`.extract-complete` plus the start-zone files, same `dataVersion` from `version.json`) is copied (APFS clone / reflink / robocopy) and the extraction skipped; a partial one is copied and only the stages without their files are built (mmaps tile by tile). In a terminal it asks `[Y/n]`; with `-Gui` or no terminal it takes the best candidate unless `-Data rebuild`. Data made for another `dataVersion` is never used. `-Data rebuild` on a finished install deletes its data and extracts again |
| `platform.ps1` | Helpers used by the scripts where Linux and Windows differ (processes, ports, root rights, editor, desktop folder, ...) |
| `run-ps.sh` | Linux: runs a `.ps1` of this folder with the package's own PowerShell 7 (`tools/pwsh`), or the `pwsh` of the system |
| `linux-common.ps1` | Linux only, used by the build scripts: build and cache folders, TrinityCore source lookup, download cache, portable MySQL |
| `build-server.ps1` | Windows, Linux, macOS: clones/updates the server source, applies `patches/`, builds Release (or `-BuildType`) |
| `build-database.ps1` | Linux only: builds `world.sql` and `hotfixes.sql` from source (see below) |
| `Check-ClientBuilds.ps1` | Run by the packager: the client build lists agree and no build of the last published release is dropped (needs network) |
| `build-package.ps1` | The packager: builds the release zip (Windows and Linux) |
| `templates/` | Config templates the scripts copy (`my.ini`, `realm.conf`, `zz-9-local.conf`) |
| `patches/` | TrinityCore source patches the Linux build applies (build host anonymised, auth build number) |
| `bot-bridge/` | The bot bridge: Python programs and guide for AI bot chat |
| `extract_client_data.ps1` | Map/DB2 extraction from the player's own client. This copy works on Linux and Windows (the TrinityCore tree has the Windows-only one in `tools/`) |
| `README-TESTER.md`, `BOT-CHAT*.md`, `JOIN-A-FRIEND.md`, `NOTICE.txt`, `SOURCE.txt`, `RELEASE-NOTES-*.md` | Docs that ship in the package, each covering Windows and Linux |
| `client-builds.txt`, `discord-link.txt`, `release-source.txt`, `wow-forever.ico` | Data files |

## Build a Windows package

Run this folder's script with the server source checkout. As on Linux and macOS, the server is built from that source (`build-server.ps1`)
when it is missing, or always with `-BuildServer`. The build needs Visual Studio 2022 (Desktop development with C++), cmake, git, Boost
(`BOOST_ROOT`), OpenSSL 3 for Win64 and MySQL Server 8 with its development files. `mysql-portable\` and `release\` are in `-Root`
(default: the folder of `-Source`).

```
.\build-package.ps1 -Version 0.1.36 -Source <TrinityCore checkout> [-DbZip <wow-forever-db-*.zip>] [-LauncherExe <path>]
```

The launcher is published from `src/WowForeverLauncher.App` (needs the .NET SDK). Output: `release/<ver>/WoW-Forever-Bots-<ver>.zip`
(+ update, friend and add-on zips, `SHA256SUMS.txt`).

## Build a Linux package

Needs PowerShell 7 (`pwsh`), cmake, gcc 13+ (C++20), boost, openssl, MySQL 8 client library, readline, zlib, bzip2, `patchelf`, `zip`, `curl`,
`7z` or `bsdtar`, `openssl`. About 50 GB of disk while the game data is built. Run the scripts from this folder:

```
pwsh build-server.ps1 [-Jobs N] [-Source <dir>] [-BuildType Release|RelWithDebInfo|Debug]
pwsh build-package.ps1 -Version 0.1.36 -Client 70888 [-WorldDumpZip <Windows package zip>] [-Source <dir>] [-NoLauncher] [-NoArchive] [-StageDir <dir>] [-BuildType Release|RelWithDebInfo|Debug]
pwsh build-database.ps1 [-OutDir D] [-MysqlDir D] [-Worldserver F] [-SourceDir D] [-Force]    # only the dumps; build-package.ps1 calls it
```

1. `build-server.ps1` clones <https://github.com/Karrz1/TrinityCore> branch `forever-bots` (next to the repository, or `TRINITYCORE_DIR`), applies
   `patches/*.patch` and builds Release (servers and extractors) into `<source>/build/bin/Release`. `-BuildType RelWithDebInfo` or `Debug` builds that
   configuration in its own cmake folder, `<source>/build-<type>` (programs in `<source>/build-<type>/bin/<type>`), so Release and the other types each stay
   incremental; the programs keep their debug symbols. `build-package.ps1 -BuildType <type>` runs this build itself when the type has none yet.
2. `build-package.ps1 -Version ... -Client ...` stages the package (server, portable MySQL, PowerShell 7, launcher, scripts, add-ons, SQL), checks it
   leaves no trace of the build machine, and writes the archive `WoW-Forever-Bots-<version>-linux-x64.zip`. `-Client` is the preferred client build.
   `-WorldDumpZip` takes `sql/world.sql` and `sql/hotfixes.sql` from a Windows package instead of building them.

Folders and variables:
- `build/` (git-ignored; `FOREVER_BUILD_DIR` overrides) holds `cache/` (downloads, database dumps, launcher build) and `dist/` (the packages).
- The server source is `TRINITYCORE_DIR`, else a `karrz1-TrinityCore` folder next to the repository or one level above it, else `<repo>/../karrz1-TrinityCore`.

## Build a macOS package

Apple Silicon, native arm64; steps in BUILD.md section 4. `build-server.ps1`, `build-database.ps1` and `build-package.ps1` have `$IsMacOS` branches (`mac-common.ps1`: Homebrew check and the Mach-O bundler; `linux-common.ps1` keeps its name and also holds the shared download and MySQL helpers). The package is `WoW-Forever-Bots-<version>-osx-arm64` with `.sh` and `.command` entry points, `WoW Forever Launcher.app` (built and signed by `tools/mac/`), `server/` (arm64 programs and their dylibs, `@loader_path`, ad-hoc signed), `mysql/` (Oracle's 8.4.11 macOS arm64, port 3307), `tools/pwsh` (PowerShell 7.7.0 osx-arm64), `sql/`, `addons/`, `repack/`.

The runtime scripts test `$IsUnixLike` (defined in `platform.ps1`; false on Windows PowerShell 5.1) for what Linux and macOS share, and `$IsLinux` / `$IsMacOS` only where they differ (`osascript` and `security` instead of `pkexec` and `update-ca-*`, `lsof` instead of `ss` and `/proc`, `open` instead of `xdg-open`). Client folders: the install root, `_forever_` or the `.app` of the Mac client all resolve to the folder with `.build.info` and `Data/`. `uninstall.ps1 -AdminPart` (as root) removes the hosts line and the CA the scripts added.

## Windows and Linux package

| Windows package | Linux package |
|---|---|
| `Install.cmd`, `Play-WoWForever.cmd`, `WoW-Forever-Bots.cmd`, `Update-WoWForever.cmd`, `Uninstall.cmd`, `Bug-Report.cmd`, `Check-Config.cmd`, `Host-For-Others.cmd` | the same names with `.sh` (they call `repack/run-ps.sh <script>.ps1`) |
| `WowForeverLauncher.exe` | `WowForeverLauncher` (Avalonia, self-contained) |
| `repack/*.ps1`, Windows PowerShell 5.1 | the same scripts, run by PowerShell 7 (`tools/pwsh`, bundled); Linux support is `if ($IsLinux)` branches and `platform.ps1` |
| `mysql/` (Windows MySQL 8.4.11, port 3307) | `mysql/` (Linux MySQL 8.4.11 minimal, port 3307, socket in /tmp) |
| `server/*.exe`, `*.dll` | `server/` ELF programs and the `.so` they need (RPATH `$ORIGIN`, only glibc comes from the system) |
| `sql/` (with `world.sql`, `hotfixes.sql`) | the same |
| `tools/openssl` | `tools/pwsh` (PowerShell 7); the scripts use the system `openssl` |
| `repack/Launcher.ps1`, `unblock.ps1`, `FirstStart.cmd` | not in the Linux package (the launcher replaces the first; the others are Windows-only) |

The Linux packager leaves out what only Windows uses (`*.cmd`, `Launcher.ps1`, `unblock.ps1`, `build-package.ps1`, the icon), then adds the binaries,
`addons/`, `sql/`, `mysql/`, `version.json`, a commit-specific `SOURCE.txt` and the manifest `repack/package-files.txt`.

## World and hotfixes dumps

`sql/world.sql` (about 600 MB) and `sql/hotfixes.sql` (about 340 MB) are what the Windows package makes "from a fresh install". On Linux
`build-database.ps1` makes them without the Windows zip: it starts a throw-away MySQL (the package's own), imports the base files of the project's
*Forever database* release (`TDB_full_forever_2026_10_14.7z`, 147 MB, checked against its SHA-256 and downloaded once into `build/cache/`), lets
`worldserver -u` apply every file of `sql/updates` and `sql/custom` of the checkout that is newer than the release, and dumps `world` and `hotfixes`
with `mysqldump`. It takes several minutes and about 6 GB of disk while it runs. The result is kept in `build/cache/db/` with a stamp (hash of the
worldserver, the SQL files, the base files and the script); the packager reuses it until one of them changes. When the branch expects a newer release,
change the release tag, archive name and SHA-256 at the top of `build-database.ps1` (it stops with that hint when the release lacks the files named in
`revision_data.h.in.cmake`). `-Force` rebuilds.

## Source patches

`patches/0002-*.patch` makes `-DEMBED_BUILD_PATHS=0` also leave out the operating system and kernel of the build machine (see below).
`patches/0003-*.patch` sets the auth build number. The earlier patch that restored the hired bots files for `forever-bots` at `063c74ab` is gone:
since `0da7e584` the branch builds without them. The package ships these patches in `repack/source-patches` (GPL source offer, see `SOURCE.txt`).

## Build notes

- The project sets its RUNPATH to the build folder only. `-Wl,-rpath,$ORIGIN -Wl,--disable-new-dtags` makes an RPATH `$ORIGIN`, which also covers the
  libraries that the bundled libraries load. The packager copies every non-glibc library the programs need next to them.
- The programs need the glibc they are linked against. A build on a current Arch needs glibc 2.43 (`remainderf`, `acosf` ... have a 2.43 symbol version);
  the release is built on Ubuntu 22.04 (glibc 2.35) with `build-package.ps1 -Docker` (it runs `build-server.ps1` first), which also runs `docker/check-glibc.sh` on the package.
- Release build: `worldserver` is about 58 MB stripped (the old RelWithDebInfo build was 2.3 GB).

## No trace of the build machine

The Linux packager refuses to finish when the user name, host name, home folder or build folders occur in any file of the package (the SQL dumps and
MySQL's word list are not searched for the user name: game data and words), and the archive is written with owner 0/0 and the commit time.
What makes the programs anonymous:
- `build-server.ps1`: `-ffile-prefix-map` (sources appear as `src/...`), `-DEMBED_BUILD_PATHS=0` (no source/build folder; the confs set `SourceDirectory`),
  patch `0002` (no OS/kernel of the build host), neutral `CMAKE_INSTALL_PREFIX` and `CONF_DIR`.
- `build-package.ps1`: `patchelf --force-rpath --set-rpath '$ORIGIN'` removes the build folder from the programs' RPATH.
- `Directory.Build.props` (repository root): Release builds have no `.pdb` path and map the repository folder to `/src/`.
