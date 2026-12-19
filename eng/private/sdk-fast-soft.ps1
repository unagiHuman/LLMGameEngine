# J14b: the ECS fast path and SoftStep in the binary SDK (template js-ecs-fast).
# Six assemblies beside the JS family's in lib/js/{coreclr,nativeaot} (their IL is the same for both runtimes):
#   Engine.Numerics.Deterministic  SoftMath and the float32 rules shared by the two below
#   Engine.Simulation.Fast         the ECS fast path (FastWorld)
#   Engine.Js.Ecs.Fast             FastRenderBridge and JsGameContext.ExposeEcs(FastRenderBridge)
#   Engine.Physics.SoftStep        the SoftStep rigid-body solver (SoftWorld)
#   Engine.Physics.SoftStep.Session  SoftRigidSession: SoftStep behind EcsWorld (S3; uses the scene-window Engine.Simulation,
#                                  Engine.Physics and Engine.Physics.Session that js.props already references)
#   Engine.Physics.SoftStep.Fast   SoftFastSession: SoftStep as a system of a FastWorld (S5)
# Only build/ecs-fast.props (profile js-ecs-fast-v1) references them. build/js.props (js-three, js-ecs) and every other
# family are unchanged, so games of other templates never reference them. The float32 rule check (SOFT_NUMERIC_RULE,
# build/SoftNumericRules.targets) is opt-in for game code: <EngineNumericRules>true</EngineNumericRules>.
$script:SdkFastSoftAssemblies=@('Engine.Numerics.Deterministic','Engine.Simulation.Fast','Engine.Js.Ecs.Fast','Engine.Physics.SoftStep','Engine.Physics.SoftStep.Session','Engine.Physics.SoftStep.Fast')
# J18: Engine.Js.Offload (converted TypeScript methods on the Fast ECS) sits beside them; build/js.props references it,
# with Engine.Simulation.Fast and Engine.Numerics.Deterministic, only for a game that has an offload folder.
$script:SdkOffloadAssemblies=@('Engine.Js.Offload')
# J24: Engine.Js.Physics (the cannon-es shaped physics of JS pages on SoftStep) sits beside them too; build/js.props
# references it with Engine.Physics.SoftStep and Engine.Numerics.Deterministic for every JS game, and compiles
# build/JsPhysics.g.cs (a module initializer that calls JsPhysics.Enable()) into the game. EnginePhysics=false leaves it out.
$script:SdkJsPhysicsAssemblies=@('Engine.Js.Physics')

function Export-SdkFastSoftPayload([string]$Dotnet){
    $shared=Join-Path $script:SdkOutput 'lib/scene-window/coreclr'
    $artifacts=Join-Path $taskRoot '.cache/binary-sdk-build/fast-soft'
    Assert-EngineBuildDirectory $artifacts $taskRoot
    $bin=Join-Path $artifacts 'bin'
    if(Test-Path -LiteralPath $bin){Remove-Item -LiteralPath $bin -Recurse -Force}
    foreach($project in 'Engine.Js.Ecs.Fast','Engine.Physics.SoftStep','Engine.Physics.SoftStep.Session','Engine.Physics.SoftStep.Fast','Engine.Js.Offload','Engine.Js.Physics'){
        $log=Join-Path $taskEvidence "fast-soft-$project.log"
        & $Dotnet build (Join-Path $taskRoot "src/$project/$project.csproj") -c Release -r win-x64 -nologo -v:q -m:1 -nr:false `
            "-p:EngineSdkLibraries=$shared" '-p:UseArtifactsOutput=true' "-p:ArtifactsPath=$artifacts" '-p:RestoreLockedMode=true' `
            '-p:NuGetAudit=false' '-p:UseSharedCompilation=false' *> $log
        if($LASTEXITCODE -ne 0){Get-Content -LiteralPath $log -Tail 40 | Write-Host; throw 'SDK_FAST_SOFT_BUILD_FAILED: see '+$log}
    }
    $outputs=@{
        'Engine.Numerics.Deterministic'=(Join-Path $bin 'Engine.Js.Ecs.Fast/release_win-x64')
        'Engine.Simulation.Fast'=(Join-Path $bin 'Engine.Js.Ecs.Fast/release_win-x64')
        'Engine.Js.Ecs.Fast'=(Join-Path $bin 'Engine.Js.Ecs.Fast/release_win-x64')
        'Engine.Physics.SoftStep'=(Join-Path $bin 'Engine.Physics.SoftStep/release_win-x64')
        'Engine.Physics.SoftStep.Session'=(Join-Path $bin 'Engine.Physics.SoftStep.Session/release_win-x64')
        'Engine.Physics.SoftStep.Fast'=(Join-Path $bin 'Engine.Physics.SoftStep.Fast/release_win-x64')
        'Engine.Js.Offload'=(Join-Path $bin 'Engine.Js.Offload/release_win-x64')
        'Engine.Js.Physics'=(Join-Path $bin 'Engine.Js.Physics/release_win-x64')
    }
    foreach($runtime in 'coreclr','nativeaot'){
        foreach($name in $script:SdkFastSoftAssemblies + $script:SdkOffloadAssemblies + $script:SdkJsPhysicsAssemblies){
            foreach($ext in 'dll','xml'){Copy-SdkFile (Join-Path $outputs[$name] "$name.$ext") "lib/js/$runtime/$name.$ext"}
        }
    }
    # The same packages as the JS family (NodeApi etc.); nothing new is fetched.
    $lock=Get-Content -LiteralPath (Join-Path $taskRoot 'src/Engine.Js.Ecs.Fast/packages.sdk-js.lock.json') -Raw | ConvertFrom-Json -AsHashtable -NoEnumerate
    foreach($target in $lock.dependencies.Values){
        foreach($entry in @($target.GetEnumerator() | Where-Object {([string]$_.Key).ToLowerInvariant() -cin $script:SdkJsFetched})){$target.Remove($entry.Key)}
    }
    $filtered=Join-Path $taskEvidence 'fast-soft-Engine.Js.Ecs.Fast.lock.json'
    $lock | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $filtered -Encoding utf8NoBOM
    Add-SdkPackagesFromLock $filtered
    Copy-SdkFile (Join-Path $taskRoot 'src/Engine.Numerics.Deterministic/SoftNumericRules.targets') 'build/SoftNumericRules.targets'
    Write-SdkFastSoftProps
}

