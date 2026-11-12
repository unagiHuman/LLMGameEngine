#Requires -Version 7
param([Parameter(Mandatory)][string]$SdkRoot,[Parameter(Mandatory)][string]$OutputDirectory,[ValidateSet('baseline','candidate')][string]$Mode='candidate')
$ErrorActionPreference='Stop';$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'));$sdk=[IO.Path]::GetFullPath($SdkRoot);$out=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath $out){throw 'Use a new fixture output directory'};[IO.Directory]::CreateDirectory($out)|Out-Null
$env:DOTNET_NOLOGO='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1';$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false';$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0';$env:DOTNET_CLI_HOME=Join-Path $root '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $root '.cache/nuget/packages'
$dotnet=Join-Path $root '.tools/dotnet/dotnet.exe';$game=Join-Path $out 'game'
& pwsh -NoProfile -File (Join-Path $sdk 'new-game.ps1') -Name HintProbe -OutputDirectory $game -Dotnet $dotnet *> (Join-Path $out 'generate.log')
if($LASTEXITCODE -ne 0){throw 'Game generation failed; see generate.log'}
$project=Join-Path $game 'HintProbe.csproj';$counter=Join-Path $out 'compile-count.txt'
$xml=[xml][IO.File]::ReadAllText($project);$target=$xml.CreateElement('Target');$target.SetAttribute('Name','HintCompileCount');$target.SetAttribute('BeforeTargets','CoreCompile')
$write=$xml.CreateElement('WriteLinesToFile');$write.SetAttribute('File',$counter);$write.SetAttribute('Lines','compile');$write.SetAttribute('Overwrite','false');[void]$target.AppendChild($write);[void]$xml.Project.AppendChild($target);$xml.Save($project)
$source=Join-Path $game 'BadApi.cs'
[IO.File]::WriteAllText($source,"using Engine.Rendering; using Engine.Rendering.Vulkan;`npublic static class BadApi { public static string Read(ShaderBuildResult r) => r.Source; public static object Static() => ShaderBuildResult.GeneratedSourc; public static string Buffer(RenderBufferInspection r) => r.ResourceId; }`n")
& pwsh -NoProfile -File (Join-Path $sdk 'build-game.ps1') -Project $game -Runtime CoreCLR -OutputDirectory (Join-Path $out 'bad-product') -Dotnet $dotnet *> (Join-Path $out 'bad-build.log')
$bad=$LASTEXITCODE;$text=Get-Content -LiteralPath (Join-Path $out 'bad-build.log') -Raw
if($bad -eq 0 -or $text -notmatch 'CS1061' -or $text -notmatch 'CS0117'){throw 'Missing compiler errors or nonzero exit'}
if(-not (Test-Path -LiteralPath $counter) -or @(Get-Content -LiteralPath $counter).Count -ne 1){throw 'Failed build ran CoreCompile other than exactly once'}
if($Mode -ceq 'candidate' -and ($text -notmatch 'GAME_BUILD_API_HINT' -or $text -notmatch 'ShaderBuildResult.GeneratedSource' -or $text -notmatch 'RenderBufferInspection.Resource')){throw 'Missing indexed member candidate'}
if($Mode -ceq 'baseline' -and $text -match 'GAME_BUILD_API_HINT'){throw 'Baseline unexpectedly has the new hint'}
[IO.File]::WriteAllText($source,"using Engine.Rendering; using Engine.Rendering.Vulkan;`npublic static class BadApi { public static string Read(ShaderBuildResult r) => r.GeneratedSource; public static string Static(ShaderBuildResult r) => r.GeneratedSource; public static string Buffer(RenderBufferInspection r) => r.Resource; }`n")
& pwsh -NoProfile -File (Join-Path $sdk 'build-game.ps1') -Project $game -Runtime CoreCLR -OutputDirectory (Join-Path $out 'good-product') -Dotnet $dotnet *> (Join-Path $out 'good-build.log')
$good=$LASTEXITCODE;$text=Get-Content -LiteralPath (Join-Path $out 'good-build.log') -Raw
if($good -ne 0 -or $text -match 'GAME_BUILD_API_HINT|FileLogger|compiler-errors\.log'){throw 'Corrected build failed or success output included failure-logger output'}
if(@(Get-Content -LiteralPath $counter).Count -ne 2){throw 'Successful build ran CoreCompile other than exactly once'}
if(@(Get-ChildItem -LiteralPath $out -Filter '*.compiler-errors.log' -File).Count){throw 'Compiler diagnostic temp file remained'}
[ordered]@{status='passed';mode=$Mode;badExit=$bad;goodExit=$good;expectedCodes=@('CS1061','CS0117');candidate=if($Mode -ceq 'candidate'){@('Engine.Rendering.ShaderBuildResult.GeneratedSource','Engine.Rendering.Vulkan.RenderBufferInspection.Resource')}else{@()};successHintAbsent=$true}|ConvertTo-Json|Set-Content -Encoding utf8 (Join-Path $out 'result.json')
Write-Output "PASS: $Mode SDK Build retains both failure codes and corrected Build succeeds without a failure hint."
