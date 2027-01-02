# J26: third-party notices of the binary SDK and of the game products made with it.
# - notices/<package>-<version>/: libnode (Node.js and its bundled components, v8-jsi's license; the engine's build, J27,
#   shipped in packages/) and the native shaderc (Apache-2.0, fetched from nuget.org by JS games), taken from the
#   packages restored for the JS build.
# - notices/product/engine.txt and js.txt: the THIRD-PARTY-NOTICES.txt every game product gets (build/Engine.BinarySdk.props
#   copies the set named by EngineProductNotices; build/js.props selects js). Only the parts a product of that family
#   contains: the engine DLLs and what they embed, Silk.NET, .NET (the apphost, and the runtime in NativeAOT), and for JS
#   games three.js r174, libnode, the Node-API binding and shaderc.
# - THIRD-PARTY-NOTICES.md: the list (part, license, where in the SDK, which products carry it).
# Dot-sourced by eng/export-binary-sdk.ps1 after the other notices are copied (Copy-SdkFile, Write-SdkText, $taskRoot,
# $script:SdkOutput, $env:NUGET_PACKAGES).

$script:SdkNoticePackages=@(
    @{Name='engine.libnode.win-x64';Version='26.15.0-pc.1';Files=@('LICENSE','LICENSE.v8-jsi.txt','README.md','engine.libnode.win-x64.nuspec')},
    @{Name='silk.net.shaderc.native';Version='2.23.0';Files=@('silk.net.shaderc.native.nuspec')}
)

function Get-SdkNoticeText([string]$Relative){
    # 'repo:' names a file of the source checkout (a notice the SDK does not carry under notices/ otherwise).
    $path=if($Relative.StartsWith('repo:')){Join-Path $taskRoot $Relative.Substring(5)}else{Join-Path $script:SdkOutput $Relative}
    if(-not(Test-Path -LiteralPath $path)){throw "SDK_NOTICE_MISSING: $Relative"}
    return ([IO.File]::ReadAllText($path)).Replace("`r`n","`n").TrimEnd()
}