# build/ecs-fast.props and build/JsPhysics.g.cs (text only).
function Write-SdkFastSoftProps {
    Write-SdkText 'build/JsPhysics.g.cs' @'
// <auto-generated> by the engine SDK (build/js.props): enables the cannon-es shaped physics of JS pages
// (Engine.Js.Physics, docs/js-backend.md). <EnginePhysics>false</EnginePhysics> in the game project leaves it out. </auto-generated>
#pragma warning disable
namespace EngineSdkGenerated;
internal static class JsPhysicsRegistration
{
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Enable() => Engine.Js.Physics.JsPhysics.Enable();
}
'@.Replace("`r`n","`n")
    $b=[Text.StringBuilder]::new()
    $null=$b.AppendLine('<Project>')
    $null=$b.AppendLine('  <!-- js-ecs-fast games: everything of build/js.props, plus the ECS fast path and SoftStep (docs/ecs-fast.md,')
    $null=$b.AppendLine('       docs/softstep.md). EngineNumericRules=true in the game project checks its C# sources with the float32 rules. -->')
    $null=$b.AppendLine('  <PropertyGroup><_EngineJsEcsFast>true</_EngineJsEcsFast></PropertyGroup>')
    $null=$b.AppendLine('  <Import Project="$(MSBuildThisFileDirectory)js.props" />')
    foreach($runtime in @(@{Name='coreclr';Condition="'`$(PublishAot)' != 'true'"},@{Name='nativeaot';Condition="'`$(PublishAot)' == 'true'"})){
        $null=$b.AppendLine('  <ItemGroup Condition="'+[Security.SecurityElement]::Escape($runtime.Condition)+'">')
        # Engine.Physics.SoftStep and Engine.Numerics.Deterministic: js.props references them (J24) unless EnginePhysics=false.
        foreach($name in $script:SdkFastSoftAssemblies){
            $condition=if($name -cin @('Engine.Physics.SoftStep','Engine.Numerics.Deterministic')){' Condition="''$(EnginePhysics)'' == ''false''"'}else{''}
            $null=$b.AppendLine('    <Reference Include="'+$name+'"'+$condition+'><HintPath>$(EngineBinarySdkRoot)lib/js/'+$runtime.Name+'/'+$name+'.dll</HintPath><Private>true</Private></Reference>')
        }
        $null=$b.AppendLine('  </ItemGroup>')
    }
    $null=$b.AppendLine('  <Import Project="$(MSBuildThisFileDirectory)SoftNumericRules.targets" Condition="''$(EngineNumericRules)'' == ''true''" />')
    $null=$b.AppendLine('</Project>')
    Write-SdkText 'build/ecs-fast.props' $b.ToString()
}
