#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$BuiltProductDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [switch]$Gpu,[string]$ShaderDirectory,[string]$OwnedPipeline)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$taskProducts=[IO.Path]::GetFullPath($BuiltProductDirectory,$taskRoot)
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){
    throw 'Use a new fixture output directory inside this workspace.'
}
foreach($taskDll in @('Engine.Core','Engine.Rendering','Engine.Rendering.Vulkan')){
    if(-not(Test-Path -LiteralPath (Join-Path $taskProducts ($taskDll+'.dll')) -PathType Leaf)){throw ('Missing built product: '+$taskDll)}
}
if($Gpu-and-not$ShaderDirectory){throw '-Gpu requires the fixed shader directory with the updated geometry guard.'}
[IO.Directory]::CreateDirectory($taskOutput)|Out-Null
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskPriorHome=[Environment]::GetEnvironmentVariable('DOTNET_CLI_HOME','Process')
$taskPriorPackages=[Environment]::GetEnvironmentVariable('NUGET_PACKAGES','Process')
$taskSteps=[Collections.Generic.List[object]]::new()
function Invoke-FoundationStep([string]$Name,[string[]]$Arguments){
    & $taskDotnet @Arguments *> (Join-Path $taskOutput ($Name+'.log'))
    $taskExit=$LASTEXITCODE
    $taskSteps.Add([ordered]@{name=$Name;exitCode=$taskExit})
    if($taskExit-ne0){Get-Content -LiteralPath (Join-Path $taskOutput ($Name+'.log')) -Tail 32;throw "$Name failed ($taskExit)."}
}
function New-FoundationFixture([string]$Name,[string]$Source){
    $taskFixtureDir=Join-Path $taskOutput $Name
    [IO.Directory]::CreateDirectory($taskFixtureDir)|Out-Null
    $taskReferences=[Text.StringBuilder]::new()
    foreach($taskAssembly in @('Engine.Core','Engine.Rendering','Engine.Rendering.Vulkan','Silk.NET.Core','Silk.NET.Vulkan','Silk.NET.Maths')){
        $taskAssemblyFile=Join-Path $taskProducts ($taskAssembly+'.dll')
        if(Test-Path -LiteralPath $taskAssemblyFile){
            [void]$taskReferences.Append('<Reference Include="'+$taskAssembly+'"><HintPath>'+[Security.SecurityElement]::Escape($taskAssemblyFile)+'</HintPath></Reference>')
        }
    }
    $taskSource=[Security.SecurityElement]::Escape((Join-Path $taskRoot $Source))
    $taskProject=Join-Path $taskFixtureDir ($Name+'.csproj')
    $taskXml='<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><EnableDefaultCompileItems>false</EnableDefaultCompileItems><IsAotCompatible>false</IsAotCompatible><PublishAot>false</PublishAot><RestorePackagesWithLockFile>false</RestorePackagesWithLockFile><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="'+$taskSource+'" />'+$taskReferences.ToString()+'</ItemGroup></Project>'
    [IO.File]::WriteAllText($taskProject,$taskXml,[Text.UTF8Encoding]::new($false))
    return $taskProject
}
try{
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
    $env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home'
    $env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
    $taskCommon=@('-c','Release','-m:1','-p:UseSharedCompilation=false','-p:RestorePackagesWithLockFile=false','-p:NuGetAudit=false','--source',(Join-Path $taskRoot '.cache/nuget/packages'),'-v:minimal')
    Invoke-FoundationStep 'field-build' (@('build',(Join-Path $taskRoot 'tests/Engine.Rendering.FieldAtlas.Probe/Engine.Rendering.FieldAtlas.Probe.csproj'),('-p:ReferenceRoot='+$taskProducts),'--artifacts-path',(Join-Path $taskOutput 'field-msbuild'),'-o',(Join-Path $taskOutput 'field'))+$taskCommon)
    Invoke-FoundationStep 'field-run' @((Join-Path $taskOutput 'field/Engine.Rendering.FieldAtlas.Probe.dll'),(Join-Path $taskOutput 'field.json'))
    Invoke-FoundationStep 'numeric-build' (@('build',(Join-Path $taskRoot 'tests/Engine.Rendering.ShaderNumeric.Probe/Engine.Rendering.ShaderNumeric.Probe.csproj'),('-p:EngineRenderingAssembly='+(Join-Path $taskProducts 'Engine.Rendering.dll')),'--artifacts-path',(Join-Path $taskOutput 'numeric-msbuild'),'-o',(Join-Path $taskOutput 'numeric'))+$taskCommon)
    Invoke-FoundationStep 'numeric-run' @((Join-Path $taskOutput 'numeric/Engine.Rendering.ShaderNumeric.Probe.dll'))
    Invoke-FoundationStep 'candidate-build' (@('build',(Join-Path $taskRoot 'tests/Engine.Rendering.CandidateFailure.Probe/Engine.Rendering.CandidateFailure.Probe.csproj'),('-p:ReferenceRoot='+$taskProducts),'--artifacts-path',(Join-Path $taskOutput 'candidate-msbuild'),'-o',(Join-Path $taskOutput 'candidate'))+$taskCommon)
    Invoke-FoundationStep 'candidate-run' @((Join-Path $taskOutput 'candidate/Engine.Rendering.CandidateFailure.Probe.dll'),(Join-Path $taskOutput 'candidate.json'))
    foreach($taskFixture in @(@{name='budget';source='eng/fixtures/RenderResourceBudgetChecks.cs'},@{name='geometry';source='eng/fixtures/RenderGeometryDiagnosticsChecks.cs'})){
        $taskProject=New-FoundationFixture $taskFixture.name $taskFixture.source
        $taskFixtureProducts=Join-Path $taskOutput ($taskFixture.name+'/products')
        Invoke-FoundationStep ($taskFixture.name+'-build') (@('build',$taskProject,'-o',$taskFixtureProducts)+$taskCommon)
        # Direct references have no NuGet transitive dependency resolution. Supply the
        # same already-built runtime dependencies for the explicit GPU fixture.
        foreach($taskDependency in Get-ChildItem -LiteralPath $taskProducts -File){
            if($taskDependency.Extension-eq'.dll'){Copy-Item -LiteralPath $taskDependency.FullName -Destination (Join-Path $taskFixtureProducts $taskDependency.Name)}
        }
        $taskArguments=@((Join-Path $taskFixtureProducts ($taskFixture.name+'.dll')),(Join-Path $taskOutput ($taskFixture.name+'.json')))
        if($taskFixture.name-eq'geometry'-and$Gpu){$taskArguments+=@($taskRoot,[IO.Path]::GetFullPath($ShaderDirectory,$taskRoot))}
        if($taskFixture.name-eq'budget'-and$OwnedPipeline){$taskArguments+=@([IO.Path]::GetFullPath($OwnedPipeline,$taskRoot))}
        Invoke-FoundationStep ($taskFixture.name+'-run') $taskArguments
    }
}finally{
    [Environment]::SetEnvironmentVariable('DOTNET_CLI_HOME',$taskPriorHome,'Process')
    [Environment]::SetEnvironmentVariable('NUGET_PACKAGES',$taskPriorPackages,'Process')
    [ordered]@{steps=$taskSteps.ToArray();gpuRequested=[bool]$Gpu;scope='Focused foundation API checks; not a full engine, SDK, target or visual-quality certification.'}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath (Join-Path $taskOutput 'summary.json') -Encoding utf8NoBOM
}
