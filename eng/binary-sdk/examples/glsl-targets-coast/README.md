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
| [MaterialModule](AuthorShaders/MaterialModule.cs.txt) | Declare `water` and `sand` in `ISkeletonMaterialPrograms`. Water uses three fields. Its vertex reads wave data with `textureSize` and `texelFetch` and phase from foam B. Its translucent fragment samples foam R and the sky and refracts `opaqueColor` using `opaqueViewDepth`. Opaque sand uses one field, foam G, to darken the terrain. |
| [PostModule.BuildShader](AuthorShaders/PostModule.cs.txt) | Show the baked sky where `vSurfaceValid` is false. Use `vViewDepth` on opaque surfaces to blend in a modest distance haze from the same sky. |
| [GameRules.Describe](GameRules.cs) | Submit `SetMaterialShaderValue("water", "waveHeight", ...)` and advance the foam phase with `SetShaderValue`. Use `SetDataTexture` for the same-size direction replacement and `SetShaderValue` to move the sun. |

The scene material Id selects the program with the same Id. The host takes the blend mode from the program's GLSL fragment entry point. Reef and rock keep the default Forward shading. Uniforms are shared by all materials assigned to a program. Submit translucent instances from farthest to nearest. The host draws them in submission order, with identity world matrices and shadow casting disabled.

Post reads the depth of the opaque surface behind the translucent water. At a background pixel, `vSurfaceValid` is false and `vViewDepth` and `vWorldPosition` are zero. The `opaqueViewDepth` sampler returns 1,000,000 there. The fixed view places opaque terrain behind the water so the sky compositing leaves the water visible.

Targets and data textures are RGBA32F without mipmaps. Pack related values into RGBA to stay within four fields per material. A ping-pong pass runs once per rendered frame. The foam example advances by a fixed 1/64 second per render for deterministic captures. For different render cadence, supply the elapsed interval through its `seconds` uniform. Target passes use the upper-left texel origin, and `texelFetch` clamps coordinates to the texture edge.
