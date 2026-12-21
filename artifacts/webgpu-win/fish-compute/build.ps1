$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
Copy-Item -LiteralPath C:/Users/tiger/UnityProj/games/fish-school-web/gpu-lock.cjs -Destination ./gpu-lock.cjs
foreach ($file in Get-ChildItem -Recurse -File -Path ./gpu,./check,./site,./measure,./bench -Filter *.mjs) {
    node --check $file.FullName
    if ($LASTEXITCODE) { throw $file.Name }
}
node ./serve.mjs
if ($LASTEXITCODE) { throw '配信準備に失敗しました' }
