#Requires -Version 7.0
# Inspect an owned SPB1 asset without a Scene, capture package or GPU execution.
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskArguments=@($args)
try{
    if($taskArguments.Count-ge1-and$taskArguments[0]-cin@('dynamic-gi','dynamic-gi-hitch','dynamic-gi-runtime')){
        $taskUsage='Usage: eng/engine.ps1 render probe dynamic-gi|dynamic-gi-hitch|dynamic-gi-runtime --output <new-directory> --shaders <fixed-directory> (GPU required)'
        $taskOptions=[Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
        for($taskIndex=1;$taskIndex-lt$taskArguments.Count;$taskIndex+=2){
            if($taskIndex+1-ge$taskArguments.Count-or$taskArguments[$taskIndex]-cnotin@('--output','--shaders')-or[string]::IsNullOrWhiteSpace($taskArguments[$taskIndex+1])-or-not$taskOptions.TryAdd($taskArguments[$taskIndex],$taskArguments[$taskIndex+1])){throw $taskUsage}
        }
        if($taskOptions.Count-ne2){throw $taskUsage}
        $taskOutput=[IO.Path]::GetFullPath($taskOptions['--output']);$taskShaders=[IO.Path]::GetFullPath($taskOptions['--shaders'])
        if(Test-Path -LiteralPath $taskOutput){throw 'Use a new dynamic GI output directory.'}
        foreach($taskShader in @('forward.vert.spv','hdr.frag.spv','shadow.vert.spv','ui.vert.spv','ui.frag.spv','forward.frag.spv.reflection.json','effects.comp.spv')){
            if(-not(Test-Path -LiteralPath (Join-Path $taskShaders $taskShader) -PathType Leaf)){throw ('Missing fixed shader: '+$taskShader)}
        }
        . (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
        $taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
        $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
        $env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
        $taskProduct=(Get-EngineCliProduct $taskRoot 'src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj' 'rendering-probe' 'Engine.Rendering.PipelineProbe').Products
        $taskEntry=if($taskArguments[0]-ceq'dynamic-gi-hitch'){'probe-dynamic-gi-hitch'}elseif($taskArguments[0]-ceq'dynamic-gi-runtime'){'probe-dynamic-gi-runtime'}else{'probe-dynamic-gi'}
        & $taskDotnet (Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll') $taskEntry --engine-root $taskRoot --output $taskOutput --shaders $taskShaders --gpu
        exit $LASTEXITCODE
    }
    if($taskArguments.Count-ge1-and$taskArguments[0]-cin@('ssr-quality','ssr-ggx','ssr-temporal','ssr-source-cost','lighting-authoring','lighting-residuals')){
        $taskCost=$taskArguments[0]-ceq'ssr-source-cost'
        $taskUsage='Usage: render probe ssr-quality --probe <saved.spb> --output <new-directory> --shaders <fixed-directory>; ssr-ggx / ssr-temporal / lighting-authoring / lighting-residuals use the same three options; ssr-source-cost also requires --baseline <previous.dpv> (GPU required)'
        $taskAllowed=if($taskCost){@('--probe','--output','--shaders','--baseline')}else{@('--probe','--output','--shaders')}
        $taskOptions=[Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
        for($taskIndex=1;$taskIndex-lt$taskArguments.Count;$taskIndex+=2){
            if($taskIndex+1-ge$taskArguments.Count-or$taskArguments[$taskIndex]-cnotin$taskAllowed-or[string]::IsNullOrWhiteSpace($taskArguments[$taskIndex+1])-or-not$taskOptions.TryAdd($taskArguments[$taskIndex],$taskArguments[$taskIndex+1])){throw $taskUsage}
        }
        if($taskOptions.Count-ne$taskAllowed.Count){throw $taskUsage}
        $taskOutput=[IO.Path]::GetFullPath($taskOptions['--output']);$taskShaders=[IO.Path]::GetFullPath($taskOptions['--shaders']);$taskProbe=[IO.Path]::GetFullPath($taskOptions['--probe'])
        if(Test-Path -LiteralPath $taskOutput){throw 'Use a new SSR quality output directory.'}
        if(-not(Test-Path -LiteralPath $taskProbe -PathType Leaf)-or(Get-Item -LiteralPath $taskProbe).Length-gt1048576){throw 'A bounded saved specular Probe is required.'}
        foreach($taskShader in @('forward.vert.spv','hdr.frag.spv','shadow.vert.spv','ui.vert.spv','ui.frag.spv','forward.frag.spv.reflection.json','effects.comp.spv')){
            if(-not(Test-Path -LiteralPath (Join-Path $taskShaders $taskShader) -PathType Leaf)){throw ('Missing fixed shader: '+$taskShader)}
        }
        if($taskCost){
            $taskBaseline=[IO.Path]::GetFullPath($taskOptions['--baseline'])
            if(-not(Test-Path -LiteralPath $taskBaseline -PathType Leaf)-or(Get-Item -LiteralPath $taskBaseline).Length-gt524288){throw 'A bounded previous owned pipeline is required.'}
        }
        . (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
        $taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
        $env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
        $taskProduct=(Get-EngineCliProduct $taskRoot 'src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj' 'rendering-probe' 'Engine.Rendering.PipelineProbe').Products
        $taskRunArguments=@('--engine-root',$taskRoot,'--output',$taskOutput,'--shaders',$taskShaders,'--probe',$taskProbe)
        if($taskCost){$taskRunArguments+=@('--baseline',$taskBaseline)}
        $taskEntry=if($taskCost){'probe-ssr-source-cost'}elseif($taskArguments[0]-ceq'ssr-temporal'){'probe-ssr-temporal'}elseif($taskArguments[0]-ceq'ssr-ggx'){'probe-ssr-ggx'}elseif($taskArguments[0]-ceq'lighting-residuals'){'probe-lighting-residuals'}elseif($taskArguments[0]-ceq'lighting-authoring'){'probe-lighting-authoring'}else{'probe-ssr-quality'}
        & $taskDotnet (Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll') $taskEntry @taskRunArguments
        exit $LASTEXITCODE
    }

    if($taskArguments.Count-ge1-and$taskArguments[0]-ceq'ssr-hybrid'){
        $taskUsage='Usage: eng/engine.ps1 render probe ssr-hybrid --output <new-directory> --shaders <fixed-directory> (GPU required)'
        $taskOptions=[Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
        for($taskIndex=1;$taskIndex-lt$taskArguments.Count;$taskIndex+=2){
            if($taskIndex+1-ge$taskArguments.Count-or$taskArguments[$taskIndex]-cnotin@('--output','--shaders')-or[string]::IsNullOrWhiteSpace($taskArguments[$taskIndex+1])-or-not$taskOptions.TryAdd($taskArguments[$taskIndex],$taskArguments[$taskIndex+1])){throw $taskUsage}
        }
        if($taskOptions.Count-ne2){throw $taskUsage}
        $taskOutput=[IO.Path]::GetFullPath($taskOptions['--output']);$taskShaders=[IO.Path]::GetFullPath($taskOptions['--shaders'])
        if(Test-Path -LiteralPath $taskOutput){throw 'Use a new SSR hybrid output directory.'}
        foreach($taskShader in @('forward.vert.spv','hdr.frag.spv','shadow.vert.spv','ui.vert.spv','ui.frag.spv','forward.frag.spv.reflection.json','effects.comp.spv')){
            if(-not(Test-Path -LiteralPath (Join-Path $taskShaders $taskShader) -PathType Leaf)){throw ('Missing fixed shader: '+$taskShader)}
        }
        . (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
        $taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
        $env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
        $taskProduct=(Get-EngineCliProduct $taskRoot 'src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj' 'rendering-probe' 'Engine.Rendering.PipelineProbe').Products
        & $taskDotnet (Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll') probe-ssr-hybrid --engine-root $taskRoot --output $taskOutput --shaders $taskShaders
        exit $LASTEXITCODE
    }
    if($taskArguments.Count-ge1-and$taskArguments[0]-ceq'depth-parallax'){
        $taskUsage='Usage: eng/engine.ps1 render probe depth-parallax --input <saved-pair-directory> --output <new-directory> [--shaders <fixed-directory> --gpu]'
        $taskOptions=[Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal);$taskGpu=$false
        for($taskIndex=1;$taskIndex-lt$taskArguments.Count;$taskIndex++){
            if($taskArguments[$taskIndex]-ceq'--gpu'){if($taskGpu){throw $taskUsage};$taskGpu=$true;continue}
            if($taskIndex+1-ge$taskArguments.Count-or$taskArguments[$taskIndex]-cnotin@('--input','--output','--shaders')-or[string]::IsNullOrWhiteSpace($taskArguments[$taskIndex+1])-or-not$taskOptions.TryAdd($taskArguments[$taskIndex],$taskArguments[++$taskIndex])){throw $taskUsage}
        }
        if(-not$taskOptions.ContainsKey('--input')-or-not$taskOptions.ContainsKey('--output')-or$taskGpu-ne$taskOptions.ContainsKey('--shaders')){throw $taskUsage}
        $taskInput=[IO.Path]::GetFullPath($taskOptions['--input']);$taskOutput=[IO.Path]::GetFullPath($taskOptions['--output'])
        if(Test-Path -LiteralPath $taskOutput){throw 'Use a new depth parallax output directory.'}
        foreach($taskFile in @('east.spb','east.spv','north.spb','north.spv')){
            $taskPath=Join-Path $taskInput $taskFile
            if(-not(Test-Path -LiteralPath $taskPath -PathType Leaf)-or(Get-Item -LiteralPath $taskPath).Length-lt48-or(Get-Item -LiteralPath $taskPath).Length-gt1048576){throw ('Missing or unbounded saved pair: '+$taskFile)}
        }
        if($taskGpu){
            $taskShaders=[IO.Path]::GetFullPath($taskOptions['--shaders'])
            foreach($taskShader in @('forward.vert.spv','hdr.frag.spv','shadow.vert.spv','ui.vert.spv','ui.frag.spv','forward.frag.spv.reflection.json','effects.comp.spv','finite-validation.comp.spv')){
                if(-not(Test-Path -LiteralPath (Join-Path $taskShaders $taskShader) -PathType Leaf)){throw ('Missing fixed shader: '+$taskShader)}
            }
        }
        . (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
        $taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
        $env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
        $taskProduct=(Get-EngineCliProduct $taskRoot 'src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj' 'rendering-probe' 'Engine.Rendering.PipelineProbe').Products
        $taskRun=@('probe-depth-parallax','--engine-root',$taskRoot,'--input',$taskInput,'--output',$taskOutput)
        if($taskGpu){$taskRun+=@('--shaders',$taskShaders,'--gpu')}
        & $taskDotnet (Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll') @taskRun
        exit $LASTEXITCODE
    }
    if($taskArguments.Count-ge1-and$taskArguments[0]-ceq'colour-decomposition'){
        $taskUsage='Usage: eng/engine.ps1 render probe colour-decomposition --input <asset.spb> --output <new-directory> --shaders <fixed-directory>'
        $taskOptions=[Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
        for($taskIndex=1;$taskIndex-lt$taskArguments.Count;$taskIndex+=2){
            if($taskIndex+1-ge$taskArguments.Count-or$taskArguments[$taskIndex]-cnotin@('--input','--output','--shaders')-or[string]::IsNullOrWhiteSpace($taskArguments[$taskIndex+1])-or-not$taskOptions.TryAdd($taskArguments[$taskIndex],$taskArguments[$taskIndex+1])){throw $taskUsage}
        }
        if($taskOptions.Count-ne$taskAllowed.Count){throw $taskUsage}
        $taskInput=[IO.Path]::GetFullPath($taskOptions['--input']);$taskOutput=[IO.Path]::GetFullPath($taskOptions['--output']);$taskShaders=[IO.Path]::GetFullPath($taskOptions['--shaders'])
        if(-not(Test-Path -LiteralPath $taskInput -PathType Leaf)-or(Get-Item -LiteralPath $taskInput).Length-lt48-or(Get-Item -LiteralPath $taskInput).Length-gt1048576){throw 'Input must be an existing bounded SPB1 asset.'}
        if(Test-Path -LiteralPath $taskOutput){throw 'Use a new colour decomposition output directory.'}
        foreach($taskShader in @('forward.vert.spv','hdr.frag.spv','shadow.vert.spv','ui.vert.spv','ui.frag.spv','forward.frag.spv.reflection.json','effects.comp.spv','finite-validation.comp.spv')){
            if(-not(Test-Path -LiteralPath (Join-Path $taskShaders $taskShader) -PathType Leaf)){throw ('Missing fixed shader: '+$taskShader)}
        }
        . (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
        $taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
        $env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
        $taskProduct=(Get-EngineCliProduct $taskRoot 'src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj' 'rendering-probe' 'Engine.Rendering.PipelineProbe').Products
        & $taskDotnet (Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll') probe-colour-decomposition --engine-root $taskRoot --input $taskInput --output $taskOutput --shaders $taskShaders
        exit $LASTEXITCODE
    }
    if($taskArguments.Count-ge1-and$taskArguments[0]-cin@('reflection-quality','reflection-placement')){
        $taskProgramCommand=if($taskArguments[0]-ceq'reflection-placement'){'probe-reflection-placement'}else{'probe-reflection-quality'}
        $taskUsage='Usage: eng/engine.ps1 render probe '+$taskArguments[0]+' --output <new-directory> [--shaders <fixed-directory> --gpu]'
        $taskOptions=[Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal);$taskGpu=$false
        for($taskIndex=1;$taskIndex-lt$taskArguments.Count;$taskIndex++){
            if($taskArguments[$taskIndex]-ceq'--gpu'){
                if($taskGpu){throw $taskUsage};$taskGpu=$true;continue
            }
            if($taskIndex+1-ge$taskArguments.Count-or$taskArguments[$taskIndex]-cnotin@('--output','--shaders')-or[string]::IsNullOrWhiteSpace($taskArguments[$taskIndex+1])-or-not$taskOptions.TryAdd($taskArguments[$taskIndex],$taskArguments[++$taskIndex])){throw $taskUsage}
        }
        if(-not$taskOptions.ContainsKey('--output')-or$taskGpu-ne$taskOptions.ContainsKey('--shaders')){throw $taskUsage}
        $taskOutput=[IO.Path]::GetFullPath($taskOptions['--output']);if(Test-Path -LiteralPath $taskOutput){throw 'Use a new reflection quality output directory.'}
        if($taskGpu){
            $taskShaders=[IO.Path]::GetFullPath($taskOptions['--shaders'])
            foreach($taskShader in @('forward.vert.spv','hdr.frag.spv','shadow.vert.spv','ui.vert.spv','ui.frag.spv','forward.frag.spv.reflection.json','effects.comp.spv','finite-validation.comp.spv')){
                if(-not(Test-Path -LiteralPath (Join-Path $taskShaders $taskShader) -PathType Leaf)){throw ('Missing fixed shader: '+$taskShader)}
            }
        }
        . (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
        $taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
        $env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
        $taskProduct=(Get-EngineCliProduct $taskRoot 'src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj' 'rendering-probe' 'Engine.Rendering.PipelineProbe').Products
        $taskRun=@($taskProgramCommand,'--engine-root',$taskRoot,'--output',$taskOutput)
        if($taskGpu){$taskRun+=@('--shaders',[IO.Path]::GetFullPath($taskOptions['--shaders']),'--gpu')}
        & $taskDotnet (Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll') @taskRun
        exit $LASTEXITCODE
    }
    $taskUsage='Usage: eng/engine.ps1 render probe inspect --input <asset.spb> --output <new-directory>'
    if($taskArguments.Count-ne5-or$taskArguments[0]-cne'inspect'){throw $taskUsage}
    $taskOptions=[Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    for($taskIndex=1;$taskIndex-lt$taskArguments.Count;$taskIndex+=2){
        if($taskArguments[$taskIndex]-cnotin@('--input','--output')-or[string]::IsNullOrWhiteSpace($taskArguments[$taskIndex+1])-or-not$taskOptions.TryAdd($taskArguments[$taskIndex],$taskArguments[$taskIndex+1])){throw $taskUsage}
    }
    if($taskOptions.Count-ne2){throw $taskUsage}
    $taskInput=[IO.Path]::GetFullPath($taskOptions['--input']);$taskOutput=[IO.Path]::GetFullPath($taskOptions['--output'])
    if(-not(Test-Path -LiteralPath $taskInput -PathType Leaf)){throw 'Probe input must be an existing SPB1 file.'}
    if((Get-Item -LiteralPath $taskInput).Length-lt48-or(Get-Item -LiteralPath $taskInput).Length-gt1048576){throw 'Probe input must be 48 bytes through 1MiB.'}
    if(Test-Path -LiteralPath $taskOutput){throw 'Use a new probe inspection output directory.'}
    . (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
    $taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
    $env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
    $taskProduct=(Get-EngineCliProduct $taskRoot 'src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj' 'rendering-probe' 'Engine.Rendering.PipelineProbe').Products
    & $taskDotnet (Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll') probe-asset-inspect --input $taskInput --output $taskOutput
    exit $LASTEXITCODE
}catch{[Console]::Error.WriteLine($_.Exception.Message);exit 1}
