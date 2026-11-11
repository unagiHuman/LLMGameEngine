. C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-build-speed/stage3/common.ps1
Measure-Process 'cpu-template-verification' $dotnet @((Join-Path $stage 'development-product-3/StageThree.dll'),(Join-Path $stage 'cpu-template-verification.json'))
