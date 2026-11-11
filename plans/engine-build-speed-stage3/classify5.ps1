$ErrorActionPreference='Stop';$root='C:/Users/tiger/UnityProj/LLMGameEngine';$work="$root/artifacts/worktrees/engine-iteration";$sdk="$work/artifacts/build-speed-stage3-sdk";$stage="$root/artifacts/engine-build-speed/stage3";$game="$stage/classifier-game-5";$AuthoringDirectory=$null
New-Item -ItemType Directory -Path $game | Out-Null
foreach($f in Get-ChildItem "$sdk/templates/browser-surface" -Filter '*.cs.template'){$name=$f.Name.Substring(0,$f.Name.Length-9);$text=[IO.File]::ReadAllText($f.FullName).Replace('namespace Samples.BrowserSurface;','namespace Generated.Fixture;');[IO.File]::WriteAllText((Join-Path $game $name),$text)}
$surface="$game/SurfaceRecipe.cs";$template=[IO.File]::ReadAllText($surface);$project="$game/Fixture.csproj";[IO.File]::WriteAllText($project,'<Project />')
$manifest=@{gameName='Fixture';files=@(@{path='Fixture.csproj';sha256=(Get-FileHash $project).Hash})}
$tokens=$null;$errors=$null;$ast=[System.Management.Automation.Language.Parser]::ParseFile("$work/eng/binary-sdk/dev-game.ps1",[ref]$tokens,[ref]$errors);if($errors.Count){throw ($errors|Out-String)}
foreach($name in @('Get-AuthoringHash','Get-DevFingerprints')){$f=$ast.FindAll({param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst]},$true)|Where-Object Name -CEQ $name;Invoke-Expression $f.Extent.Text}
$a=Get-DevFingerprints;$mtime=[IO.File]::GetLastWriteTimeUtc($surface);[IO.File]::WriteAllText($surface,$template.Replace('g.Constant(.015f)','g.Constant(.016f)'));[IO.File]::SetLastWriteTimeUtc($surface,$mtime);$b=Get-DevFingerprints
if($a.logic -cne $b.logic -or $a.author -ceq $b.author){throw 'safe Shader literal not classified as declaration'}
[IO.File]::WriteAllText("$game/Extra.cs",'class Extra { void Update() { SurfaceRecipe.Fragment(); } }');$c=Get-DevFingerprints
if($b.logic -ceq $c.logic){throw 'extra C# not classified as rebuild'}
[IO.File]::WriteAllText($surface,$template);$d=Get-DevFingerprints
if($c.logic -ceq $d.logic){throw 'shader change with custom C# was not classified as rebuild'}
Remove-Item -LiteralPath "$game/Extra.cs";[IO.File]::WriteAllText($project,'<Project><ItemGroup /></Project>');$e=Get-DevFingerprints
if($a.logic -ceq $e.logic){throw 'project modification not classified as rebuild'}
$AuthoringDirectory="$stage/classifier-authoring-5";New-Item -ItemType Directory -Path $AuthoringDirectory | Out-Null;[IO.File]::WriteAllText("$AuthoringDirectory/plan.json",'{}');[IO.File]::WriteAllText("$AuthoringDirectory/scene.json",'{}');$f=Get-DevFingerprints
[IO.File]::WriteAllText("$AuthoringDirectory/scene.json",'{"change":1}');$g=Get-DevFingerprints;if($f.logic -cne $g.logic -or $f.author -ceq $g.author){throw 'scene declaration not classified'}
@{safeShader='declaration';extraSource='rebuild';customSourceShader='rebuild';project='rebuild';scene='declaration'}|ConvertTo-Json|Set-Content "$stage/classifier-result-5.json"
