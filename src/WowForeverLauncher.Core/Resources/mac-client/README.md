# Native Mac client

Everything here comes from Revod's work on the Mac game and is published under this repository's licence (GPL-2.0-or-later) with Revod's permission:
- `forever-construction.c` and `arm64-construction-hook.h`: the hook that gives the game the server's key. The launcher compiles it on the player's Mac.
- `forever-trust.c`: the source of `forever-trust.dylib`. It lets the game see one server's certificate authority, and only when macOS itself already
  trusts that server's certificate. It never changes the result of a check.

## Build forever-trust.dylib
On a Mac (Apple Silicon) with the Xcode Command Line Tools:

```
python3 tools/mac/build-trust.py --output-dir /tmp/trust
```

This makes `local-ca.h` from two certificates, compiles the library with it and signs it. The two in `tools/mac/trust-certs` are the ones in the
official download (public certificates, no keys). For another server give its own: `--root ca.pem --leaf server.pem`. The name in the certificate has
to be `trinity.actual.battle.net`, which is fixed in the source.

To use the new library:

1. Copy `forever-trust.dylib` into this folder. It is git-ignored.
2. Put the two values the script prints, `TrustBridgeSha256` and `TrustLeafNotAfter`, in every build in `Client/Mac/MacClientProfile.cs`, and the
   SHA-256 in `MacClientWorkspaceTests.cs` too. The launcher refuses a library with another checksum. A new build always has another one.
3. Start the game with it once on a real Mac.

## Not in this repository
- `forever-trust.dylib`: build it as above.
- `hook-template.json`: a few bytes of the game's own program, used to find the right place in it. They belong to Blizzard.

Without them everything builds and works except preparing the native Mac game; the launcher then says which file is missing, and the tests
that need them are skipped. `tools/mac/build-app.sh` stops, unless you set `ALLOW_NO_MAC_CLIENT=1`. The files are git-ignored, so a local copy in
this folder is used and never committed.
