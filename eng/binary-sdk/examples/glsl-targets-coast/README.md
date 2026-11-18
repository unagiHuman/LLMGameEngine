# GLSL targets coast

A windowed `game-skeleton` example. Copy the rules and both author modules into a new game pinned to an SDK that includes this example.

```powershell
# $sdk is the absolute path of the pinned SDK. Choose a new game directory beside it.
$game = Join-Path (Split-Path $sdk) 'Coast'
& "$sdk/new-game.ps1" -Name Coast -OutputDirectory $game
$example = Join-Path $sdk 'examples/glsl-targets-coast'
Copy-Item -LiteralPath "$example/GameRules.cs" -Destination "$game/GameRules.cs"
Copy-Item -LiteralPath "$example/AuthorShaders" -Destination $game -Recurse

# Start a development session. Use update after editing an author module.
& "$sdk/dev-game.ps1" -Project $game

# Build the same game for release. Add -Runtime NativeAOT for the native product.
& "$sdk/build-game.ps1" -Project $game
```

Run the built game using the executable from the product directory printed by `build-game.ps1`. The view is fixed. The waves change direction at simulation tick 128 and the sun moves at tick 160. The game issues each change once, including when simulation catches up by several ticks between draws.

| Where | What to copy |
| --- | --- |
| [PostModule.ConfigureTargets](AuthorShaders/PostModule.cs.txt) | Declare a 128×64 RGBA32F `DataTexture` with wave sine, cosine and two direction components. Declare a 256×128 `EveryFrame` foam target with `previousFrame`. The pass advects its prior RG, decays it and adds foam in the shallow band. Bake sky into another 256×128 target with `WhenInputsChange` and a `sunDirection` uniform. |
| [MaterialModule](AuthorShaders/MaterialModule.cs.txt) | Bind three fields. The vertex reads wave data with `textureSize` and `texelFetch`; foam B carries the phase used by the vertex. The water fragment samples foam R and the baked sky, and keeps the `opaqueColor` and `opaqueViewDepth` refraction path. The sand fragment uses foam G for a wetness trail. |
| [PostModule.BuildShader](AuthorShaders/PostModule.cs.txt) | Sample the same sky target for the background. This fixed scene reserves the Forward clear color for the backdrop. |
| [GameRules.Describe](GameRules.cs) | Submit the foam phase using `SetShaderValue`, set the named material's initially zero `waveHeight` with `SetMaterialShaderValue`, and use `SetDataTexture` for the same-size direction replacement. Update `sunDirection` using `SetShaderValue` at the sun tick. |

The single linked skeleton material serves two surfaces in one ordered mesh. The water uses ordinary UVs and the sand overlay adds 2 to U, selecting the wet-sand fragment branch. An opaque sand bed remains in the color and depth capture for refraction.

Targets and data textures are RGBA32F without mipmaps. Pack related values into RGBA to stay within four fields per material. A ping-pong pass runs once per rendered frame. The foam example advances by a fixed 1/64 second per render for deterministic captures. For different render cadence, supply the elapsed interval through its `seconds` uniform. Target passes use the upper-left texel origin, and `texelFetch` clamps coordinates to the texture edge.
