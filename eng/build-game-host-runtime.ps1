[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory,
    [string]$Baseline='artifacts/instant-game-g6-sdk-20261020/EngineSdk-v3/lib/scene-window/coreclr',
    [string]$DevelopmentBaseline='src/Engine.Development/bin/Release/net10.0/Engine.Development.dll')
$ErrorActionPreference='Stop';$taskRoot=Split-Path -Parent $PSScriptRoot
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory);$Baseline=[IO.Path]::GetFullPath($Baseline)
if(Test-Path -LiteralPath $OutputDirectory){throw 'OUTPUT_EXISTS'}
$null=New-Item -ItemType Directory -Path $OutputDirectory
$taskRuntime=Join-Path $OutputDirectory 'runtime';$null=New-Item -ItemType Directory -Path $taskRuntime
Copy-Item -LiteralPath @(Get-ChildItem -LiteralPath $Baseline -Filter '*.dll'|Select-Object -ExpandProperty FullName) -Destination $taskRuntime
Copy-Item -LiteralPath $DevelopmentBaseline -Destination (Join-Path $taskRuntime 'Engine.Development.dll')
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$taskProof=@()
foreach($taskCase in @(@('Engine.Gameplay',@('Engine.Core')),@('Engine.Platform.Windows',@('Engine.Gameplay')),@('Engine.Development',@('Engine.Contracts','Engine.Gameplay')))){
    $taskName=$taskCase[0];$taskTarget=Join-Path $OutputDirectory ($taskName+'.targets')
    $taskXml=[xml]'<Project><Target Name="UseHostProducts" BeforeTargets="AssignProjectConfiguration"><ItemGroup><ProjectReference Remove="@(ProjectReference)" /></ItemGroup></Target></Project>'
    foreach($taskReference in $taskCase[1]){
        $taskNode=$taskXml.CreateElement('Reference');$taskNode.SetAttribute('Include',$taskReference)
        $taskHint=$taskXml.CreateElement('HintPath');$taskHint.InnerText=Join-Path $taskRuntime ($taskReference+'.dll');$null=$taskNode.AppendChild($taskHint)
        $null=$taskXml.Project.Target.ItemGroup.AppendChild($taskNode)
    }
    $taskXml.Save($taskTarget)
    $taskProject=Join-Path $taskRoot ('src/'+$taskName+'/'+$taskName+'.csproj')
    $taskArgs=@('-p:EnableGameDevelopment=true','-p:PublishAot=false','-p:BuildProjectReferences=false',('-p:CustomAfterMicrosoftCommonTargets='+$taskTarget))
    & $taskDotnet restore $taskProject -r win-x64 @taskArgs -p:NuGetAudit=false --disable-parallel -m:1 2>&1|Tee-Object (Join-Path $OutputDirectory ($taskName+'-restore.log'))
    if($LASTEXITCODE-ne0){throw 'HOST_ENGINE_RESTORE'}
    $taskProduct=Join-Path $OutputDirectory $taskName
    & $taskDotnet build $taskProject -c Release -r win-x64 --no-restore @taskArgs -m:1 -o $taskProduct ('-bl:'+(Join-Path $OutputDirectory ($taskName+'.binlog'))+';ProjectImports=None') 2>&1|Tee-Object (Join-Path $OutputDirectory ($taskName+'-build.log'))
    if($LASTEXITCODE-ne0){throw 'HOST_ENGINE_BUILD'}
    Copy-Item -LiteralPath (Join-Path $taskProduct ($taskName+'.dll')) -Destination (Join-Path $taskRuntime ($taskName+'.dll'))
    $taskProof+=[ordered]@{assembly=$taskName;sha256=(Get-FileHash (Join-Path $taskRuntime ($taskName+'.dll'))).Hash.ToLowerInvariant();override=$taskTarget}
}
[ordered]@{status='passed';runtime=$taskRuntime;builds=$taskProof;products=@(Get-ChildItem $taskRuntime -Filter '*.dll'|ForEach-Object{[ordered]@{name=$_.Name;sha256=(Get-FileHash $_.FullName).Hash.ToLowerInvariant()}})}|ConvertTo-Json -Depth 7|Set-Content (Join-Path $OutputDirectory 'report.json') -Encoding utf8
Write-Output ('Host runtime: '+$taskRuntime)

