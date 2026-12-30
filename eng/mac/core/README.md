# js-three / Apple Silicon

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
