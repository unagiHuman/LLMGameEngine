#Requires -Version 7
. "$PSScriptRoot/common.ps1"
. (Join-Path $work 'eng/binary-sdk/game-product.ps1')
$game=Join-Path $stage 'cpu/SkeletonNext';Assert-SkeletonFixedShaders $game
foreach($name in @('candidate.slang','candidate.material.json')){
 $inputPath=Join-Path $game $name;if(Test-Path -LiteralPath $inputPath){throw 'TEST_INPUT_EXISTS'}
 try{
  [IO.File]::WriteAllText($inputPath,'invalid')
  try{Assert-SkeletonFixedShaders $game;throw 'AUTHORING_NOT_REJECTED'}catch{if($_.Exception.Message -notmatch ('GAME_DEV_AUTHORING_UNSUPPORTED.*'+[regex]::Escape($name))){throw}}
 }finally{if(Test-Path -LiteralPath $inputPath){Remove-Item -LiteralPath $inputPath}}
}
Write-Host 'AUTHORING_DIAGNOSTIC_PASS'
