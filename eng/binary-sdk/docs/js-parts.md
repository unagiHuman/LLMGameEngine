# A game made by several agents: `js-three-parts`

```powershell
engine new js-three-parts MyGame C:\games\MyGame
```

The template is a small game (run from the red balls) cut into parts. Each part has one folder, one owner and one test, and knows the
others only through a contract. `engine parts` says in a moment whether a border is broken.

## Who writes what

| Role | Writes |
| --- | --- |
| Designer (one) | `GAME.md`, `src/parts.json`, `contracts/`, `src/look.js`, `src/index.html`, `src/index.js` |
| Maker of a part (one for each) | `src/parts/<part>/` and nothing else |

```text
GAME.md                  what the game is; all parts serve it
src/parts.json           the parts, what each uses and tells, its share of a frame
contracts/<part>.d.ts    what the part offers to others
src/look.js              colours and sizes everybody uses
src/parts/<part>/index.js   the part          fake.js   a simple stand-in for the tests of others
                 test.js    its test          and any files of its own
```

## A part

```js
export function create({scene, camera, renderer, random, events, uses}) {
  const {player} = uses;                                  // as contracts/player.d.ts describes it
  events.on('hit', ({from}) => { ... });                  // news of another part
  return {
    count: 3,                                             // what contracts/<part>.d.ts promises, no less and no more
    update(seconds) { ... events.tell('hit', {from}); },  // `hit` is among "tells" in parts.json
    save() { return data; }, load(data) { ... }, dispose() { ... },   // each may be left out
  };
}
```

- `uses` holds the parts named in `uses` of `parts.json`; they are updated earlier in the frame. News arrive together, after all parts were updated.
- `random()` gives a part its own numbers: others each time the game is played, the same in each `--capture` and `--self-test`. With `Math.random` one
  part's change would move the luck of all others. Move things by the `seconds` of `update`, not by `THREE.Clock` or `performance.now()`: checks run
  faster or slower than the real time.
- A part imports its own files, `src/look.js`, `js/engine/...` and packages. It does not import another part, nor write to `window`.
- Return an object written out (`return {...}`), so that it can be compared with the contract.

## The test of a part

`?part=enemies` runs that part alone, with `fake.js` of what it uses. So work can begin before the others are ready.

```js
export default ({part, uses, events, scene, camera, renderer, check}) => {
  check(part.count === 3, 'three balls at the start');
  check.by(1.8, () => hits > 0, 'a ball reaches the player');   // within 1.8 seconds
  return {update(seconds, time) { ... }};                       // may be left out
};
```

```powershell
engine parts                          # the borders of the whole game
engine parts enemies -Base main       # and that nothing but src/parts/enemies was changed since main
engine dev -Part enemies              # that part alone in a window; engine dev update -Part hud: another one
engine build -OutputDirectory C:\o\MyGame
C:\o\MyGame\MyGame.exe --self-test --query "?part=enemies"            # PARTS_TESTED enemies checks=4 wrong=0
C:\o\MyGame\MyGame.exe --capture enemies.png --query "?part=enemies"  # look at it
engine check                          # the whole game
```

A test ends after 1.9 seconds; a longer one says `export const seconds = 5;` and needs `--frames 310`.

## Changing a contract

Only the designer does it, in three steps, so that nobody stands still: add the new member, let the parts move to it, take the old one away.
A maker who lacks something asks for it, with the reason, and does not reach around the contract.

## Several copies of the game on one PC

Give each agent its own clone or git worktree at the same depth: `C:\games\MyGame-a`, `C:\games\MyGame-b`. Each has its own window, products
(`.build\<folder>` beside it) and development saves. The depth counts because the game finds the SDK by a relative path. Run GPU work (`--capture`, `--self-test`, `--stats`) one at a time.

What `engine parts` cannot see: two parts that change the same thing of the scene (its fog, the camera), a number of the contract that means
something else, and whether the game is any good. Run the whole game after each merge, and play it.
