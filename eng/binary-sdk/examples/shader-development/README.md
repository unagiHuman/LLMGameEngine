# Development Shader replacement

This CoreCLR-only development example uses a separate SDK tool bundle. It does not add development components or iteration shaders to a game product. Run from PowerShell with a new output directory and the fixed SDK .NET host:

```powershell
$sdk = '<absolute SDK path>'
$dotnet = '<fixed .NET 10.0.401 dotnet.exe>'
$output = '<new output directory>'
& $dotnet "$sdk/tools/shader-dev/Engine.GraphicsShowcase.Live.dll" shader-dev-cook-image-check `
    --engine-root "$sdk/tools/surface-cook/root" --shaders "$sdk/shaders" `
    --output $output --worker "$sdk/tools/shader-dev-worker/slang-worker.exe"
```

The example prepares a changed post shader, builds its pipeline away from the renderer owner, retains the old image until the candidate is checked, and compares the changed image against a normal Cook. It is an offscreen example, not a first-Present benchmark. Obtain the required GPU exclusion lock in shared environments before running it. See `find-api.ps1 -Type Engine.Rendering.Live.ShaderDevelopmentReload` and `-Code SHADER_DEV_SOURCE_CHANGED` for the public entry and diagnostics.

The service is development-only: wait for `Ready`, request the configured saved file, verify a successful candidate, then use the background apply operation with the matching renderer and pass. A rejected candidate leaves the accepted version in place. The current Material path accepts only the explicitly checked opaque, unbound, resource-free subset and GPU1. B-style custom hosts, broader Material contracts, and automatic file watching require a separate integration. Iteration products cannot be released; use a normal Cook for delivery.
