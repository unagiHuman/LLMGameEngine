. "$PSScriptRoot/common.ps1"
Set-Location -LiteralPath $work
Measure-Process 'source-vulkan-final-build' $dotnet @('build','src/Engine.Rendering.Vulkan/Engine.Rendering.Vulkan.csproj','-c','Release','-r','win-x64','--no-restore','-p:PublishAot=false','-p:NuGetAudit=false')
