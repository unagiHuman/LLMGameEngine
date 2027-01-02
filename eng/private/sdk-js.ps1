# J9a: the JS backend in the binary SDK (templates js-three and js-ecs).
# The four JS projects compile against the scene-window family DLLs this export already wrote (their IL is the same
# for CoreCLR and NativeAOT), so the SDK adds only Engine.Rendering.WebGL2 / Engine.Js / Engine.Js.Ecs /
# Engine.Js.Game, the JS modules and three.js r174. The engine's libnode (Engine.LibNode.win-x64, J27: built by
# eng/libnode/build-libnode.ps1 with V8 pointer compression) is in the SDK feed like the other packages. The native
# shaderc (Silk.NET.Shaderc.Native) is not: a JS game's restore fetches it from nuget.org (NuGet.js.Config maps only that
# ID there). Games of other templates never reference them.
$script:SdkJsAssemblies=@('Engine.Rendering.WebGL2','Engine.Js','Engine.Js.Ecs','Engine.Js.Game')
$script:SdkJsFetched=@('silk.net.shaderc.native')

function Export-SdkJsPayload([string]$Dotnet){
    $shared=Join-Path $script:SdkOutput 'lib/scene-window/coreclr'
    foreach($runtime in 'coreclr','nativeaot'){
        foreach($dll in Get-ChildItem -LiteralPath (Join-Path $script:SdkOutput "lib/scene-window/$runtime") -Filter 'Engine.*.dll'){
            if((Get-FileHash -LiteralPath $dll.FullName).Hash -cne (Get-FileHash -LiteralPath (Join-Path $shared $dll.Name)).Hash){
                throw "SDK_JS_SHARED_IL: lib/scene-window/$runtime/$($dll.Name) differs from coreclr; the JS family compiles once against coreclr."
            }
        }
    }
    $artifacts=Join-Path $taskRoot '.cache/binary-sdk-build/js'
    Assert-EngineBuildDirectory $artifacts $taskRoot
    $bin=Join-Path $artifacts 'bin'
    if(Test-Path -LiteralPath $bin){Remove-Item -LiteralPath $bin -Recurse -Force}
    $log=Join-Path $taskEvidence 'js-build.log'
    & $Dotnet build (Join-Path $taskRoot 'src/Engine.Js.Game/Engine.Js.Game.csproj') -c Release -r win-x64 -nologo -v:q -m:1 -nr:false `
        "-p:EngineSdkLibraries=$shared" '-p:UseArtifactsOutput=true' "-p:ArtifactsPath=$artifacts" '-p:RestoreLockedMode=true' `
        '-p:NuGetAudit=false' '-p:UseSharedCompilation=false' *> $log
    if($LASTEXITCODE -ne 0){Get-Content -LiteralPath $log -Tail 40 | Write-Host; throw 'SDK_JS_BUILD_FAILED: see '+$log}
    $output=Join-Path $bin 'Engine.Js.Game/release_win-x64'
    foreach($runtime in 'coreclr','nativeaot'){
        foreach($name in $script:SdkJsAssemblies){
            foreach($ext in 'dll','xml'){
                Copy-SdkFile (Join-Path $output "$name.$ext") "lib/js/$runtime/$name.$ext"
            }
        }
    }
    foreach($file in Get-SdkFiles (Join-Path $output 'js/engine')){Copy-SdkFile (Join-Path $output ('js/engine/'+$file.path)) ('js/engine/'+$file.path)}
    $three=Join-Path $taskRoot 'third_party/three/r174'
    foreach($file in Get-SdkFiles $three){Copy-SdkFile (Join-Path $three $file.path) ('js/three/r174/'+$file.path)}
    foreach($project in $script:SdkJsAssemblies){
        $lock=Get-Content -LiteralPath (Join-Path $taskRoot "src/$project/packages.sdk-js.lock.json") -Raw | ConvertFrom-Json -AsHashtable -NoEnumerate
        foreach($target in $lock.dependencies.Values){
            foreach($entry in @($target.GetEnumerator() | Where-Object {([string]$_.Key).ToLowerInvariant() -cin $script:SdkJsFetched})){$target.Remove($entry.Key)}
        }
        $filtered=Join-Path $taskEvidence "js-$project.lock.json"
        $lock | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $filtered -Encoding utf8NoBOM
        Add-SdkPackagesFromLock $filtered
    }
    # GPU kernels in TypeScript: the converter and the TypeScript it runs on (development tools; no product carries them).
    foreach($f in 'run.mjs','convert.mjs','compute.d.ts','README.md'){Copy-SdkFile (Join-Path $taskRoot "tools/compute/$f") "tools/compute/$f"}
    Copy-SdkFile (Join-Path $taskRoot 'third_party/typescript-5.7.3/typescript.js') 'tools/compute/typescript.js'
    foreach($f in 'LICENSE.txt','ThirdPartyNoticeText.txt'){Copy-SdkFile (Join-Path $taskRoot "third_party/typescript-5.7.3/$f") "notices/typescript-5.7.3/$f"}
    # The pages' own TypeScript: enum and its kind, and the check of types.
    foreach($f in 'run.mjs','erasable.mjs','check.mjs'){Copy-SdkFile (Join-Path $taskRoot "tools/typescript/$f") "tools/typescript/$f"}
    Copy-SdkFile (Join-Path $taskRoot 'third_party/typescript-5.7.3/typescript.js') 'tools/typescript/typescript.js'
    foreach($f in 'typescript-lib-5.9.3.tgz','types-three-0.174.0.tgz'){Copy-SdkFile (Join-Path $taskRoot "third_party/typescript-types/$f") "tools/typescript/$f"}
    Copy-SdkFile (Join-Path $taskRoot 'third_party/typescript-types/types-three-LICENSE.txt') 'notices/types-three-0.174.0/LICENSE.txt'
    Copy-SdkFile (Join-Path $PSScriptRoot '../binary-sdk/game-modules.ps1') 'game-modules.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot '../binary-sdk/publish-js-web.ps1') 'publish-js-web.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot '../modules/js.json') 'web-js.json'
    # What an error code means and what to do (docs/errors.md; eng/verify-js-errors.mjs keeps it whole).
    Copy-SdkFile (Join-Path $PSScriptRoot '../binary-sdk/explain-error.ps1') 'explain-error.ps1'
    # The npm packages a game imports, as a browser would load them (development tool, on the engine's own libnode).
    foreach($f in 'run.mjs','trace.mjs'){Copy-SdkFile (Join-Path $taskRoot "tools/packages/$f") "tools/packages/$f"}
    # One effect of a game alone, as a picture with numbers (js/engine/effect.js).
    Copy-SdkFile (Join-Path $PSScriptRoot '../binary-sdk/view-effect.ps1') 'view-effect.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot '../binary-sdk/view-model.ps1') 'view-model.ps1'
    foreach($f in 'viewer.js','panel.js','model.js'){
        Copy-SdkFile (Join-Path $taskRoot "tools/model-viewer/$f") "tools/model-viewer/$f"
    }
    # The product those tools run, and every language of a game with the texts that do not fit (js/engine/language.js).
    foreach($f in 'js-tool-product.ps1','view-languages.ps1'){Copy-SdkFile (Join-Path $PSScriptRoot "../binary-sdk/$f") $f}
    # A fire, a smoke or an explosion computed as a fluid into the film of js/engine/film.js (Node).
    Copy-SdkFile (Join-Path $PSScriptRoot '../binary-sdk/bake-effect.ps1') 'bake-effect.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot '../../tools/effect/bake.mjs') 'tools/effect/bake.mjs'
    # The borders between the parts of a js-three-parts game (Node, on the TypeScript of tools/compute).
    Copy-SdkFile (Join-Path $PSScriptRoot '../binary-sdk/check-parts.ps1') 'check-parts.ps1'
    Copy-SdkFile (Join-Path $PSScriptRoot '../../tools/parts/parts.mjs') 'tools/parts/parts.mjs'
    # One large glTF file into the squares of js/engine/world.js (Node).
    Copy-SdkFile (Join-Path $PSScriptRoot '../binary-sdk/split-world.ps1') 'split-world.ps1'
    foreach($f in 'split.mjs','images.mjs'){Copy-SdkFile (Join-Path $PSScriptRoot "../../tools/world/$f") "tools/world/$f"}
    Write-SdkJsProps
    Write-SdkText 'NuGet.js.Config' @'
