# Native Mac client

The hook for the native Mac game is here as source: `forever-construction.c` and `arm64-construction-hook.h`. It comes from Revod's work on the
Mac game and is published under this repository's licence with Revod's permission. The launcher compiles it on the player's Mac.

## Two missing files
- `forever-trust.dylib`: a small compiled library, also by Revod. We only have the finished file and not its source, and the licence asks for
  the source, so it is not here.
- `hook-template.json`: a few bytes of the game's own program, used to find the right place in it. They belong to Blizzard.

Without them everything builds and works except preparing the native Mac game; the launcher then says which file is missing, and the tests
that need them are skipped. `tools/mac/build-app.sh` stops, unless you set `ALLOW_NO_MAC_CLIENT=1`. The files are git-ignored, so a local copy in
this folder is used and never committed.

## Place for the library's source
The source of `forever-trust.dylib` belongs in this folder as `forever-trust.c`, with Revod's name and the licence line at the top as in the other
two files. Whoever adds it also has to:

1. Say in this file how the library is built from it.
2. Put the SHA-256 of the newly built library in `TrustBridgeSha256` of every build in `Client/Mac/MacClientProfile.cs` and in
   `MacClientWorkspaceTests.cs`. The launcher refuses a library with another checksum.
3. Start the game with it once on a real Mac.
