# js-colyseus: a small shooter with an npm package

Everybody shoots at everybody in one arena, with [Colyseus](https://colyseus.io) from npm. The server moves the players and judges each
shot by what the shooter saw; the own player answers at once. It also shows how a js-three game uses npm packages: `npm install`, then
`import {Client} from '@colyseus/sdk'`.

```powershell
& "$sdk/new-game.ps1" -Template js-three -Name Arena -OutputDirectory C:\games\Arena
Copy-Item "$sdk/examples/js-colyseus/*" C:\games\Arena -Recurse -Force
cd C:\games\Arena
npm install --ignore-scripts                          # Colyseus, from npm (Node 22 or later)
node server.mjs                                       # the server; leave it open
& "$sdk/dev-game.ps1" start -Project C:\games\Arena  # in another window; ?bot plays by itself
```

The game carries only the files its page imports; the server's packages stay in the game's folder. `publish-js-web.ps1` makes the browser build
as for every game. `node server.mjs 2567 0.0.0.0` lets other computers in (the firewall asks); on the internet the game has to use `wss:`, so put the
server behind something that speaks https, and start the page with `?server=wss://...`.

For playing together without judging on a server, `examples/js-online` needs nothing installed.
