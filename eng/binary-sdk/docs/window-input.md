# Scripted window input

## Product input replay
<!-- Search terms: input replay; product input test; replay keyboard mouse; InspectState; game inspect; test input without focus; run-game input; native input test -->

For a Windows `game-skeleton` or `game-three` product, use `--input-replay` on the built executable. The product sends the input through its own action map and presentation callbacks in a hidden window. Use this path for input tests and avoid synthesizing OS keyboard or mouse input.

~~~powershell
& "$product/MyGame.exe" --input-replay './input.json' --out './end.png' --state-out './end.json'
~~~

Write a version 1 JSON file. `ticks` is the total number of 1/64-second simulation steps. Events are sorted by `tick` from 0 through `ticks - 1`; events on the same tick run in file order. Each event runs before the corresponding step. The product captures the frame after the last step.

~~~json
{"version":1,"ticks":32,"events":[
  {"tick":0,"type":"keyDown","code":"KeyW"},
  {"tick":12,"type":"keyUp","code":"KeyW"},
  {"tick":14,"type":"keyDown","code":"Digit2"},
  {"tick":15,"type":"keyUp","code":"Digit2"},
  {"tick":18,"type":"pointerDown","button":"left","x":300,"y":240},
  {"tick":22,"type":"pointerMove","x":410,"y":270},
  {"tick":26,"type":"pointerUp","button":"left","x":410,"y":270}
]}
~~~

Use physical codes such as `KeyW`, `Digit2`, `ArrowUp` and `Space`. `key` optionally supplies the layout-dependent value. Letters default to lowercase and digits to their digit character. A repeated `keyDown` for a held code sets `repeat`. Pointer coordinates are signed client pixels. Down and up accept `left`, `right` or `middle` (default `left`). A `wheel` event takes integer `steps`, positive for downward scrolling. An empty `events` array gives a baseline with the same duration. Limits are 1 MiB, 4,096 events and 38,400 ticks.

For fingers, add `"finger"` (0 to 9, without `button`) to `pointerDown`, `pointerMove`, `pointerUp` or `pointerCancel`: `{"tick":3,"type":"pointerDown","finger":1,"x":300,"y":240}`.

Choose new `.png` or `.ppm` and `.json` paths. The state file includes the executed tick and event counts, output dimensions, window focus and the JSON from `GameRules.Inspect`. Include important gameplay state in `Inspect` so the test can compare it. Choose the same `--width` and `--height` for a baseline and a replay. To test camera switching, bind the digit in the game and omit a fixed `--view`.

## Legacy scripted launcher

Existing custom `GameWindow` hosts can use the original pinned SDK launcher contract:

~~~powershell
& "$sdk/run-game.ps1" -Project <game> -Script <input.json> -Frames 12
~~~

This legacy Windows mode requires a visible, focused window. Input times are milliseconds after window readiness. After the final input reaches the adapter, the host runs exactly `-Frames` further event-pump frames before inspection and close. The remaining process has a 120-second deadline. An early exit, missing state receipt or nonzero exit fails.

The game registers its owner-thread state projection once:

~~~csharp
window.InspectState = game.Inspect; // same accepted state used by Step and rendering
~~~

Inspect returns a JSON object of at most 65536 characters. The scene-window template registers WindowGameLogic.Inspect. Other GameWindow hosts register their own game method. Legacy/non-GameWindow hosts do not implement this contract and cannot produce a successful receipt.

The input file is schemaVersion 1 and 1..512 events, sorted by integer atMs in 0..60000:

~~~json
{"schemaVersion":1,"events":[
  {"atMs":0,"kind":"key","key":"space","down":true},
  {"atMs":80,"kind":"key","key":"space","down":false},
  {"atMs":100,"kind":"pointerMove","x":40,"y":40},
  {"atMs":120,"kind":"pointerDown","button":"left","x":40,"y":40},
  {"atMs":140,"kind":"pointerUp","button":"left","x":40,"y":40}
]}
~~~

Keys use a..z, 0..9, space/enter/escape/left/up/right/down/shift/control/alt/tab. Key down remains held until a matching key up or window disposal. Pointer coordinates are client pixels in 0..32767; buttons are left/right/middle. Author operations for your own game; this generic format contains no evaluation sequence.

The .run.json receipt records window detection time, each requested/sent time and UTC timestamp, and inspection.frames/atUtc/inspect. The sibling .inspect.json is produced by the live owner thread. Normal child disposal and exit zero remain required. -ProductDirectory still validates the source fingerprint, SDK binding and product bytes.
