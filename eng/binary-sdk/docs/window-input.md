# Scripted window input

Use the pinned SDK launcher:

~~~powershell
& "$sdk/run-game.ps1" -Project <game> -Script <input.json> -Frames 12
~~~

This Windows mode sends real Win32 keyboard/pointer messages to the one visible window owned by the launched process. The launcher detects it, waits up to 30 seconds, focuses it, and supervises normal exit. It is separate from synthetic frame-based -Smoke/-Keys. Input times are milliseconds after window readiness. After the final input reaches the adapter, the host runs exactly -Frames further event-pump frames before inspection and close; these are not simulation ticks. The remaining process has a 120-second deadline. An early exit, missing state receipt or nonzero exit fails.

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
