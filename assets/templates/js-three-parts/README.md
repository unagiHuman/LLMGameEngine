# js-three-parts

**First read [AGENTS.md](AGENTS.md):** TypeScript and three.js for everything, fast from the start, C# only as the last resort.

For lighting, reflections, worn materials, DOF and shadows, see **Improve the look** at the top of
`docs/js-backend.md` in the SDK named by `sdk-path.txt`.

A three.js game cut into parts, for several agents at the same time. How it works, for the designer and for the makers of parts: the SDK's
`docs/js-parts.md`. What the game is: `GAME.md`.

```powershell
engine parts                       # are the borders between the parts whole?
engine parts enemies -Base main    # and was only this part changed?
engine dev                         # the game in a window; saving under src reloads it
engine check                       # build and self-test of the whole game
```

The maker of a part writes in `src/parts/<part>/` only. Everything else belongs to the designer.
