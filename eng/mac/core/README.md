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
