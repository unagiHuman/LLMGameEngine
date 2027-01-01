# Install and uninstall

**Start with `engine-sdk-<id>-windows-x64.zip` alone.** Extract its folder, leave the inner ZIP closed and
run `install.bat`. It runs `install.ps1` in Windows PowerShell 5.1. Already installed? Skip to [Choose packs](#choose-packs).

Alternatively, one line in a Windows terminal gets the newest published SDK and starts the installer:

```powershell
powershell -c "irm https://raw.githubusercontent.com/unagiHuman/LLMGameEngine/main/get.ps1 | iex"
```

`get.ps1` downloads the ZIP and `SHA256SUMS.txt` from the repository's releases, checks the SHA-256 and runs `install.bat`
from a temporary folder. The same line later gets a newer SDK; games keep the one they were made with. To only look, run it
in PowerShell with an option:
`& ([scriptblock]::Create((irm https://raw.githubusercontent.com/unagiHuman/LLMGameEngine/main/get.ps1))) -WhatIf`
(also `-NativeAot`, `-InstallDir D:\EngineSdk`, `-Yes`, `-Id <id>` for one release).

## Choose packs

The main Windows ZIP contains core, three.js r174, the development host and
the JS Web exporter. Download only the extra ZIPs you need, from the release
shown by `engine modules list`. Place them next to install.bat or one folder up,
or use `--source` with a local folder or ZIP. The installer remembers the folder
for this build. After the one-line installer use an explicit path.

| ZIP | Command | Scope |
| --- | --- | --- |
| addons-<id>.zip | `engine modules add ocean` | Installs JS helpers, tools and extra JS templates once. Selects ocean, distort and haze in this game. |
| addons-<id>.zip | `engine modules add addons` | Restores all pack files without changing any game. Required before creating js-ecs, js-ecs-fast or js-three-parts. |
| csharp-<id>.zip | `engine modules add csharp` | C# templates, shader tools, examples and reference docs |
| windows-native-<id>.zip | `engine modules add windows-native` | Windows NativeAOT products |
| android-arm64-<id>.zip | `engine modules add android-arm64` | Debug APK for standard js-three games in releases with the Android target |
| csharp-web-<id>.zip | `engine modules add csharp-web` | Browser profiles and Wasm, after csharp, in releases built with browser support |

Keep both `engine.modules.json` and `engine.modules.lock.json` with the game.
Use `modules add` or `modules remove <id>` to update them together. Removal changes only this game and keeps installed files. To restore a checkout, install the
same core at the pinned location, then run `engine modules restore --locked --source D:\Downloads`
to verify the lock and install its selected packs if needed. A hash failure requires the original files from that release.
No pack is downloaded on save or build. The first restore still needs shaderc
from NuGet or an existing local package cache. Games made by full SDKs and other
templates keep the legacy selection. Do not remove their SDK.

## Build an Android debug APK

**Experimental: no real Android device has run it yet.** Drawing, touch, sound and saves were checked only in
an emulator with a diagnostic build. By default the APK requests no permissions.

Use Windows x64 and a game made with `engine new js-three Lake`. Work inside the game folder.
Look up its release ID and exact ZIP size with `engine modules list`. If Android is absent from that release,
make a new game with a supporting core and move the game's JS and assets into its `src` directory.
Leave the old game and its SDK binding intact. The Android ZIP is independent of windows-native and addons.

```powershell
cd Lake
engine modules list
engine modules add android-arm64 --source D:\Downloads
engine build -Target android-arm64
```

Keep the ZIP closed. The first command to add it installs the files once per SDK and selects the target
for this game. Repeat the add in each game, even when the files are installed. Keep `android.json` and
both module files with the game. Use `engine modules restore --locked --source D:\Downloads` for a
fresh installation of the same release. `engine modules remove android-arm64` deselects the target.
Omit `-Runtime`, `-OutputDirectory` and other Windows build options from the Android command.

In addition to the Windows core prerequisites, set `JAVA_HOME` to a [JDK 21](https://adoptium.net/)
and `ANDROID_HOME` to the [Android SDK](https://developer.android.com/studio#command-tools)
containing `platforms;android-33` and `build-tools;36.0.0`. Put [Node 24](https://nodejs.org/) on PATH.
The command checks local tools. You handle downloads and license terms. A Windows Vulkan GPU runs the
shader tests. The first restore needs access to NuGet for shaderc. The module supplies the ARM64
NativeAOT engine, V8 with full ICU and the Java entry point. No local NDK, Android Studio, Gradle or
.NET Android workload is required.

For human and animal poses, get the matching `addons-<id>.zip` too. Run
`engine modules add pose --source D:\Downloads` in the game before building. This selects
`character` and `animation` as dependencies. Supported rigs use the built-in C# solver when the
page and host marks match. Other rigs use JavaScript. Core-only games need no add-ons.

For an online game, build once to create `android.json`. In that file set **`"internet": true`**
alongside the existing fields, then run `engine build -Target android-arm64` again. Use a JSON
boolean. Omitting the field or setting it to `false` requests no permissions. The build summary
and `inspection.json` show the setting. Check `verified.permissions` for exactly
`["android.permission.INTERNET"]` or `[]`. Install the rebuilt APK for a change to take effect.

The page uses the Windows Node client for fetch, WebSocket, XMLHttpRequest and EventSource.
To use Room, select `engine modules add room --source D:\Downloads` with the matching
add-ons ZIP. Keep the server separate. Use HTTPS and WSS with a valid server certificate.
Opting in also allows unencrypted HTTP and WS through this client, including redirects.
Anyone on the path can read or change that traffic. Use plain URLs only with local test data.
The permission applies to the whole app. It does not restrict hosts or verify reachability.

A build warning about possible network use is advisory. Local reads still work offline.
For an offline request, look for `JS_FETCH_NETWORK` in `adb logcat -s EngineGame`.
Handle rejected fetches, socket construction errors, disconnects and retries after resume.
Shader collection runs the Windows game on the PC even for offline APKs. Use local fixtures
or a test scene so that a build cannot submit real scores or contact production services.

Use the stock launcher, three r174 and portable JS and assets. Keep the spelling and case of every
path exact. Custom C#, other engine add-ons, native npm libraries, dynamic imports with unknown
targets and remote entry scripts are unsupported. Keep code and shaders in the package. Test each reachable scene. The standard
page runs for 120 frames. Add queries in `shader-package.json` next to the project, for example

```json
{"runs":[{"query":"?scene=night","frames":240}]}
```

The build collects all listed routes, then plays each again using only the collected shaders.
Unreached content can still fail on the device. An APK has no shader compiler.

Look for `.build/android-arm64/Lake-debug.apk` and `inspection.json`. Check the application ID,
certificate fingerprint and SHA-256 before installing. The default ID is `dev.llmgame.lake`.
Set label and versions in `android.json`. Keep the project ID, application ID, signing key and
Windows account for updates. Each ID's debug key and Windows-protected password live under
`%LOCALAPPDATA%\LLMGameEngine\Android\keys`. Keep them private and back them up outside the game.
A different key cannot update an installed app. Never uninstall to resolve a mismatch without
backing up saves. Use this debuggable APK only on trusted test devices.

`deviceRun: not-tested` means the APK passed offline inspection. Try it on an ARM64 Android 13+
device with Vulkan 1.3, depth clip control, push descriptors and the engine's other GPU features.
The app reports missing features at startup. A device test is essential. This target has no store
signing or AAB export. For a build error, run `engine explain` followed by its code.

Going Home, switching apps or turning off the screen pauses the game. Returning to the same
running game keeps the scene, JavaScript variables and audio position, even if Android replaced
the display surface. The game receives pointer cancellation and `blur` on pause, then `focus`
on return. Handle `resize` for rotation. Animation frame timestamps and `performance.now()`
exclude the pause. Wall time (`Date.now()`) and timer deadlines can still advance.

Save progress in `localStorage` during play and in the `blur` handler. The engine flushes it
on pause. If Android ends the process, the activity closes or the graphics device is lost,
the next start loads the page again. Read your save on startup. In-memory variables and
`sessionStorage` do not survive a restart.

## Choose when to add Windows native builds

The main ZIP is enough for `engine new js-three MyGame`, `cd MyGame`, `engine dev`, editing and CoreCLR builds.
For `engine release` or `engine build -Runtime NativeAOT`, get `windows-native-<id>.zip` (about 255 MB)
from the **same release**. Keep it zipped. In the game folder run:

```powershell
engine modules list
engine modules add windows-native --source D:\Downloads
engine release
```

You can also give the full path to the ZIP. The launcher checks its length, SHA-256 and unpacked files
before adding anything. A missing part is never downloaded automatically. To install both at once,
place the native ZIP beside install.bat and run `install.bat -NativeAot` (or use `get.ps1 -NativeAot`).
The optional all-in-one package already includes the part. Visual Studio C++ tools are a separate prerequisite.

`engine new` uses the current SDK. In a game folder (or with `-Project <folder>`), `engine sdk`, module commands,
builds and development use that game's pinned installation. If it is gone, reinstall that release in the same
place. Changing current does not migrate a game.

## What install.bat does

1. **This PC.** Checks for Windows x64 and about 4 GB of free space. The install folder must be short: the default
   `C:\EngineSdk` keeps the SDK's deepest file well under Windows' 260-character limit. If long paths are off in Windows
   (the default), it reminds you to keep games in short folders.
2. **Prerequisites.** Before installing anything it says what, where from and how large, and asks first:
   - PowerShell 7.5 or later (the SDK's scripts run in it): `winget install --id Microsoft.PowerShell`. Windows asks for
     administrator approval.
   - .NET SDK 10.0.403 (games build with it; the SDK accepts only this version): Microsoft's `dotnet-install.ps1` puts it
     in `%LOCALAPPDATA%\Microsoft\dotnet`, with no administrator rights. An existing 10.0.403 (`DOTNET_ROOT`, PATH,
     `Program Files\dotnet`) is used instead.
   - Visual Studio C++ tools, only for native (NativeAOT) products and only with `-NativeAot`: Visual Studio 2022 Build
     Tools with the C++ workload, through winget. This needs administrator rights and is 3 to 6 GB. Development, hot
     reload and CoreCLR builds work without it.
3. **Vulkan.** Looks for `vulkan-1.dll` and asks it for GPUs. JS games need Vulkan 1.3. When none is found, update the
   graphics driver from NVIDIA, AMD or Intel.
4. **The SDK.** Checks the package's SHA-256, unpacks it to `C:\EngineSdk\builds\<id>\EngineSdk` and
   `C:\EngineSdk\components\`, and records the result in `C:\EngineSdk\current.json`.
5. **The engine command.** Puts `engine.cmd` in `C:\EngineSdk\bin`. It asks before adding that folder to your user PATH.
6. **Self-test.** Creates a js-three game in a temporary folder, builds it, runs it with `--self-test` (a window opens
   for a moment) and deletes it. Unless native shaderc is cached, the build downloads it from nuget.org (~21 MB).
   The installer skips this test if Vulkan is unavailable or it cannot get shaderc.

Running install.bat again for the same build reports `already installed`, reuses the SDK and refreshes the launcher and ZIP location. Each failure prints `ENGINE_INSTALL_<reason>`
and the next step.

| Option | Effect |
| --- | --- |
| `-WhatIf` | Only checks this PC and lists what would be installed. Downloads, installs and writes nothing. |
| `-InstallDir D:\EngineSdk` | Installs to another folder. Keep it short. |
| `-Yes` | Answers yes to every question, including PATH. |
| `-AddToPath` / `-NoPath` | Adds the engine command to PATH, or doesn't, without asking. |
| `-NativeAot` | Installs the matching native ZIP and offers the Visual Studio C++ tools. |
| `-SelfTest` / `-SkipSelfTest` | Runs the self-test again, or skips it. |
| `-Uninstall` | Removes the SDK (below). |

`engine doctor` repeats the checks later.

## Uninstall

`install.bat -Uninstall`, or `engine uninstall`. This removes `builds`, `components`, `bin`, `logs` and `current.json`
from the install folder, and takes `bin` off your PATH. Prerequisites stay installed, and the installer prints how to
remove them:

- .NET SDK: delete `%LOCALAPPDATA%\Microsoft\dotnet` if the installer put it there, otherwise use Settings > Apps.
- PowerShell 7 and the Build Tools: Settings > Apps, or `winget uninstall`.
- Packages from builds (libnode, shaderc, ...): `%USERPROFILE%\.nuget\packages` (shared with other .NET projects).

Games keep a relative path to the SDK. After an uninstall they no longer build, until an SDK is installed in the same
place again.

## Not signed

The installer and the SDK are not code-signed. A downloaded ZIP carries the "from the internet" mark, so Windows may
warn before install.bat runs: SmartScreen shows "Windows protected your PC" (choose More info > Run anyway), and
Explorer may ask to confirm a file from the internet. To check the download, compare `SHA256SUMS.txt` with
`Get-FileHash <file> -Algorithm SHA256`. The products you build are not signed either; players see the same warning.

## Package contents and exclusions

The package is the published SDK with these differences:

| Item | Availability |
| --- | --- |
| Template `scene-skeletal` and its `CesiumMan.glb` | The model is CC BY 4.0, but its texture carries the Cesium logo. The logo's terms give no rights to use it outside that model, so a game made from the template could not ship it as is. The `animation` case of `examples/threejs-discoverability` uses this model and fails to load it. Skinned animation is still shown by `scene-animation-mixer` and `scene-animation-state` (Fox, CC0 / CC BY 4.0). |
| Browser profiles, Wasm and the SSGI and nature presets | Available with csharp and csharp-web in browser-enabled releases. |
| libnode | In the SDK (`packages/engine.libnode.win-x64.26.15.0-pc.1.nupkg`, the engine's own build). |
| shaderc native | Downloaded from nuget.org by the first JS build, as for a source checkout. |
| DLSS | A separate module under NVIDIA's terms, not in the engine. |

Third-party licenses are in [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md) and under `notices/`. Each product
gets `THIRD-PARTY-NOTICES.txt`, listing only the parts it contains. `<EngineProductNotices>none</EngineProductNotices>`
in the game project leaves the file out, for games that ship their notices some other way.
