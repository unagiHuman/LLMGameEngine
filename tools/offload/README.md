# offload: TypeScript methods of a JS game as C# on the Fast ECS (J18)

A JS game's TypeScript stays as it is and still runs unchanged in a browser. During development, `dev-game offload`
converts chosen methods once into C# kept in the game (`offload/*.g.cs`); the engine's page then calls the C#, which
runs the method's loops in parallel on the Fast ECS worker threads, on the page's own typed arrays (no copies).

```
dev-game.ps1 offload scan  -Project game                         # heavy methods, convertible or why not
dev-game.ps1 offload add   ts/school.ts:School.step -Project game # convert, build, match check, turn on
dev-game.ps1 offload check -Project game [-Verify]                # still matches the TypeScript?
dev-game.ps1 offload remove ts/school.ts:School.step -Project game
```

`scan` wraps every method of the page's classes with a timer: a method called millions of times a frame (a small helper
such as `ShadeGrid.key`) carries the timer's own cost, which also shows in its callers' inclusive time. Compare the
methods with `--offload-profile on` after `add` (loop wall and work time).

Builds never convert. When a converted file changes (its compiled `src/*.js`), the game prints
`JS_OFFLOAD_STALE <file>:<Class>.<method>` and that method runs as JavaScript until `offload add` converts it again.
A development session checks again on every reload after a save; `dev-game iterate` and `status` print the line too.
`offload/offload.json` records each method, the hashes it was made from and the match check's result; only methods
whose check passed (`"state": "on"`) run as C#.

## Numbers: the JavaScript rules, not the ECS float32 rules

The C# computes what the JavaScript computes: numbers are `double`, a store into a `Float32Array` rounds to float32,
`Math.imul`, the bit operators (ToInt32), `%` (the sign of the dividend), `Math.floor`, `Math.round` and `Math.min/max`
(NaN) behave as in JS, and reading a typed array outside its length gives NaN (undefined). The ECS fast path's rule
(float32 arithmetic, the same bits on every machine) does not apply here: transcendental functions (`Math.sin`, `exp`,
`pow`) are .NET's and can differ from V8's in the last bit. Within one machine the result is the same for every thread
count (fixed chunk size, sums added up in chunk order). Whether the C# matches the JavaScript is checked call by call
from the same state (`offload add`, `offload check -Verify`): every typed array, number and vector of `this` and of the
object arguments, tolerance absolute or relative 1e-6 (the larger).

## What converts

- Loops of the method. A loop whose iterations each write only their own elements runs in parallel chunks: writes at the
  loop counter, at an induction variable's slots (`o += 12`, `inst[o + k]` with `0 <= k < 12`), or through an
  `Int32Array` of indices (`ax[sid[k]]`, checked at run time to be a permutation; else the chunks run in order on one
  thread). Sums of the method's locals (`cx += px[i]`) are added up per chunk, then in chunk order. Typed arrays that are
  one buffer under two names make the loop run on one thread. Other loops (`acc[key] += ...`, `start[c + 1] = start[c]
  + cnt[c]`) run in C# on the JS thread.
- Inside loops: numbers, typed arrays of `this`, of parameters and of modules, number properties of objects (read once
  before the loop), arrays of numbers or of number-only objects (`ROCKS[r].x`), the game's pure functions (converted
  too), `Math`, constants, labeled `break` / `continue`.
- Outside loops: methods of `this` that have loops are inlined; other calls (`this.updateGuide(t)`, three.js objects:
  `this.centroid.set(...)`) are made in JavaScript on the JS thread, and number properties are written back.

## What is refused (the method stays JavaScript; scan and add print the reason with file:line)

Closures and function values, strings, `new` (allocation), array and object literals, growing or shrinking arrays,
exceptions (`throw`, `try`), `async` / `await`, `Math.random`, `switch`, JavaScript calls or property writes inside a
loop, typed array fields that are not `readonly`, module-level `let`, recursion, methods without a loop (nothing to
gain).
