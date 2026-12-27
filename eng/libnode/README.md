# The engine's libnode (J27)

On Windows the JS backend loads the engine's own `libnode.dll`, package `Engine.LibNode.win-x64` (version and source in
`libnode.json`). macOS still uses `Microsoft.JavaScript.LibNode.osx-arm64`.

## Why

`Microsoft.JavaScript.LibNode.win-x64` 26.3.27 is built without V8 pointer compression. Chrome has it on. With it on, the
same three.js page ran about 12k objects at 60 fps instead of about 11k (scene A), and scene C (10k) went from 40 to
33 ms, next to Chrome's 32 ms. Measurements: `artifacts/js-v8-speed/libnode-pc/report.md` (not in git).

## What differs from Microsoft's package

The source is the same (microsoft/v8-jsi at `libnode.json`'s commit, Node.js 26.15.0 with the `node_embedding_*` API
that node-api-dotnet calls). The build:

- `--experimental-enable-pointer-compression`: multi-cage pointer compression without the V8 sandbox (the sandbox would
  stop external ArrayBuffers, which the WebGL layer uses). The V8 heap is limited to 4 GiB, as in Chrome.
- `--v8-disable-temporal-support`: no `Temporal` (it needs Rust to build).
- `openssl-no-asm`: OpenSSL without assembly (no NASM needed). Only Node's crypto uses it.
- The stela manifest (resource `STELA 1`, the embedding API description that `stela show/verify/check` read) is not
  embedded: its extractor needs libclang 22 and Visual Studio 2022 has clang 19. `stela-skip.cjs` writes an empty one.
- Not signed.

## Where the package is

- Source builds: `.tools/libnode-feed/` (not in git; `NuGet.Config` maps `Engine.LibNode.*` there). Without it, restoring
  `src/Engine.Js` stops with `ENGINE_LIBNODE_FEED`. `engine.ps1 sdk setup` (or `eng/libnode/fetch-libnode.ps1` alone) downloads it
  from the release `libnode-<version>` of this repository and keeps it only when its SHA-512 is the one in `libnode.json`.
- The binary SDK carries it in `packages/` (from the lock entries, like the other packages), so JS games do not download
  libnode.
- Keep a copy of the package outside the repository: the lock files need these exact bytes. The release is made once per
  version, from the PC that built it:
  `gh release create libnode-26.15.0-pc.1 --prerelease --title "libnode 26.15.0-pc.1 (build part, not the SDK)" --notes "Used by eng/engine.ps1 sdk setup." .tools/libnode-feed/engine.libnode.win-x64.26.15.0-pc.1.nupkg`

The lock files pin the package's SHA-512 (`libnode.json` `nupkg_sha512`). Packing the same DLL again gives the same bytes;
a new build of the DLL does not, so a rebuild needs the lock files updated.

## Building it

Needs Visual Studio 2022 with C++ and the ClangCL toolset (`Microsoft.VisualStudio.Component.VC.Llvm.Clang` and
`.ClangToolset`), Python 3 and Node.js on PATH; about 2.5 hours and 13 GB of disk.

1. Get the source: the archive in `libnode.json` (`source.archive`), unpacked (it includes `deps/nodejs`).
2. `pwsh -NoProfile -File eng/libnode/build-libnode.ps1 -Source <unpacked folder>`
   (patches the stela step, runs `vcbuild.bat` with the flags in `libnode.json`, packs into `.tools/libnode-feed`).
   `-Dll <libnode.dll>` packs a DLL that is already built.
3. If the SHA-512 it prints differs from `libnode.json`: update `nupkg_sha512` and restore the JS projects once with
   `-p:RestoreLockedMode=false --force-evaluate` (with and without `-p:EngineSdkLibraries=...` for `packages.sdk-js.lock.json`),
   then run the JS checks.
