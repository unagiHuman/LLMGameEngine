# Shared by build-game and run-game; no engine source is used.
function Test-GameDelivery([string]$Game) {
    # Only the reserved, SDK-managed child is output. A folder of source files
    # with the same name must not silently disappear from the input set.
    $marker=Join-Path $Game 'deliverables/delivery.json'
    if(![IO.File]::Exists($marker)){return $false}
    try{return (Get-Content -LiteralPath $marker -Raw | ConvertFrom-Json).receiptKind -ceq 'sdk-delivery-v1'}
    catch{return $false}
}
function Get-SkeletonHostRecovery {
    'Create a fresh game-skeleton with the pinned SDK, start its standard host, and move game code to GameRules.cs and shader declarations to AuthorShaders. For the custom host, use build-game.ps1 and its product capture or launch workflow. See docs/fast-edit-and-delivery.md#custom-product-hosts.'
}
function Find-SkeletonCodeWord([string]$Source, [string]$Pattern, [int]$Offset=0) {
    # PowerShell 7 ships Roslyn. Parse interpolations as code, and scan inactive
    # #if branches as well so the checks are independent of the build symbols.
    $tree=[Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($Source,$null,'',$null,[Threading.CancellationToken]::None)
    $root=$tree.GetRoot()
    foreach($token in $root.DescendantTokens($null,$false)){
        if($token.RawKind -eq [Microsoft.CodeAnalysis.CSharp.SyntaxKind]::IdentifierToken -and $token.ValueText -match $Pattern){
            return @{word=$token.Text;offset=$Offset+$token.SpanStart}
        }
    }
    foreach($trivia in $root.DescendantTrivia($null,$false)){
        if($trivia.RawKind -eq [Microsoft.CodeAnalysis.CSharp.SyntaxKind]::DisabledTextTrivia){
            $match=Find-SkeletonCodeWord $trivia.ToString() $Pattern ($Offset+$trivia.SpanStart)
            if($match){return $match}
        }
    }
}
function Format-SkeletonCodeLocation([string]$File, [string]$Source, [int]$Offset) {
    $line=1+[regex]::Matches($Source.Substring(0,$Offset),"`r`n|`r|`n").Count
    $column=if($Offset -eq 0){1}else{$Offset-[Math]::Max($Source.LastIndexOf("`n",$Offset-1),$Source.LastIndexOf("`r",$Offset-1))}
    '{0}:{1}:{2}' -f $File,$line,$column
}
function Assert-SkeletonFixedShaders([string]$Game, [string]$Sdk, [string]$TemplateDirectory='', [IO.FileInfo[]]$InputFiles) {
    $hasDelivery=Test-GameDelivery $Game
    if(-not $PSBoundParameters.ContainsKey('InputFiles')){$InputFiles=Get-ChildItem -LiteralPath $Game -File -Recurse -Force}
    # A game-three game keeps the SDK-owned ThreeSceneRules.cs byte-identical; its author code in
    # AuthorShaders uses Engine.Three names such as THREE.ShaderMaterial, which the bridge check would match.
    $threeAdapter=Join-Path $Sdk 'templates/game-three/ThreeSceneRules.cs'
    $sourceTemplate=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../assets/templates/game-skeleton'))
    if($TemplateDirectory -and [IO.Path]::GetFullPath($TemplateDirectory) -ieq $sourceTemplate){
        $sourceAdapter=Join-Path $PSScriptRoot 'examples/three-host/ThreeSceneRules.cs'
        if([IO.File]::Exists($sourceAdapter)){$threeAdapter=$sourceAdapter}
    }
    $threeRules=Join-Path $Game 'ThreeSceneRules.cs'
    $threeGame=$false
    if([IO.File]::Exists($threeAdapter) -and [IO.File]::Exists($threeRules)){
        $adapterHash=(Get-FileHash -LiteralPath $threeRules).Hash
        $threeGame=$adapterHash -ceq (Get-FileHash -LiteralPath $threeAdapter).Hash -or
            $adapterHash -cin @('5756E5E8BBE44EA6EDC716D35ACA0D828FE34D5F25F9D11EDEB791FFEBD3D49B',
                'B9C9645F006C7FBADFE8D756ED08AEBE31B91581212117BB3C5A4EAB633DB656',
                '915D61DB25EC7C5A4AF72B6D350031AB9E41CEC5C28D8C0D4781FF2A2C9646C9',
                'BE573D844AA111BA5A0FA6D27F2B10F29F9F34D2D083440F027E65C7EBC324DE',
                '499105A69FD9D5646BFC6F1697D6E3E340C202D5A2984C26CE37BD4CC1C3F70B',
                '688C53569DAE3BBD902F4D8FAFC800052ED234E5AFB8E251EA526AE3E62F5D95')
    }
    foreach($file in $InputFiles){
        $relative=[IO.Path]::GetRelativePath($Game,$file.FullName).Replace('\','/')
        if($hasDelivery -and $relative -match '^deliverables/'){continue}
        if($relative -match '^(work|reference)/'){continue}
        if($relative -match '(^|/)(bin|obj|\.git|\.build|\.runs|\.cache)(/|$)'){continue}
        if($file.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'GAME_PRODUCT_SOURCE_LINK'}
        if($file.Extension -imatch '^\.(slang|hlsl|glsl|wgsl|spv|material)$' -or $file.Name -imatch '(^|[-_.])(plan|scene|material)\.json$' -or $relative -imatch '(^|/)(shaders|materials|render-plans)(/|$)'){
            throw "GAME_DEV_RENDER_PLAN_FORMAT: $relative is an external shader or render-plan input. $(Get-SkeletonHostRecovery)"
        }
        if($file.Extension -ine '.cs'){continue}
        $source=[IO.File]::ReadAllText($file.FullName)
        $externalTypes='^(ShaderDevelopmentCooker|MaterialShaderAuthoring|RenderSceneDocument|ShaderProgram)$'
        $bridgeTypes='^(Shader\w*|MaterialShader\w*|MaterialProgram\w*|Spirv\w*|Render\w*Plan)$'
        $pattern=if($relative -cin @('GameShell.cs','Program.cs')){$externalTypes}else{"$externalTypes|$bridgeTypes"}
        $word=Find-SkeletonCodeWord $source $pattern
        if(-not $word){continue}
        if($word.word -match $externalTypes){
            $location=Format-SkeletonCodeLocation $relative $source $word.offset
            throw "GAME_DEV_RENDER_PLAN_FORMAT: $location contains '$($word.word)', a shader or render-plan type outside the standard development adapter. $(Get-SkeletonHostRecovery)"
        }
        if($threeGame -and ($relative -ceq 'ThreeSceneRules.cs' -or $relative.StartsWith('AuthorShaders/',[StringComparison]::Ordinal))){continue}
        if($relative -cnotin @('GameShell.cs','Program.cs')){
            # Only the SDK-owned, byte-identical adapter may contain the bridge's shader types.
            $template=if($TemplateDirectory){Join-Path $TemplateDirectory 'SceneDraw.cs.template'}else{Join-Path $Sdk 'templates/game-skeleton/SceneDraw.cs.template'}
            if($relative -cne 'SceneDraw.cs' -or -not [IO.File]::Exists($template) -or
                (Get-FileHash -LiteralPath $file.FullName).Hash -cnotin @((Get-FileHash -LiteralPath $template).Hash,
                    '2894BF3BAB905128DB4B201E9B6582613E551CB18F8E29F223B3EAE062B8042B',
                    '0D6697086E6F632F7676946A8BEC84ACA75B17C1CFC85715B68FEC08454DE9BA',
                    '4A54826C678A269A5655E04E67AA919B60501B7F484A248EFA62C3D55B02E5D0')){
                $location=Format-SkeletonCodeLocation $relative $source $word.offset
                throw "GAME_DEV_RENDER_PLAN_FORMAT: $location contains '$($word.word)', which is reserved for the standard shader adapter in a development session. $(Get-SkeletonHostRecovery)"
            }
        }
    }
}
function Get-SkeletonCanonicalHost([string]$Actual,[string]$Expected,[string]$Kind) {
    $begin='// SKELETON_HOT_'+$Kind+'_BEGIN';$end='// SKELETON_HOT_'+$Kind+'_END'
    $a=$Actual.IndexOf($begin,[StringComparison]::Ordinal);$b=$Actual.IndexOf($end,[StringComparison]::Ordinal)
    $x=$Expected.IndexOf($begin,[StringComparison]::Ordinal);$y=$Expected.IndexOf($end,[StringComparison]::Ordinal)
    if($a -lt 0 -and $b -lt 0){return $Actual}
    if($a -lt 0 -or $b -lt ($a+$begin.Length) -or $x -lt 0 -or $y -lt ($x+$begin.Length) -or
        $Actual.IndexOf($begin,$a+$begin.Length,[StringComparison]::Ordinal) -ge 0 -or
        $Actual.IndexOf($end,$b+$end.Length,[StringComparison]::Ordinal) -ge 0){throw 'GAME_DEV_HOST_POLICY_MARKER'}
    $body=$Actual.Substring($a+$begin.Length,$b-$a-$begin.Length)
    # Prevent the editable text from changing the enclosing preprocessor or lexical scope.
    if($body.Contains('#') -or $body.Contains('/*') -or $body.Contains('*/') -or $body.Contains('@"') -or $body.Contains('"""')){throw 'GAME_DEV_HOST_POLICY_SYNTAX'}
    $word=Find-SkeletonCodeWord $body '^(Shader\w*|MaterialShader\w*|MaterialProgram\w*|Spirv\w*|Render\w*Plan)$'
    if($word){
        $hostFile=if($Kind -ceq 'PROGRAM'){'Program.cs'}else{'GameShell.cs'}
        $location=Format-SkeletonCodeLocation $hostFile $Actual ($a+$begin.Length+$word.offset)
        throw "GAME_DEV_RENDER_PLAN_FORMAT: $location contains '$($word.word)' in its $Kind policy region. $(Get-SkeletonHostRecovery)"
    }
    return $Actual.Substring(0,$a+$begin.Length)+$Expected.Substring($x+$begin.Length,$y-$x-$begin.Length)+$Actual.Substring($b)
}
function Assert-SkeletonFixedHost([string]$Game,[string]$Sdk,[string]$TemplateDirectory='', [switch]$PassThru) {
    # Published host, shared-declaration host and their integration. Keep exact pairs.
    $beforeSwap=@{
        # Standard host before capture seek (CaptureSeekFrames). Use the current development host for the command.
        'd29f9d1730b0e15bd5663598b629071f4686db24c1606f776604ad32974a0dc4'='0f0d08b84c28d71e1a8e5367ae0b0ff268ec31907b986269aa7266459b357b0a'
        # Standard host before pixel inspection. Use the current development host for the command.
        '0939a084300062bc647331d1d9e9dd8f71e216f357da12e9fc31bb4305ca6e92'='f707ae1a3f7e975262b2ac4f257d6d3f6437c47ed4228d119e2a6783bb54931c'
        # Last standard host before incomplete capture detection.
        '134a8327cce68b8db8806395db169ccb3f5544cad4c29d9c473a959f22d8d6ca'='f707ae1a3f7e975262b2ac4f257d6d3f6437c47ed4228d119e2a6783bb54931c'
        '66057839576f0745c0a79342b5128a0f2133bed5f78fe8b2fb0abdc9b888add5'='c07ab836037995361bed04c4d8a1940cbff1f89ad552bffdcfd75b769510ab7d'
        '399d62ef0dc107f855aff7c910045fb268400984e71d45044d8dea0ab7dd4840'='90a91e8cb63259ea58addaca5c3fe9a5acf5fe2766f50c19a0c4d439d2b47846'
        '6ce5e7f39f95378253d7f7f328d8a29e135b7292158d463c44b47f0914609da5'='ef674408dbbc73026e7bb04d27c7d99f951176e13fcca8e9d073a110ce4b4cf6'
        'de1ac0f36b3edcdb07e4c3e15219dd289720016adeb71977dbc773cc3eda71e7'='72c872eedcbe8160a54c39e051488fd638cea447c659d972174d11b6a6a0b2a0'
        # Standard host before rejected-frame reporting (GAME_RENDER_REJECTED). Use the current development host for the command.
        'daa0d7462a691a933a58633502fd2a97100d349c87e2a5b8c3265d0239a86e41'='cae383a0914ffa4684902142338c81ceeee8bf931f1b768b40fd3635376049fc'
    }
    $hostPair=@{}
    # The last host before allocation sampling needs the new development Program.
    $beforeAllocationStats=$true
    $beforeLiveHud=$true
    $beforeLiveHudHashes=@{'Program.cs'='c737456636c3a675b73c1c385c0e6fb7dc1fa95b00f954966e26a763b711837b';'GameShell.cs'='cf791926797e8357c9f8589672df6c57764de87810b2f03fb5f8dd1bcc751d91'}
    $beforeAllocationStatsHashes=@{'Program.cs'='594735b7828adb861d4718d868c832bd3618c3038479aa74635aef0d5877369f';'GameShell.cs'='cf791926797e8357c9f8589672df6c57764de87810b2f03fb5f8dd1bcc751d91'}
    $beforeWindowResolution=$true
    $beforeWindowResolutionHashes=@{'Program.cs'='3472bba80559c552320ead95021d22e0dfd4d4cabf49f1d8ba4ab917f031f9a3';'GameShell.cs'='471e7708930f723fa7550b3f2dc94a6138096e49b3fbc025b0bb13428b31b277'}
    $current=$true;$preRelease=$true;$previousSession=$true;$legacy=$true;$stage1=$true;$stage3Timing=$true;$stage3Resize=$true;$stage3Prewarm=$true;$stage3Focus=$true;$stage3Resolution=$true
    $preReleaseHashes=@{'Program.cs'='7854cc352e45c324ba1be94fffe02975c6da13f65aa122d62ea279a10408cc1e';'GameShell.cs'='7e9f0b6cf8f8fe63c93c21b5191f412e19dd843d530cf9126b4ab51c8997b069'}
    $previousSessionHashes=@{'Program.cs'='97f07bd27d82b87b0c4c8f7dc72eb3d7f5920b39985e165af782b362f628e74e';'GameShell.cs'='7e9f0b6cf8f8fe63c93c21b5191f412e19dd843d530cf9126b4ab51c8997b069'}
    # Exact normalized bytes of the pre-split skeleton host distributed in SDK
    # 20261113-070250-1b7f987. A matching pair remains eligible for process swap.
    $legacyHashes=@{'Program.cs'='9b345c7e52e5b27b7ccade91ed420b753c3ae31a4597bd5aecb88ba4d2715947';'GameShell.cs'='d500484e8df5e35b0bb066e5ff97475ec2b34805ccfa204796f295bd69af8f9a'}
    # Preserve exact earlier generated host pairs; do not accept mixed or edited hosts.
    $stage1Hashes=@{'Program.cs'='92cfc269cd7b3a65a8ffb155c682f3851b4a5b1c1e8263744d77a4a460fc2a95';'GameShell.cs'='d65b306df97f2e1230eae051582c4e5f6580fa3b15bd6840a8a22caca046888f'}
    $stage3TimingHashes=@{'Program.cs'='f2addd10cffa0944524560ffb5b26db88ddfe18f8b5b89eb992c8ea82d3c486c';'GameShell.cs'='1258c17d6aea10ab5b673ccfc125283b664861375745582131cae47f02d5872e'}
    $stage3ResizeHashes=@{'Program.cs'='59628ba123c200fd1592f4c782c3e6579e2c78b687ef399096d45d43ac2152e2';'GameShell.cs'='1258c17d6aea10ab5b673ccfc125283b664861375745582131cae47f02d5872e'}
    $stage3PrewarmHashes=@{'Program.cs'='24835a18b95461d6050b6b432160f9cd1e3189a25ee3a6b17fc16b954b131f31';'GameShell.cs'='1258c17d6aea10ab5b673ccfc125283b664861375745582131cae47f02d5872e'}
    $stage3FocusHashes=@{'Program.cs'='ecd69d0f0e5fa0242bf8de0c3bd88862c7b99edcd764bb8cb8c8bf5ced621302';'GameShell.cs'='1258c17d6aea10ab5b673ccfc125283b664861375745582131cae47f02d5872e'}
    $stage3ResolutionHashes=@{'Program.cs'='e15f0a8cd418a74431f9d0684bc40f3933572ea11e900c890bbb7731385407d3';'GameShell.cs'='1065c50dbfbc8c8c4673658879f1bbe54a266a21c2c21c8cc52117b278d9f66a'}
    $session1bHashes=@{'Program.cs'='05126ff76cc6c7c527904a8cd4c402fd3cad2e0eb0ae269551ec8feff4aadb60';'GameShell.cs'='e5ec123d0c4efd1b9ae6d18ee90dcf24275de0203d27da5952f157116317f2e9'}
    $session1cHashes=@{'Program.cs'='5a3c891fdd22482f183d437aacf34154c51dfe397c30f9b0bd5ceb84d9393de1';'GameShell.cs'='e5e47dd345d0ffd48998b93be8a247cfcd627dcc28239e68cb5942d98716dc09'}
    $beforeD1Hashes=@{'Program.cs'='b98aa5e36e3ca938a5099c4a24c6b4f7c39953e4d5db483e4968e6fc8f56970f';'GameShell.cs'='08fc514ad64fb4ba5adcd63a315ee5df1a31bfa7b12edd8c481ae28774e39747'}
    # Preserve the last shipped host pair and its checked host-policy regions.
    $beforeFrameSampleHashes=@{'Program.cs'='7c11008b3daea6b13da2bf48a39a05d2874ed1c249fbf405299124dc1ba00cc2';'GameShell.cs'='819e9582ad24b02c87aded97d0cc0011f724d854a60aa1034f446712b02027a4'}
    $beforeHdrColorHashes=@{'Program.cs'='af9fc19044cc85002625ba46ee571b527ed9b57a9bf9a122667342c533771022';'GameShell.cs'='e20c8dc4e43b8ca233a35f64bb48c54f8a5a8af3fd7a606b19751d3225ef31f0'}
    $beforeHdrColor=$true
    # Both releases used the same GameShell. Their Program differs only in the
    # frame pacing fields. A development build can use the current Program.
    $beforeStartupSplit=$true
    $beforeStartupSplitHashes=@{'Program.cs'='0ba7e8f806a7c17f8fac0e5bbf49faaa709bdad253ed5a4f34b343292eb15744';'GameShell.cs'='2edfd7a1e694e5c7b7d61c23fed6fbfa43a58401ab841e395b11189ad4d27098'}
    $beforeParallelStartup=$true
    $beforeParallelStartupHashes=@{'Program.cs'='edb5a5b7c2fbb746442a94dbd925d76a7cb3413af9a4c78f5500100b741be249';'GameShell.cs'='c05fa66d2a017237cfdd911f6f26dc6b32b2766605204ed34f7859c3abf918ce'}
    $beforeProductTiming=$true
    $beforeProductTimingHashes=@{'Program.cs'='521488c27f3b344bce66ef8695aaca233dfe49fe915970d803f8a30b23414ec5';'GameShell.cs'='d2a7147859de290811573be74d48ec57f5dd3dd411af7dfb700b024648971ce4'}
    $beforeStartPresentMode=$true
    $beforeStartPresentModeHashes=@{'Program.cs'='c0e3f9510c9980e5276f16216eb549ff1a0352848b227d60eb6a671a14707177';'GameShell.cs'='471e7708930f723fa7550b3f2dc94a6138096e49b3fbc025b0bb13428b31b277'}
    $beforeCaptureReview=$true
    $beforeCaptureReviewHashes=@{'Program.cs'='3472bba80559c552320ead95021d22e0dfd4d4cabf49f1d8ba4ab917f031f9a3';'GameShell.cs'='471e7708930f723fa7550b3f2dc94a6138096e49b3fbc025b0bb13428b31b277'}
    $beforePrivateCombined=$true
    $beforePrivateCombinedHashes=@{'Program.cs'='3472bba80559c552320ead95021d22e0dfd4d4cabf49f1d8ba4ab917f031f9a3';'GameShell.cs'=$beforeStartPresentModeHashes['GameShell.cs']}
    # DS1-generated games also need the current host to restore combined method deltas.
    $privateCombined=$true
    $beforeThreeAssets=$true
    $beforeThreeAssetsHashes=@{'Program.cs'='918c16b21bddf1f657c520a95f01e16007b10fb0a4514a6b910c71f51b571f1a';'GameShell.cs'='4bf669e5254de43a3eff24b1a0bc1a0474667c82450527339693b635509d7f86'}
    $beforeThreeDevice=$true
    $beforeThreeDeviceHashes=@{'Program.cs'='75d0f26b1bf5f7de31a2fe95846a2f843e94052b3d04f10ea6e353ea672df045';'GameShell.cs'='81e3657cb6e82cbb32a207336691a0b33dc8134f8acb6f0b73e632c340c3db36'}
    $beforeThreePresentation=$true
    $beforeThreePresentationHashes=@{'Program.cs'='75d0f26b1bf5f7de31a2fe95846a2f843e94052b3d04f10ea6e353ea672df045';'GameShell.cs'='488dedab81925bb1d6c8d3d19af1c08141770ba598854d92a17a888f6c67046d'}
    $privateCombinedHashes=@{'Program.cs'='837eebe6c911466c570af52f1139b2ecfc813c8cee3ee4ae6624ec3a78d28aff';'GameShell.cs'='4612f62cc9da42750128ce8f52809f8da6dd31a8d719fdd04d699c7309839300'}
    $beforeCombinedUpdate=$true
    $beforeUpdateTiming=$true
    $beforeCandidateReuse=$true
    $beforeRetainedReload=$true
    $beforeSetupAnalysis=$true
    $beforeSetupDelta=$true
    $beforeSetupTiming=$true
    $beforeGlslControl=$true
    $beforeGlslControlHashes=@{'Program.cs'='521488c27f3b344bce66ef8695aaca233dfe49fe915970d803f8a30b23414ec5';'GameShell.cs'='d2a7147859de290811573be74d48ec57f5dd3dd411af7dfb700b024648971ce4'}
    $beforeSetupTimingHashes=@{'Program.cs'='521488c27f3b344bce66ef8695aaca233dfe49fe915970d803f8a30b23414ec5';'GameShell.cs'='c05fa66d2a017237cfdd911f6f26dc6b32b2766605204ed34f7859c3abf918ce'}
    $beforeSetupDeltaHashes=@{'Program.cs'=@('93349a36e4ab39a464f4622aebeaa82b6234d7b2d3754784587bf704b7cfe442',
        'c5ba517420d58cfe734cbf6278d5279c694b4ecc89a2bea07246ff8d15d760db');'GameShell.cs'='2edfd7a1e694e5c7b7d61c23fed6fbfa43a58401ab841e395b11189ad4d27098'}
    $beforeSetupAnalysisHashes=@{'Program.cs'='1d9aa9055bf207f09a51d7a06fc751897cbdc5060a12636a9360a03121707ec9';'GameShell.cs'='5b83de185f687190f35722bb406909f4ab25db331422d528901140aa17f01e60'}
    $beforeRetainedReloadHashes=@{'Program.cs'='947713b46c5febfb0f7c4c7473d399ca5f15471723849dca1153f9841117a96e';'GameShell.cs'='a0df602c69bc57046c3268f5fde0dbf641c16b09a57e0f8249be06a7241bc0a0'}
    $beforeCandidateReuseHashes=@{'Program.cs'='24867913dd0235af71104dd8229cafcf8371d61446328474da52549cbba99330';'GameShell.cs'='64ba2233c198381752dffff9ba47adfd979dfe9f0d93f8826b97d572e117f87c'}
    $beforeUpdateTimingHashes=@{'Program.cs'='2462e2c2b82aeb037152e4827a2e5cc43a0cc1dc9bb67d64c78c8d06c2ceabab';'GameShell.cs'='64ba2233c198381752dffff9ba47adfd979dfe9f0d93f8826b97d572e117f87c'}
    $beforeFrameSample=$true
    $beforeD1=$true
    $session1b=$true
    $session1c=$true
    $changedHostFiles=@()
    # The last synchronous session host uses the same shell. Compile the current
    # development host for this exact pair without editing the game's files.
    $beforeSessionOverlap=$true
    $beforeSessionOverlapHashes=@{'Program.cs'=@('8242c0f60a4da541bc63c0db85b6dbc81acfed232d92d6b52ce192ec12fc73e1',
        '470e63b5c1fe28b2bdf59c2d046ffce3e644a3624067c0673a3549b29af09dd4');'GameShell.cs'='c8c75fb6399622e7f7b6eef09d43c740b055319710880a351f51af075116689d'}
    $beforeMemoryStats=$true
    $beforeInputReplay=$true
    $beforeInputReplayHashes=@{'Program.cs'='d4073527db53c0b84bb346ec9a4d1f4df2791d2a3f3fdb0e2e1f68254fffb679';'GameShell.cs'='c8c75fb6399622e7f7b6eef09d43c740b055319710880a351f51af075116689d'}
    # Host before window-thread command progress (host-progress.txt).
    $beforeCommandProgress=$true
    $beforeCommandProgressHashes=@{'Program.cs'='2a450d3e61babe9ea188815d45a8105c3a96298e746e81acbd69d12d0b8b8edf';'GameShell.cs'='c8c75fb6399622e7f7b6eef09d43c740b055319710880a351f51af075116689d'}
    $beforeMemoryStatsHashes=@{'Program.cs'='0301d9afef623ccb510638fa62d5e5aa6bee33d1d97d48db3b8a97db4608326e';'GameShell.cs'='c8c75fb6399622e7f7b6eef09d43c740b055319710880a351f51af075116689d'}
    foreach($name in @('GameShell.cs','Program.cs')){
        $path=Join-Path $Game $name;$template=if($TemplateDirectory){Join-Path $TemplateDirectory "$name.template"}else{Join-Path $Sdk "templates/game-skeleton/$name.template"}
        if(-not [IO.File]::Exists($path) -or -not [IO.File]::Exists($template)){
            $missing=if(-not [IO.File]::Exists($path)){$name}else{$template}
            throw "GAME_DEV_REBUILD_REQUIRED: $missing is missing. The standard host is required for state transfer. $(Get-SkeletonHostRecovery)"
        }
        $actual=[IO.File]::ReadAllText($path).Replace("`r`n","`n")
        if($name -ceq 'GameShell.cs'){$actual=$actual.Replace('public static bool PhysicsEnabled => true;','public static bool PhysicsEnabled => false;')}
        $expected=[IO.File]::ReadAllText($template).Replace("`r`n","`n")
        $kind=if($name -ceq 'GameShell.cs'){'SHELL'}else{'PROGRAM'}
        $canonical=Get-SkeletonCanonicalHost $actual $expected $kind
        if($name -ceq 'GameShell.cs'){$canonical=Get-SkeletonCanonicalHost $canonical $expected 'RENDER_SCALE'}
        if($canonical -cne $expected){$current=$false;$changedHostFiles+=$name}
        $canonicalHash=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($canonical)))
        if($canonicalHash -cnotin $beforeSessionOverlapHashes[$name]){$beforeSessionOverlap=$false}
        $hostPair[$name]=$canonicalHash
        if($canonicalHash -cne $beforeLiveHudHashes[$name]){$beforeLiveHud=$false}
        if($canonicalHash -cne $beforeAllocationStatsHashes[$name]){$beforeAllocationStats=$false}
        if($canonicalHash -cne $beforeInputReplayHashes[$name]){$beforeInputReplay=$false}
        if($canonicalHash -cne $beforeCommandProgressHashes[$name]){$beforeCommandProgress=$false}
        if($canonicalHash -cne $beforeMemoryStatsHashes[$name]){$beforeMemoryStats=$false}
        if($canonicalHash -cne $beforeWindowResolutionHashes[$name]){$beforeWindowResolution=$false}
        if($canonicalHash -cne $beforeStartupSplitHashes[$name]){$beforeStartupSplit=$false}
        if($canonicalHash -cne $beforeParallelStartupHashes[$name]){$beforeParallelStartup=$false}
        if($canonicalHash -cne $beforeUpdateTimingHashes[$name]){$beforeUpdateTiming=$false}
        if($canonicalHash -cne $beforeCandidateReuseHashes[$name]){$beforeCandidateReuse=$false}
        if($canonicalHash -cne $beforeRetainedReloadHashes[$name]){$beforeRetainedReload=$false}
        if($canonicalHash -cne $beforeSetupAnalysisHashes[$name]){$beforeSetupAnalysis=$false}
        if($canonicalHash -cnotin $beforeSetupDeltaHashes[$name]){$beforeSetupDelta=$false}
        if($canonicalHash -cne $beforeSetupTimingHashes[$name]){$beforeSetupTiming=$false}
        if($canonicalHash -cne $beforeGlslControlHashes[$name]){$beforeGlslControl=$false}
        if($canonicalHash -cne $beforeProductTimingHashes[$name]){$beforeProductTiming=$false}
        if($canonicalHash -cne $beforeStartPresentModeHashes[$name]){$beforeStartPresentMode=$false}
        if($canonicalHash -cne $beforeCaptureReviewHashes[$name]){$beforeCaptureReview=$false}
        if($canonicalHash -cne $beforePrivateCombinedHashes[$name]){$beforePrivateCombined=$false}
        if($canonicalHash -cne $privateCombinedHashes[$name]){$privateCombined=$false}
        if($canonicalHash -cne $beforeThreeAssetsHashes[$name]){$beforeThreeAssets=$false}
        if($canonicalHash -cne $beforeThreeDeviceHashes[$name]){$beforeThreeDevice=$false}
        if($canonicalHash -cne $beforeThreePresentationHashes[$name]){$beforeThreePresentation=$false}
        $previousPrograms=@('049c9f4a5b0a795f997669bbe72a9b933bff140021125e894c2c949d46a54043',
            'a9fa018c9f6fde041d359b6deef51dc9720d06fee9bf3c1c63c4be7ec08df1be',
            'e4e1e71707eb8331ecca6739c959b75021686851f41fe1ee8563708401b00d95')
        if(($name -ceq 'Program.cs' -and $canonicalHash -cnotin $previousPrograms) -or
           ($name -ceq 'GameShell.cs' -and $canonicalHash -cne '2073b8c3032f268b47e05ec119cc754b120f7687064c832ff7bb8e47233490ad')){$beforeCombinedUpdate=$false}
        if($canonicalHash -cne $beforeHdrColorHashes[$name]){$beforeHdrColor=$false}
        if($canonicalHash -cne $beforeFrameSampleHashes[$name]){$beforeFrameSample=$false}
        $hash=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($actual)))
        if($hash -cne $preReleaseHashes[$name]){$preRelease=$false}
        if($hash -cne $previousSessionHashes[$name]){$previousSession=$false}
        if($hash -cne $legacyHashes[$name]){$legacy=$false}
        if($hash -cne $stage1Hashes[$name]){$stage1=$false}
        if($hash -cne $stage3TimingHashes[$name]){$stage3Timing=$false}
        if($hash -cne $stage3ResizeHashes[$name]){$stage3Resize=$false}
        if($hash -cne $stage3PrewarmHashes[$name]){$stage3Prewarm=$false}
        if($hash -cne $stage3FocusHashes[$name]){$stage3Focus=$false}
        if($hash -cne $stage3ResolutionHashes[$name]){$stage3Resolution=$false}
        if($hash -cne $beforeD1Hashes[$name]){$beforeD1=$false}
        if($hash -cne $session1bHashes[$name]){$session1b=$false}
        if($hash -cne $session1cHashes[$name]){$session1c=$false}
    }
    $useCurrentDevelopmentHost=$beforeLiveHud -or $beforeAllocationStats -or $beforeSessionOverlap -or $beforeInputReplay -or $beforeCommandProgress -or $beforeMemoryStats -or $beforeThreePresentation -or $beforeThreeDevice -or $beforeThreeAssets -or $privateCombined -or $beforePrivateCombined -or $beforeStartPresentMode -or $beforeProductTiming -or $beforeParallelStartup -or $beforeStartupSplit -or $beforeCombinedUpdate -or $beforeUpdateTiming -or $beforeCandidateReuse -or $beforeRetainedReload -or $beforeSetupAnalysis -or $beforeSetupDelta -or $beforeSetupTiming -or $beforeGlslControl
    if($beforeSwap[$hostPair['Program.cs']] -ceq $hostPair['GameShell.cs']){$useCurrentDevelopmentHost=$true}
    if(-not $current -and -not $beforeCaptureReview -and -not $beforeWindowResolution -and -not $useCurrentDevelopmentHost -and -not $preRelease -and -not $previousSession -and -not $legacy -and -not $stage1 -and -not $stage3Timing -and -not $stage3Resize -and -not $stage3Prewarm -and -not $stage3Focus -and -not $stage3Resolution -and -not $session1b -and -not $session1c -and -not $beforeD1 -and -not $beforeFrameSample -and -not $beforeHdrColor){
        throw "GAME_DEV_REBUILD_REQUIRED: $($changedHostFiles -join ', ') differs from the current standard host outside its editable policy regions. The pair does not match a supported earlier host. $(Get-SkeletonHostRecovery)"
    }
    if($PassThru -and $useCurrentDevelopmentHost){return 'before-combined-update'}
}
function Assert-SkeletonFixedBuildInputs([string]$Game) {
    $manifest=Get-Content -LiteralPath (Join-Path $Game 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
    foreach($entry in $manifest.files){
        if($entry.path -match '(^|/)(bin|obj|\.git|\.build|\.runs|\.cache)(/|$)'){continue}
        if([IO.Path]::GetExtension($entry.path) -in @('.csproj','.props','.targets') -or [IO.Path]::GetFileName($entry.path) -in @('global.json','NuGet.Config')){
            $path=[IO.Path]::GetFullPath((Join-Path $Game $entry.path))
            if(-not $path.StartsWith([IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Game))+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or -not [IO.File]::Exists($path)){
                throw "GAME_DEV_REBUILD_REQUIRED: $($entry.path); restore build inputs or rebuild and restart explicitly."
            }
        }
    }
    foreach($file in Get-ChildItem -LiteralPath $Game -File -Recurse -Force){
        $relative=[IO.Path]::GetRelativePath($Game,$file.FullName).Replace('\','/')
        if($relative -match '^(work|reference)/'){continue}
        if($relative -match '(^|/)(bin|obj|\.git|\.build|\.runs|\.cache)(/|$)'){continue}
        if($file.Extension -in @('.csproj','.props','.targets') -or $file.Name -in @('global.json','NuGet.Config')){
            $entry=@($manifest.files|Where-Object path -CEQ $relative)
            if($entry.Count -ne 1 -or (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ine $entry[0].sha256){
                throw "GAME_DEV_REBUILD_REQUIRED: $relative; rebuild and restart changed build inputs explicitly."
            }
        }
    }
}
function Get-GameSourceFingerprint([string]$Game,[string]$IgnoreRelativePath='', [switch]$Skeleton) {
    $root=[IO.Path]::GetFullPath($Game)
    $hasDelivery=Test-GameDelivery $root
    $manifestPath=Join-Path $root 'game-sdk-manifest.json'
    $js=[IO.File]::Exists($manifestPath) -and (Get-Content -Raw -LiteralPath $manifestPath | ConvertFrom-Json).templateId -like 'js-*'
    $lines=foreach($file in Get-ChildItem -LiteralPath $root -File -Recurse -Force){
        $relative=[IO.Path]::GetRelativePath($root,$file.FullName).Replace('\','/')
        if($hasDelivery -and $relative -match '^deliverables/'){continue}
        if($Skeleton -and $relative -match '^(work|reference)/'){continue}
        if(!($js -and $relative -like 'src/*') -and $relative -match '(^|/)(bin|obj|\.git|\.build|\.runs|\.cache)(/|$)'){continue}
        if(($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'GAME_PRODUCT_SOURCE_LINK'}
        if($IgnoreRelativePath -and $relative -ceq $IgnoreRelativePath){continue}
        $relative+':'+(Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    Get-GameSourceDigest $lines
}
function Get-GameSourceDigest([string[]]$Lines) {
    $bytes=[Text.Encoding]::UTF8.GetBytes((($Lines | Sort-Object -CaseSensitive) -join "`n"))
    [Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($bytes))
}
function Get-GameProductFiles([string]$Product,[switch]$Js) {
    $folders=@('assets','shaders/author')
    if($Js){$folders+='src'}
    @(Get-ChildItem -LiteralPath $Product -File | Sort-Object Name -CaseSensitive | ForEach-Object {
        [ordered]@{path=$_.Name;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}
    }) + @(foreach($relative in $folders){
        if(Test-Path -LiteralPath (Join-Path $Product $relative)){
            Get-ChildItem -LiteralPath (Join-Path $Product $relative) -File -Recurse -Force:$Js | Sort-Object FullName -CaseSensitive | ForEach-Object {
                [ordered]@{path=[IO.Path]::GetRelativePath($Product,$_.FullName).Replace('\','/');sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}
            }
        }
    })
}
# The same src policy for native delivery and for a Web export from a development build.
function Test-JsPublicFile([string]$Relative,[string[]]$Include) {
    $private='(?i)(^|/)\.|\.(map|tsx?|mts|cts|tsbuildinfo|pem|key|pfx|p12|psd|blend1?|kra|xcf|aseprite|bak|orig|log)$|(^|/)(tsconfig[^/]*\.json|thumbs\.db|desktop\.ini)$'
    $notes='(?i)\.md$'
    $licence='(?i)(licen[cs]e|notice|copying|credits|copyright|attribution)[^/]*$'
    foreach($pattern in $Include){if($Relative -like $pattern.Replace('\','/')){return $true}}
    $Relative -notmatch $private -and ($Relative -notmatch $notes -or $Relative -match $licence)
}
function Copy-JsProductSource([string]$From,[string]$To,[string[]]$Include,[switch]$Web) {
    $files=Get-ChildItem -LiteralPath (Join-Path $From 'src') -File -Recurse -Force
    # Node can execute .ts directly. Keep the whole TS module tree when an entry script loads TS.
    $runtimeTs=$false
    foreach($f in $files){
        if($f.Extension -in '.html','.js','.mjs','.cjs' -and [IO.File]::ReadAllText($f.FullName) -match '["''\x60][^"''\x60\r\n]+\.ts(?:[?#][^"''\x60]*)?["''\x60]'){
            $runtimeTs=$true
            if($Web){Write-Warning "JS_WEB_TYPESCRIPT: $($f.Name) refers to TypeScript. Browsers need JavaScript."}
            break
        }
    }
    $left=[Collections.Generic.List[string]]::new()
    foreach($file in $files){
        $relative=[IO.Path]::GetRelativePath($From,$file.FullName).Replace('\','/')
        $code=$runtimeTs -and $relative -match '\.ts$' -and $relative -notmatch '(^|/)\.|\.(d|compute)\.ts$'
        if(!$code -and !(Test-JsPublicFile $relative $Include)){$left.Add($relative);continue}
        $target=Join-Path $To $relative
        $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
        [IO.File]::Copy($file.FullName,$target)
    }
    if($left.Count){
        $tag=if($Web){'JS_WEB_LEFT_OUT'}else{'JS_PRODUCT_LEFT_OUT'}
        Write-Output ("$tag $($left.Count) file(s) excluded. Use -Include 'src/path' for runtime files. "+($left -join ', '))
    }
}