<?xml version="1.0" encoding="utf-8"?>
<!-- JS games (js-three, js-ecs): the SDK feed (libnode included), plus nuget.org for the native shaderc only. -->
<configuration>
  <packageSources>
    <clear />
    <add key="EngineBinarySdk" value="packages" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="nuget.org">
      <package pattern="Silk.NET.Shaderc.Native" />
    </packageSource>
    <packageSource key="EngineBinarySdk">
      <package pattern="*" />
    </packageSource>
  </packageSourceMapping>
</configuration>
'@
}

function Write-SdkJsProps {
    $b=[Text.StringBuilder]::new()
    $null=$b.AppendLine('<Project>')
    $null=$b.AppendLine('  <!-- JS games: the scene-window engine DLLs, the four JS assemblies, the JS modules, three.js r174 (unless the game')
    $null=$b.AppendLine('       has node_modules/three), the fixed shaders, libnode from the SDK feed and the native shaderc from nuget.org (NuGet.js.Config). -->')
    $null=$b.AppendLine('  <Import Project="$(MSBuildThisFileDirectory)scene-window.props" />')
    foreach($runtime in @(@{Name='coreclr';Condition="'`$(PublishAot)' != 'true'"},@{Name='nativeaot';Condition="'`$(PublishAot)' == 'true'"})){
        $null=$b.AppendLine('  <ItemGroup Condition="'+[Security.SecurityElement]::Escape($runtime.Condition)+'">')
        foreach($name in $script:SdkJsAssemblies){
            $null=$b.AppendLine('    <Reference Include="'+$name+'"><HintPath>$(EngineBinarySdkRoot)lib/js/'+$runtime.Name+'/'+$name+'.dll</HintPath><Private>true</Private></Reference>')
        }
        $null=$b.AppendLine('  </ItemGroup>')
    }
    $null=$b.AppendLine(@'
  <ItemGroup>
    <PackageReference Include="Microsoft.JavaScript.NodeApi" Version="[0.9.47]" />
    <PackageReference Include="Engine.LibNode.win-x64" Version="[26.15.0-pc.1]" />
    <PackageReference Include="Silk.NET.Vulkan.Extensions.KHR" Version="[2.23.0]" />
    <PackageReference Include="Silk.NET.Shaderc" Version="[2.23.0]" />
    <PackageReference Include="Silk.NET.Shaderc.Native" Version="[2.23.0]" />
  </ItemGroup>
  <PropertyGroup>
    <_EngineJsThree Condition="!Exists('$(MSBuildProjectDirectory)/node_modules/three/package.json')">$(EngineBinarySdkRoot)js/three/r174/</_EngineJsThree>
  </PropertyGroup>
  <PropertyGroup Condition="'$(PublishAot)' == 'true'">
    <!-- NodeApi's runtime-code paths are not taken by the JS host (no JSExport marshalling of game types). -->
    <WarningsNotAsErrors>$(WarningsNotAsErrors);IL3000;IL3002</WarningsNotAsErrors>
  </PropertyGroup>
  <!-- J26: the product's THIRD-PARTY-NOTICES.txt also lists three.js r174, libnode, the Node-API binding and shaderc. -->
  <PropertyGroup Condition="'$(EngineProductNotices)' != 'none'">
    <EngineProductNotices>js</EngineProductNotices>
  </PropertyGroup>
  <ItemGroup>
    <None Remove="src/**;node_modules/**" />
    <!-- *.compute.ts: build-game.ps1 puts the converted .js into the product (spec/js-compute-build-v1.md). -->
    <Content Condition="'$(PublishAot)' != 'true'" Include="src/**" Exclude="src/**/*.compute.ts" CopyToOutputDirectory="PreserveNewest" CopyToPublishDirectory="PreserveNewest" />
    <Content Condition="'$(EngineModulesVerified)' == ''" Include="$(EngineBinarySdkRoot)js/engine/**" Link="js/engine/%(RecursiveDir)%(Filename)%(Extension)" CopyToOutputDirectory="PreserveNewest" CopyToPublishDirectory="PreserveNewest" />
    <Content Include="$(_EngineJsThree)**" Exclude="$(_EngineJsThree)README.md;$(_EngineJsThree)SHA256SUMS.txt" Condition="'$(_EngineJsThree)' != ''" Link="node_modules/three/%(RecursiveDir)%(Filename)%(Extension)" CopyToOutputDirectory="PreserveNewest" CopyToPublishDirectory="PreserveNewest" />
    <!-- the game's other npm packages: build-game.ps1 puts what its pages import into the product (tools/packages). -->
    <Content Include="node_modules/three/**" Condition="'$(_EngineJsThree)' == ''" CopyToOutputDirectory="PreserveNewest" CopyToPublishDirectory="PreserveNewest" />
    <Content Include="$(EngineBinarySdkRoot)shaders/forward.*;$(EngineBinarySdkRoot)shaders/shadow.*;$(EngineBinarySdkRoot)shaders/ui.*;$(EngineBinarySdkRoot)shaders/ui-overlay.*" Link="shaders/%(Filename)%(Extension)" CopyToOutputDirectory="PreserveNewest" CopyToPublishDirectory="PreserveNewest" />
    <Content Include="$(EngineBinarySdkRoot)shaders/material-default/**" Link="shaders/material-default/%(RecursiveDir)%(Filename)%(Extension)" CopyToOutputDirectory="PreserveNewest" CopyToPublishDirectory="PreserveNewest" />
  </ItemGroup>
  <!-- J18: a game with an offload folder (dev-game offload) runs converted TypeScript methods as C#: Engine.Js.Offload,
       the Fast ECS it runs on (js-ecs-fast games reference that already) and offload/offload.json beside the product.
       Games without the folder are unchanged. -->
  <PropertyGroup>
    <_EngineJsOffload Condition="Exists('$(MSBuildProjectDirectory)/offload')">true</_EngineJsOffload>
    <_EngineJsOffloadLib Condition="'$(PublishAot)' != 'true'">$(EngineBinarySdkRoot)lib/js/coreclr/</_EngineJsOffloadLib>
    <_EngineJsOffloadLib Condition="'$(PublishAot)' == 'true'">$(EngineBinarySdkRoot)lib/js/nativeaot/</_EngineJsOffloadLib>
  </PropertyGroup>
  <ItemGroup Condition="'$(_EngineJsOffload)' == 'true'">
    <Reference Include="Engine.Js.Offload"><HintPath>$(_EngineJsOffloadLib)Engine.Js.Offload.dll</HintPath><Private>true</Private></Reference>
    <Reference Include="Engine.Simulation.Fast" Condition="'$(_EngineJsEcsFast)' != 'true'"><HintPath>$(_EngineJsOffloadLib)Engine.Simulation.Fast.dll</HintPath><Private>true</Private></Reference>
    <Reference Include="Engine.Numerics.Deterministic" Condition="'$(_EngineJsEcsFast)' != 'true' and '$(EnginePhysics)' == 'false'"><HintPath>$(_EngineJsOffloadLib)Engine.Numerics.Deterministic.dll</HintPath><Private>true</Private></Reference>
    <None Remove="offload/offload.json" />
    <Content Include="offload/offload.json" Condition="Exists('$(MSBuildProjectDirectory)/offload/offload.json')" CopyToOutputDirectory="PreserveNewest" CopyToPublishDirectory="PreserveNewest" />
  </ItemGroup>
  <!-- A modular game must enter through the wrapper, which verifies the lock before restore. -->
  <Target Name="CheckGameModules" BeforeTargets="_GenerateRestoreGraphProjectEntry;PrepareForBuild"
          Condition="Exists('$(MSBuildProjectDirectory)/engine.modules.json') Or Exists('$(MSBuildProjectDirectory)/engine.modules.lock.json')">
    <Error Condition="'$(EngineModulesVerified)' == ''" Text="SDK_MODULE_LOCK: use engine build." />
  </Target>
  <!-- J24: the cannon-es shaped physics (import 'cannon-es' or 'engine/physics' in a page; docs/js-backend.md): Engine.Js.Physics
       on SoftStep, enabled by build/JsPhysics.g.cs (ecs-fast.props then leaves out its own SoftStep references). Every JS game has it; a page that never imports it is unchanged.
       <EnginePhysics>false</EnginePhysics> leaves it out. -->
  <ItemGroup Condition="'$(EnginePhysics)' != 'false'">
    <Reference Include="Engine.Js.Physics"><HintPath>$(_EngineJsOffloadLib)Engine.Js.Physics.dll</HintPath><Private>true</Private></Reference>
    <Reference Include="Engine.Physics.SoftStep"><HintPath>$(_EngineJsOffloadLib)Engine.Physics.SoftStep.dll</HintPath><Private>true</Private></Reference>
    <Reference Include="Engine.Numerics.Deterministic"><HintPath>$(_EngineJsOffloadLib)Engine.Numerics.Deterministic.dll</HintPath><Private>true</Private></Reference>
  </ItemGroup>
  <!-- Added when compiling (game projects remove the SDK's .cs files from their items). -->
  <Target Name="_EngineJsPhysicsRegistration" BeforeTargets="CoreCompile" Condition="'$(EnginePhysics)' != 'false'">
    <ItemGroup><Compile Include="$(EngineBinarySdkRoot)build/JsPhysics.g.cs" /></ItemGroup>
  </Target>
</Project>
'@)
    Write-SdkText 'build/js.props' $b.ToString()
}
