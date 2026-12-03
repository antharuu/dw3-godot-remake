# DW3 Remake

An unofficial, from-scratch reimplementation of **Digimon World 2003** (PS1) in Godot 4 and C#.
The original rules are the reference; modern comforts (16:9, 60 FPS, gamepad, debug views) are opt-in improvements.

> **No game content is included.** You must supply your own disc image. The game files are read locally and
> converted into a private data pack on your machine. Nothing proprietary is ever committed or distributed.

## License

Source-available under the [PolyForm Noncommercial License 1.0.0](LICENSE.md): free for any non-commercial use,
modification and redistribution, as long as the `Required Notice` credit is kept. Commercial use is not permitted.
Third parties: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

Digimon is a trademark of its respective owners. This is a non-commercial fan project, not affiliated with or
endorsed by Bandai Namco.

## Status

| Area | State |
|---|---|
| Exploration: Asuka City, 235 field stages, warps, climbing, cliff drops | Playable |
| Dialogue (French text, original PSX speech bubble) | Playable |
| Combat (1v1, six commands, enemy AI, rewards) | In progress |
| Save, quests, shops, cutscenes, audio | Not started, help wanted |

The combat loop is playable for development, but combat fidelity is still under active verification. Model pivot and scene-composition work, plus production framebuffer comparisons, remain pending. No 1:1 combat claim is made.

See [docs/ROADMAP.md](docs/ROADMAP.md).

## Quick start

Requirements: Godot 4.7.2 .NET, .NET 10 SDK, Git, your own **Digimon World 2003 (Europe)** BIN/CUE disc image.

```sh
git clone https://github.com/antharuu/dw3-remake.git
cd dw3-remake
dotnet build Dw3.sln
godot --path src/Dw3.Game
```

On first launch the game asks for your disc and runs the extractor (a few minutes).
The extracted data is stored in your user data folder and the disc is never needed again.

On Linux, `./run.sh` builds the game and extractor from the same checkout before launch.
On Windows, install a .NET 10.0.1xx SDK at least 10.0.113 (the `global.json` policy
accepts later patches in that feature band) and Godot 4.7.2 .NET, then in Command Prompt:

```bat
set "DW3_GODOT_BIN=C:\path to Godot\Godot.exe"
run-windows.cmd
```

Alternatively add `godot.exe` to PATH and omit the variable. If the compatible SDK is in
an alternate installation, set `DW3_DOTNET_SDK_ROOT` to its root directory. The launcher
uses the existing .NET 10-or-newer `dotnet` host from PATH (older hosts do not support
`sdk.paths`) and a temporary SDK selection file, without changing
this checkout's `global.json` or PATH. This option uses Windows PowerShell with a
process-only execution-policy override; organization policy may still prevent it. If temporary
SDK cleanup fails, `SDK_CLEANUP_FAILED` names the remaining directory: build failures retain
their code, while a cleanup failure after successful builds returns 2 and prevents launch.
An interrupted process may leave a `dw3-sdk-*` directory in the temporary directory.
For the extractor runtime, also set `DOTNET_ROOT` and `DOTNET_ROOT_X64` to that SDK root if needed.
The launcher builds both
projects in Debug, accepts Godot arguments after its name,
returns 2 if `dotnet` or Godot cannot be found, and propagates build and Godot exit codes.
If `dotnet` exists but no usable .NET 10 SDK is installed, the build reports the
error and its exit code is propagated instead of normalized to 2.
`DW3_DATA_DIR` optionally selects a private pack location; `DW3_EXTRACTOR` optionally
selects a compatible extractor. Without that override the Debug extractor from this
checkout is used. `DW3_TEST_DISC` bypasses disc selection for automated diagnostics;
leave it unset for normal use. For example: `run-windows.cmd --headless --quit`.

To run the Windows launcher contract tests on Windows (.NET SDK required):

```bat
dotnet test tests\Dw3.Game.Tests\Dw3.Game.Tests.csproj --filter FullyQualifiedName~WindowsLauncherTests
```

The tests use fake executables and temporary directories, not the installed Godot or a disc.
The launcher does not itself extract or overwrite data. Extraction uses staging and
publishes a validated pack; keep any earlier partial data separately if you need it.
On systems with several .NET installations, set `DOTNET_ROOT` (and on Windows x64,
`DOTNET_ROOT_X64`) to the SDK directory so the extractor finds the correct runtime.
An overridden `DW3_EXTRACTOR` must report the same pack
schema as the runtime or extraction is refused before reading the disc. On Windows, the
schema-check process tree is placed in a dedicated job; cleanup terminates that job and
waits for it to empty, including after a timeout. Cleanup failures are reported. The actual
extraction uses a separate process. On other platforms, schema output and waiting are bounded,
but an already-orphaned descendant cannot be reliably terminated by the direct process-tree
cleanup. If your checkout
is behind, inspect `git status --short`, then use `git pull --ff-only` only if it can
update without overwriting your work. Git stops on conflicting untracked files. Preserve
those files rather than deleting them, then run the appropriate launcher from the updated checkout.

Controls and debug keys: [docs/CONTROLS.md](docs/CONTROLS.md). **F3** shows collisions and warps.
Development, tests, probes, and F3 details: [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md).

## How it works

```
your disc -> Dw3.Extractor (separate process)
               validates the edition, decodes the disc formats (Dw3.Disc, Dw3.Formats)
            -> game data in your user data dir: dw3.sqlite + images/*.png
            -> the game (Dw3.Game, Godot) reads only that data, never the disc
```

Architecture overview: [docs/OVERVIEW.md](docs/OVERVIEW.md).
Format notes: [docs/formats/README.md](docs/formats/README.md).

## Contributing

Reverse engineers, C# and Godot developers, testers with a disc, translators: all welcome.
Start with [CONTRIBUTING.md](CONTRIBUTING.md) and the
[good first issues](https://github.com/antharuu/dw3-remake/labels/good%20first%20issue).

For a full picture of what is done and what is next, see the
[Roadmap](https://github.com/antharuu/dw3-remake/issues/19).
New contributors: the [Start here](https://github.com/antharuu/dw3-remake/discussions/20)
discussion post has setup tips and research notes.

## Credits and legal

Thanks to the Digimon World 2003 reverse-engineering community for format research.
The project does not use or require any decompilation: everything comes from your disc.
