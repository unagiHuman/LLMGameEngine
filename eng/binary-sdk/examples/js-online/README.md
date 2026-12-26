# js-online: several players in one place

`src/index.js`: everybody gathers nuts on one lawn, written with `js/engine/room.js`. The others move smoothly, each nut goes to one
player, a boar is moved and judged by one of the players (the referee; the next one goes on when they leave), scores and nuts are kept by the room, a lost connection comes back by itself, and without a server the game is played alone.

```powershell
& "$sdk/new-game.ps1" -Template js-three -Name Online -OutputDirectory C:\games\Online
Copy-Item "$sdk/examples/js-online/src/*" C:\games\Online\src -Force
node "$sdk/examples/js-online/server.mjs"             # the server (Node 22 or later, nothing to install); leave it open
& "$sdk/dev-game.ps1" start -Project C:\games\Online  # and the browser build, or a second product, for the second player
```

Copy `server.mjs` and `rooms.mjs` for your own server: `node server.mjs 8787 0.0.0.0` lets other computers in (the firewall asks).
On the internet the game has to use `wss:`: put the server behind something that speaks https. `allow(name, info, request)` decides who may come in.

Each player says where they are, and the server believes it: good for playing together, not proof against cheating.
What each function does: the top of `js/engine/room.js` and `docs/js-backend.md`, "Several players".
