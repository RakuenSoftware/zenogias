<!-- SPDX-License-Identifier: AGPL-3.0-only -->
# Desktop distribution

Zenogias includes the compiled wol-engine dependency in Git at `addons/wol_engine`. This is an ordinary vendored
directory, not a submodule. A fresh clone contains the managed DLLs, native libraries, matching Godot API DLLs and
runtime resources for all three desktop targets. CI does not download anything from private wol-engine and needs no
engine access token.

`WolEngine.dll` contains managed .NET code. Native GDExtensions are `.so` on Linux, `.dll` on Windows, and a universal
Intel/Apple Silicon `.dylib` on macOS. The managed and API assemblies in `platforms/<target>` retain the upstream platform
builds. Shared resources and native libraries keep stable Godot addon paths. C# resource files are empty stubs; C# and
C++ implementation sources are absent. Managed assemblies remain inspectable and decompilable.

## Provenance

`addons/wol_engine/VENDOR.json` records the upstream release URL, the engine commit, the original SDK asset names and
checksums, and the hash of every vendored file. Each platform also retains its original `RUNTIME.json` from the SDK.
Managed and native binary bytes are copied unchanged. Vendored text file line endings are normalized to LF, and C#
resource stubs contain one newline.

The release build takes the engine SDK archive from the public
[RakuenSoftware/wol-engine-release](https://github.com/RakuenSoftware/wol-engine-release) repository. The engine's own CI
compiled and qualified each SDK from the exact private engine tag, and a separate job independently audited all three
SDKs before publication. Each archive and every member file has a verified SHA-256 record. The game vendors the
downloaded release assets; its CI never fetches or builds private engine source.

## Building a player

```sh
python3 packaging/release.py linux-x64 --version v0.1.0-preview.main.1
```

Each target is built on its native host: `linux-x64` on Linux, `windows-x64` on Windows, `macos-universal` on macOS.
The tool takes the SDK archive for that target, stages the project from a whitelist, exports with the qualified editor,
audits the result and writes `dist/ProjectZenogias-<version>-<target>.zip` with its `.sha256`.

The build is strict about its inputs:

- it runs on the target's native host, and refuses to build a target elsewhere;
- the official Godot editor and export templates are verified against the release's SHA-512 sums;
- an archive whose entries would escape the destination is refused;
- the exported player is launched once with no disc installed, and must report that it is self-contained and carries
  no game data.

## What the package contains

The player, the vendored engine, the self-contained Godot and .NET runtimes, the licences that apply to them, and a
`BUILD.json` recording the version, the engine commit, the source revision and the native library hashes.

**No retail game data.** The discs belong to their owner: the released dialogue, the extracted script corpus, the
images, the music and the movies are not in the package and are not in this repository. The player needs the owner's own
US Xenogears discs; the first launch verifies and installs them locally.

## CI

`.github/workflows/desktop.yml` builds each target on its own runner, uploads the archives and their checksums, and
publishes them as a preview release on a push to `main` or a `v*` tag. The `release_tools` job runs the preflight
checks in `tests/release/` on every host before anything is exported; the `player` job waits for them.
