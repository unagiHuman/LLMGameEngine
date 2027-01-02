# js-three / Apple Silicon

**First read [AGENTS.md](AGENTS.md):** TypeScript and three.js for everything, fast from the start, C# only as the last resort.

Run `engine dev` here. Edit src/index.js (box colour 0xe2703a) or src/index.html and save.
Use `engine dev status`, `engine dev iterate -Capture shot.png` and `engine dev stop`.
Fix syntax errors and save again. The window continues drawing the last good page.
Use `engine dev update` to rebuild and restart. Keep this folder in place and retain
its pinned SDK and locks. Only the JS and HTML game sources are intended for editing.
The development saves are in .cache/js-dev-storage.

Run `engine modules list` to see the available features. Run `engine add ocean` in this folder.
Keep the matching addons ZIP in the installer folder or its parent, or pass `--source <folder-or-zip>`.
To see waves, import `{Ocean}` from `'engine/ocean'`, replace `scene.add(ground);` with
`const sea = new Ocean(); scene.add(sea);` and call `sea.update(time / 1000);` before rendering.
Run `engine dev update` after changing the selection. Remove the import and uses before
`engine remove ocean`. The downloaded files remain available to other games.
Keep both engine.modules.json and engine.modules.lock.json. Run `engine restore --locked`
to restore that selection on the matching SDK. `engine add physics` enables `engine/physics`
and `cannon-es` through SoftStep.

## Local Mac product

Install Xcode Command Line Tools (`xcode-select --install`). Keep macos-arm64-<id>.zip in the installer
folder or its parent. `engine release` installs it on first use. For another location use
`engine release --source <folder-or-zip>` or `engine add macos-arm64 --source <folder-or-zip>`.
`engine list` and `engine doctor` report availability. `engine remove macos-arm64` removes the tools
for all games on this SDK version. The next release can install them again.

Run `engine release [-Project folder] [-Deliver deliverables] [-Include src/path]`.
Deliver is relative to the game. Use -Include for an otherwise excluded runtime file.
Keep keys, credentials, machine paths and authoring files out of src. Check third-party licenses.
A signed local app runs --self-test and one 10 second --stats window before replacing
deliverables/product/<name>.app, delivery.json, summary.txt and stats.json.
Move the entire .app. Only ad hoc signing is supported. This is for local use.

Optional macos.json in the game directory (omit icon to use the system default)

```json
{"name":"Lake","bundleId":"local.example.lake","version":"1.0.0","minimumOS":"15.0","icon":"Lake.icns"}
```

Place the ICNS next to macos.json. Use a minimum of 15.0 or later. Defaults are the project name,
local.llmgameengine.<lowercase-project-name> (underscores become hyphens), 1.0.0 and 15.0.
Choose a unique bundle ID and keep it across updates. Play saves and pipeline caches use
LocalApplicationData/LLMGameEngine/Games/<bundleId>. Captures, self-tests and stats use no saves by default.
The app's Contents/Resources/THIRD-PARTY-NOTICES.txt lists its licenses.

## Plugins in C# or C

A heavy loop of a game can be a folder `plugins/<name>` with plugin.json and .cs or .c files. Build, dev, check and both
releases take it in, and `engine check` compares it with its TypeScript version. How to write one: "How C# is used" in the
game's AGENTS.md. C needs Xcode's compiler; C# needs nothing more for the Mac app, and the ios-arm64 add-on for the iPhone.

## iPhone app

For your own iPhone. App Store, TestFlight and sharing the app with others are outside this command.
You need Xcode from the App Store (opened once and selected), an iPhone with iOS 16 or later in
Developer Mode, and ios-arm64-<id>.zip in the installer folder or its parent (or `--source`).
No other .NET, no Node.js and no engine source.

Once: in Xcode sign in (Settings > Accounts), make an empty iPhone app project with this game's bundle ID,
choose your team with automatic signing and run it on the iPhone. That leaves the certificate and the
development profile this command uses. It never creates, renews or changes them.

```sh
engine release -Target ios-arm64 -CheckOnly
engine release -Target ios-arm64
engine release -Target ios-arm64 -Run
```

The first plays every scene on this Mac and needs no signature. The second also makes
deliverables/ios-arm64/product/<name>.app. Look at the pictures in deliverables/ios-arm64/pictures.
The next release replaces that folder: do not keep files of your own in it.
Only -Run installs it on the iPhone, starts it and waits for its first 120 frames.
Use -Device with several iPhones and -Team with several teams.

The page runs on the iPhone's own JavaScriptCore with shaders translated on this Mac, so every material has to be
seen here first. Name each scene that the plain start does not reach in ios.json, next to the game's project file:

```json
{"name":"Lake","bundleId":"local.example.lake","version":"1.0.0","build":"1","icon":"icon.png","orientation":"landscape",
 "scenes":[{"name":"start","frames":600,"checkFrames":1800},
           {"name":"boss","query":"?scene=boss","frames":1200,"checkFrames":2400,"ready":"boss-ready"}]}
```

Every field is optional. ready is a text the page prints with console.log once the scene is on screen. A scene can
have an input file (`"input":"inputs/boss.json"`, the format of --input-replay) instead of a query.
A material that shows up only in the second, longer run stops the release with JS_SHADER_MISSING before anything is signed.
Scenes nobody named cannot be checked. icon is a square PNG. orientation is landscape, portrait or any.
Keep the bundle ID across updates: the saves on the iPhone belong to it.
A page can open the licenses with `window.showLicenses?.()`. Put notices of your own assets in THIRD-PARTY-NOTICES.txt here.
If the game sends data anywhere, describe it in a PrivacyInfo.xcprivacy here.

The physics module, compute, offload and npm packages are not available on iPhone (JS_BUNDLE_RESOLVE names a
package the page imports: copy its code into src instead, if its license allows). The app contains your developer certificate
and profile: keep it to yourself. The summary names the day the signature ends. Release and -Run again after it.