function Export-SdkNotices([string]$RuntimeVersion){
    foreach($package in $script:SdkNoticePackages){
        $root=Join-Path $env:NUGET_PACKAGES ($package.Name+'/'+$package.Version)
        foreach($name in $package.Files){
            $source=Join-Path $root $name
            if(-not(Test-Path -LiteralPath $source)){throw "SDK_NOTICE_PACKAGE: $($package.Name) $($package.Version) has no $name in $root (restore the JS build first)."}
            $relative='notices/'+$package.Name+'-'+$package.Version+'/'+$name
            # J27: libnode is in packages/, so the package loop of the export already copied its LICENSE* and nuspec.
            if(Test-Path -LiteralPath (Join-Path $script:SdkOutput $relative)){continue}
            Copy-SdkFile $source $relative
        }
    }
    # The nuspec names Apache-2.0 without carrying the text; the text is the one three.js ships for its decoders.
    Copy-SdkFile (Join-Path $taskRoot 'third_party/three/r174/examples/jsm/libs/Apache-2.0.txt') 'notices/silk.net.shaderc.native-2.23.0/Apache-2.0.txt'
    $nodeApiMit=@'
MIT License

Copyright (c) Microsoft Corporation.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
'@
    # The package states MIT (nuspec) without a license file: the text above, with the nuspec's copyright line.
    Write-SdkText 'notices/microsoft.javascript.nodeapi-0.9.47/LICENSE.txt' ($nodeApiMit.Replace("`r`n","`n"))
    # DependencyModel and PlatformAbstractions: the package notices above (LICENSE.TXT, THIRD-PARTY-NOTICES.TXT) already carry them.

    # FSR 1, NIS and FSR 2 (js-three): the surface cook export copies the same notices; copy them here when it has not.
    foreach($spatial in 'amd-fidelityfx-fsr1-1.0.2','nvidia-image-scaling-1.0.3','amd-fidelityfx-fsr2-2.2.1'){
        if(-not(Test-Path -LiteralPath (Join-Path $script:SdkOutput "notices/$spatial/LICENSE.md"))){Copy-SdkFile (Join-Path $taskRoot "third_party/$spatial/LICENSE.md") "notices/$spatial/LICENSE.md"}
    }
    $runtime="notices/microsoft.netcore.app.runtime.win-x64-$RuntimeVersion"
    # Parts of a product: [title, license, what in the product, notice files (SDK-relative)].
    $engine=@(
        @('The engine (Engine.*.dll, or compiled into a NativeAOT exe)','MIT','Engine.*.dll',@('LICENSE')),
        @('Lato font (embedded in Engine.Rendering)','SIL Open Font License 1.1','Engine.Rendering',@('notices/lato/OFL.txt')),
        @('three.js r187 LTC area-light tables (embedded in Engine.Rendering)','MIT','Engine.Rendering',@('notices/three-r187/LICENSE.txt')),
        @('Silk.NET 2.23.0','MIT','Silk.NET.*.dll',@('notices/silk.net-2.23.0/LICENSE.md')),
        @('Microsoft.Extensions.DependencyModel 9.0.9 and Microsoft.DotNet.PlatformAbstractions 3.1.6','MIT','Microsoft.Extensions.DependencyModel.dll, Microsoft.DotNet.PlatformAbstractions.dll',@('notices/microsoft.extensions.dependencymodel-9.0.9/LICENSE.TXT')),
        @(".NET $RuntimeVersion (the exe host; in NativeAOT also the runtime)",'MIT, with third-party notices','<game>.exe',@("$runtime/LICENSE.TXT","$runtime/THIRD-PARTY-NOTICES.TXT"))
    )
    # The scene-window family's shader set (game-three and the C# templates) has the FSR 1 and NIS upscale passes.
    $native=@(
        @('AMD FidelityFX Super Resolution 1 (compiled into shaders/fsr1-upscale.comp.spv and shaders/fsr1-compact.comp.spv)','MIT','shaders/fsr1-upscale.comp.spv',@('notices/amd-fidelityfx-fsr1-1.0.2/LICENSE.md')),
        @('NVIDIA Image Scaling (compiled into shaders/nis-upscale.comp.spv)','MIT','shaders/nis-upscale.comp.spv',@('notices/nvidia-image-scaling-1.0.3/LICENSE.md'))
    )
    $js=@(
        @('AMD FidelityFX Super Resolution 1 (inside Engine.Rendering.WebGL2.dll)','MIT','Engine.Rendering.WebGL2',@('notices/amd-fidelityfx-fsr1-1.0.2/LICENSE.md')),
        @('AMD FidelityFX Super Resolution 2 (shader sources embedded in Engine.Rendering.WebGL2)','MIT','Engine.Rendering.WebGL2',@('notices/amd-fidelityfx-fsr2-2.2.1/LICENSE.md')),
        @('three.js r174','MIT','node_modules/three',@('js/three/r174/LICENSE')),
        @('Libraries shipped with three.js r174 (Draco, Basis Universal, Chevrotain: Apache-2.0; potpack: ISC; zstd: BSD; the others: MIT)','see the list','node_modules/three/examples/jsm/libs',@('js/three/r174/examples/jsm/libs/LICENSES.md','js/three/r174/examples/jsm/libs/Apache-2.0.txt')),
        @('Node.js 26.15.0 (libnode, built from microsoft/v8-jsi with V8 pointer compression: Engine.LibNode.win-x64 26.15.0-pc.1) with V8, ICU, OpenSSL, libuv and its other bundled components','Node.js license (MIT and the bundled components'' licenses) and v8-jsi''s MIT license','libnode.dll',@('notices/engine.libnode.win-x64-26.15.0-pc.1/LICENSE','notices/engine.libnode.win-x64-26.15.0-pc.1/LICENSE.v8-jsi.txt')),
        @('Microsoft.JavaScript.NodeApi 0.9.47','MIT','Microsoft.JavaScript.NodeApi.dll',@('notices/microsoft.javascript.nodeapi-0.9.47/LICENSE.txt')),
        @('shaderc (Silk.NET.Shaderc.Native 2.23.0)','Apache-2.0','shaderc_shared.dll',@('notices/silk.net.shaderc.native-2.23.0/Apache-2.0.txt'))
    )
    foreach($set in @(@{Name='engine';Parts=$engine+$native},@{Name='js';Parts=$engine+$js})){
        $b=[Text.StringBuilder]::new()
        $null=$b.Append("THIRD-PARTY SOFTWARE NOTICES`n`nThis program contains the following parts. Their licenses follow the list.`n`n")
        $i=0
        foreach($part in $set.Parts){$i++;$null=$b.Append("$i. $($part[0])`n   License: $($part[1])`n   In this program: $($part[2])`n")}
        if($set.Name -eq 'js'){$null=$b.Append("`nThe npm packages a game imports are listed with their licenses in node_modules/packages.json; their license files are in their folders. A game with its own node_modules/three ships that instead of three.js r174.`n")}
        $i=0
        foreach($part in $set.Parts){
            $i++
            foreach($file in $part[3]){
                $null=$b.Append("`n`n==============================================================================`n$i. $($part[0])`n($([IO.Path]::GetFileName($file)))`n==============================================================================`n`n")
                $null=$b.Append((Get-SdkNoticeText $file)).Append("`n")
            }
        }
        Write-SdkText ('notices/product/'+$set.Name+'.txt') $b.ToString()
    }

    $md=[Text.StringBuilder]::new()
    $null=$md.Append(@"
# Third-party notices

Every game product gets a ``THIRD-PARTY-NOTICES.txt`` beside its exe with the parts below that it contains
(``notices/product/js.txt`` for js-three, js-ecs and js-ecs-fast, ``engine.txt`` for the C# templates). Ship it with the game.
``<EngineProductNotices>none</EngineProductNotices>`` in the game project leaves it out (then provide the notices yourself).

## In game products

| Part | License | In the product | Notice in this SDK | Products |
| --- | --- | --- | --- | --- |

"@)
    foreach($part in $engine){$null=$md.Append("| $($part[0]) | $($part[1]) | ``$($part[2])`` | $(($part[3]|ForEach-Object{'`'+$_+'`'}) -join ', ') | all |`n")}
    foreach($part in $native){$null=$md.Append("| $($part[0]) | $($part[1]) | ``$($part[2])`` | ``$($part[3][0])`` | C# templates (game-three, scene-*, ...) |`n")}
    foreach($part in $js){$null=$md.Append("| $($part[0]) | $($part[1]) | ``$($part[2])`` | $(($part[3]|ForEach-Object{'`'+$_+'`'}) -join ', ') | JS templates |`n")}
    $null=$md.Append(@"

libnode is the engine's own build (``packages/engine.libnode.win-x64.26.15.0-pc.1.nupkg``; how it is built:
``notices/engine.libnode.win-x64-26.15.0-pc.1/README.md``). The native shaderc is not in ``packages/``: a JS game's
restore fetches it from nuget.org. Its notice is here because products contain it. The native shaderc package names Apache-2.0 without carrying upstream notices of the
projects inside ``shaderc_shared.dll`` (glslang, SPIRV-Tools); see https://github.com/google/shaderc.

## Only in this SDK (development tools)

| Part | License | Where |
| --- | --- | --- |
| .NET SDK 10.0.403 parts (Roslyn and its satellites) | MIT, with third-party notices | ``notices/dotnet/`` |
| NuGet packages in ``packages/`` (.NET runtime packs, ILCompiler, Windows SDK C++ headers, Silk.NET, ...) | their own | ``notices/<package>-<version>/`` |
| TypeScript 5.7.3 (``tools/compute/typescript.js`` and ``tools/typescript/``) and the library types of 5.9.3 | Apache-2.0, with third-party notices | ``notices/typescript-5.7.3/`` |
| @types/three 0.174.0 (``tools/typescript/``: the check of types) | MIT | ``notices/types-three-0.174.0/`` |
| Slang shader compiler (shader cook and development worker) | see its license | ``notices/slang/LICENSE`` |

## Sample assets

| Asset | License | Where |
| --- | --- | --- |
| Fox (Khronos glTF Sample Assets) | CC0 1.0 (model) and CC BY 4.0 (rigging, animation, conversion) | ``examples/three-gltf/assets/``, ``templates/scene-animation-*/Content/`` (licenses beside it) |
| Cesium Man (Khronos glTF Sample Assets) | CC BY 4.0, and the Cesium logo under Cesium's Legal Mark terms | ``templates/scene-skeletal/Content/`` (not in the distribution package: see docs/distribution.md) |
| checker.png | made for this SDK (engine license) | ``examples/three-texture/assets/`` |
"@)
    Write-SdkText 'THIRD-PARTY-NOTICES.md' $md.ToString()
}
