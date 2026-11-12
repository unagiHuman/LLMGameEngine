#Requires -Version 7
param([string]$Suffix='v2')
. "$PSScriptRoot/common.ps1"
$game=Join-Path $stage "state-proof-$Suffix/Game";$state=Join-Path $stage "state-proof-$Suffix/state.bin"
Measure-Process "state-$Suffix-generate" 'pwsh' @('-NoProfile','-File',"$sdk/new-game.ps1",'-Name','StateProof','-OutputDirectory',$game,'-Dotnet',$dotnet)
$rules=Join-Path $game 'GameRules.cs';$text=[IO.File]::ReadAllText($rules).Replace('public sealed class StateData { }','public sealed class StateData { public int Value { get; set; } = 7; }');[IO.File]::WriteAllText($rules,$text)
$program=Join-Path $game 'Program.cs';$text=[IO.File]::ReadAllText($program)
$insert=@'
using Engine.Rendering.Vulkan;
if (args.Length == 2 && args[0] == "--proof-save") { using var g = GameShell.Create(); g.QueueInput(new(1,0,true,false,PrimaryPressed:true)); g.Step(new(1,0,true,false)); File.WriteAllBytes(args[1],g.Save()); Console.WriteLine("PROOF_SAVE_PASS"); return; }
if (args.Length == 2 && args[0] == "--proof-load") { using var g = GameShell.Create(); byte[] saved=File.ReadAllBytes(args[1]); g.Load(saved); if(g.Tick != 1 || g.Rules.State.Value != 7 || !saved.SequenceEqual(g.Save())) throw new Exception("PROOF_STATE_MISMATCH"); Console.WriteLine("PROOF_LOAD_PASS"); return; }
'@
if(-not $text.Contains('using Engine.Rendering.Vulkan;')){throw 'STATE_PROOF_TEMPLATE_CHANGED'}
[IO.File]::WriteAllText($program,$text.Replace('using Engine.Rendering.Vulkan;',$insert))
$first=Join-Path $stage "state-proof-$Suffix/product-1";$second=Join-Path $stage "state-proof-$Suffix/product-2"
Measure-Process "state-$Suffix-build-1" 'pwsh' @('-NoProfile','-File',"$sdk/build-game.ps1",'-Project',$game,'-Dotnet',$dotnet,'-OutputDirectory',$first)
Measure-Process "state-$Suffix-save" $dotnet @((Join-Path $first 'StateProof.dll'),'--proof-save',$state)
$text=[IO.File]::ReadAllText($rules).Replace('= 7; }','= 99; }');[IO.File]::WriteAllText($rules,$text)
Measure-Process "state-$Suffix-build-2" 'pwsh' @('-NoProfile','-File',"$sdk/build-game.ps1",'-Project',$game,'-Dotnet',$dotnet,'-OutputDirectory',$second)
Measure-Process "state-$Suffix-load" $dotnet @((Join-Path $second 'StateProof.dll'),'--proof-load',$state)
Write-Host 'CROSS_PROCESS_STATE_PASS'
