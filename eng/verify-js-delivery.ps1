# Exercise just the release transaction with a synthetic executable and measurements.
$ErrorActionPreference='Stop'
$file="$PSScriptRoot/distribution/engine.ps1"
$tree=[Management.Automation.Language.Parser]::ParseFile($file,[ref]$null,[ref]$null)
$fn=$tree.Find({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Publish-JsDelivery'},$true)
if(!$fn){throw 'JS delivery has no protected replacement'}
. ([scriptblock]::Create($fn.Extent.Text))
$tmp=[IO.Directory]::CreateTempSubdirectory().FullName
try{
    $to="$tmp/to"; $stage="$tmp/stage"; $stats="$tmp/stats.json"
    $null=New-Item -ItemType Directory "$to/product",$stage
    Set-Content "$to/product/note" original
    Set-Content "$stage/Game.exe" new
    Set-Content "$stage/game-product.json" '{"receiptKind":"build-product","gameName":"Game","runtime":"NativeAOT","profile":"js-three-v1"}'
    Set-Content $stats '{"frames":60,"runtime":"CoreCLR","output":"test","presentPath":"test"}'
    function Publish-Fixture {Publish-JsDelivery $to $stage $stats Game PASS}
    function MustFail {
        try {Publish-Fixture} catch {if((Get-Content "$to/product/note") -ne 'original'){throw};return}
        throw 'unexpected replacement'
    }
    MustFail
    Copy-Item "$stage/game-product.json" "$to/product"
    Set-Content "$to/product/Game.exe" old
    Set-Content "$to/delivery.json" '{"receiptKind":"sdk-delivery-v1","status":"passed","game":"Other","kind":"js-nativeaot"}'
    MustFail
    Set-Content "$to/delivery.json" '{"receiptKind":"sdk-delivery-v1","status":"passed","game":"Game","kind":"js-nativeaot"}'
    Set-Content "$to/summary.txt" old
    foreach($locked in $stats,"$stage/Game.exe","$to/summary.txt"){
        $handle=[IO.File]::Open($locked,'Open','Read','None')
        try {MustFail} finally {$handle.Dispose()}
    }
    Publish-Fixture
    if((Get-Content "$to/product/Game.exe") -ne 'new' -or !(Test-Path "$to/stats.json")){throw 'incomplete delivery'}
    'JS_DELIVERY PASS'
}finally{[IO.Directory]::Delete($tmp,$true)}
