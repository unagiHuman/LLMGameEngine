Input files for `scenes.json`: what a player presses, by frame (60 a second). The format is that of `--input-replay`:

```json
{"version":1,"events":[{"frame":30,"type":"keyDown","code":"KeyW","key":"w"},{"frame":200,"type":"keyUp","code":"KeyW","key":"w"}]}
```

A scene that plays to the end: `{"name":"finish","input":"play/finish.json","frames":3600,"expect":"GAME_CLEAR"}`.
`expect` is a text the page has to print with `console.log`. `query` (`"?place=cave"`) opens the page at a place, `shots` (`[60, 600]`) takes more pictures on the way.
`film` (`120`) also keeps twelve small pictures spread over the last 120 frames, in `<name>-film`: how things move.
