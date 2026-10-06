#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
. (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
$taskOutput=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($OutputDirectory)){$OutputDirectory}else{Join-Path $taskRoot $OutputDirectory}))
Assert-EngineBuildDirectory $taskOutput $taskRoot
if(Test-Path -LiteralPath $taskOutput){throw 'Use a new evidence directory.'}
$null=New-Item -ItemType Directory -Path $taskOutput
$taskOriginal=Join-Path $taskRoot 'src/Samples.PhysicsWalk/Samples.PhysicsWalk.csproj'
$taskChecks=[Collections.Generic.List[object]]::new();$taskFailure=$null
try{
    foreach($taskRuntime in @('CoreCLR','NativeAOT')){
        $taskBoundDirectory=Join-Path $taskOutput ('bounded-'+$taskRuntime)
        $taskBoundRejected=$false
        try{
            $null=Get-EngineCliProduct -Root $taskRoot -Project (Join-Path $taskRoot 'src/Engine.Core/Engine.Core.csproj') -Identity 'bound-probe' -Assembly 'Engine.Core' -Runtime $taskRuntime -RequireSupported -CompactPaths -MaximumCompilerPathLength 1 -CacheDirectory $taskBoundDirectory -EvidenceDirectory (Join-Path $taskBoundDirectory 'evidence')
        }catch{$taskBoundRejected=$_.Exception.Message.StartsWith('BUILD_CACHE_UNSUPPORTED: compiler output path exceeds')}
        $taskPassed=$taskBoundRejected -and -not(Test-Path -LiteralPath (Join-Path $taskBoundDirectory 'bootstrap')) -and -not(Test-Path -LiteralPath (Join-Path $taskBoundDirectory 'a')) -and -not(Test-Path -LiteralPath (Join-Path $taskBoundDirectory 'products'))
        $taskChecks.Add([ordered]@{name=('compiler-path-bound-before-msbuild-'+$taskRuntime);passed=$taskPassed})
        if(-not $taskPassed){throw ('Compiler path preflight failed: '+$taskRuntime)}
    }
    if([OperatingSystem]::IsWindows()){
        $taskEnvironmentPath=[Environment]::GetEnvironmentVariable('Path')
        try{
            $taskGraphArgs=@{Root=$taskRoot;Project=(Join-Path $taskRoot 'src/Engine.Core/Engine.Core.csproj');Dotnet=(Join-Path $taskRoot '.tools/dotnet/dotnet.exe')}
            [Environment]::SetEnvironmentVariable('Path',$null);[Environment]::SetEnvironmentVariable('Path',$taskEnvironmentPath)
            $taskLower=Get-EngineCliInputGraph @taskGraphArgs
            [Environment]::SetEnvironmentVariable('Path',$null);[Environment]::SetEnvironmentVariable('PATH',$taskEnvironmentPath)
            $taskUpper=Get-EngineCliInputGraph @taskGraphArgs
            [Environment]::SetEnvironmentVariable('PATH',$taskEnvironmentPath+';C:/console-environment-value-probe')
            $taskDifferent=Get-EngineCliInputGraph @taskGraphArgs
            foreach($taskCheck in @([ordered]@{name='environment-name-case-stable';passed=($taskLower.InputKey -ceq $taskUpper.InputKey)},[ordered]@{name='environment-value-change-invalidates';passed=($taskLower.InputKey -cne $taskDifferent.InputKey)})){
                $taskChecks.Add($taskCheck);if(-not $taskCheck.passed){throw $taskCheck.name}
            }
            Write-EngineBuildReceipt (Join-Path $taskOutput 'environment-case.json') ([pscustomobject]@{firstKey=$taskLower.InputKey;caseAliasKey=$taskUpper.InputKey;differentValueKey=$taskDifferent.InputKey})
        }finally{[Environment]::SetEnvironmentVariable('PATH',$null);[Environment]::SetEnvironmentVariable('Path',$taskEnvironmentPath)}
    }
    foreach($taskCase in @('extra-target','changed-source-binding','reserved-case','inherited-properties')){
        $taskDirectory=Join-Path $taskOutput ($taskCase+'/candidate');$null=New-Item -ItemType Directory -Path $taskDirectory -Force
        foreach($taskFile in Get-ChildItem -LiteralPath (Split-Path $taskOriginal -Parent) -File | Where-Object {$_.Extension -ceq '.cs' -or $_.Name -like 'packages*.lock.json'}){Copy-Item -LiteralPath $taskFile.FullName -Destination $taskDirectory}
        [xml]$taskXml=Get-Content -LiteralPath $taskOriginal -Raw
        foreach($taskReference in $taskXml.SelectNodes('//ProjectReference')){$taskReference.Include=[IO.Path]::GetFullPath($taskReference.Include,(Split-Path $taskOriginal -Parent))}
        switch($taskCase){
            'extra-target'{$taskTarget=$taskXml.CreateElement('Target');$taskTarget.SetAttribute('Name','Unexpected');$taskTarget.SetAttribute('BeforeTargets','CoreCompile');$null=$taskXml.Project.AppendChild($taskTarget)}
            'changed-source-binding'{$taskXml.SelectSingleNode('//Target[@Name="BindPhysicsCompiledSource"]/GetFileHash').SetAttribute('Algorithm','SHA1')}
            'reserved-case'{[IO.File]::WriteAllText((Join-Path $taskDirectory 'developmentcompiledidentity.g.cs'),'// Windows case alias must be rejected')}
            'inherited-properties'{[IO.File]::WriteAllText((Join-Path $taskDirectory 'Directory.Build.props'),'<Project><PropertyGroup><DefineConstants>DIFFERENT</DefineConstants></PropertyGroup></Project>')}
        }
        $taskCandidate=Join-Path $taskDirectory 'Samples.PhysicsWalk.csproj';$taskXml.Save($taskCandidate)
        $taskBefore=@(Get-EngineBuildTree $taskDirectory);$taskEvidence=Join-Path $taskOutput ($taskCase+'/evidence')
        & pwsh -NoProfile -File (Join-Path $PSScriptRoot 'private/development-build-cache.ps1') -Root $taskRoot -CandidateProject $taskCandidate -OriginalProject $taskOriginal -Runtime CoreCLR -RestoreMode PrivateOffline -OutputDirectory $taskEvidence *> (Join-Path $taskOutput ($taskCase+'.log'))
        $taskExit=$LASTEXITCODE;$taskReceipt=Get-Content -LiteralPath (Join-Path $taskEvidence 'build-cache.json') -Raw | ConvertFrom-Json
        $taskPassed=$taskExit -eq 3 -and $taskReceipt.status -ceq 'unsupported' -and -not(Test-Path -LiteralPath (Join-Path $taskEvidence 'cache-build')) -and (Test-EngineBuildManifest @(Get-EngineBuildTree $taskDirectory) $taskBefore)
        $taskChecks.Add([ordered]@{name=$taskCase;passed=$taskPassed;diagnostic=$taskReceipt.diagnostic})
        if(-not $taskPassed){throw ('Adapter fallback failed: '+$taskCase)}
    }
}catch{$taskFailure=$_.Exception.ToString()}finally{
    Write-EngineBuildReceipt (Join-Path $taskOutput 'report.json') ([pscustomobject]@{schema=1;status=$(if($taskFailure){'failed'}else{'passed'});checks=$taskChecks;failure=$taskFailure})
}
if($taskFailure){throw $taskFailure}
