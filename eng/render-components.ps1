#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$Subject,
    [switch]$Json,
    [switch]$Show
)
$ErrorActionPreference='Stop'
$componentRoot=[IO.Path]::GetFullPath($OutputDirectory)
$componentPath=Join-Path $componentRoot 'component-inspection.json'
$componentStream=[IO.FileStream]::new($componentPath,[IO.FileMode]::Open,[IO.FileAccess]::Read,([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
try {
    if($componentStream.Length -gt 2MB){throw 'COMPONENT_INSPECTION_BYTES'}
    $componentReader=[IO.StreamReader]::new($componentStream)
    $componentData=$componentReader.ReadToEnd()|ConvertFrom-Json
} finally {if($componentReader){$componentReader.Dispose()};$componentStream.Dispose()}
if($componentData.schemaVersion -ne 1){throw 'COMPONENT_INSPECTION_SCHEMA'}
if($Subject){
    $componentShaders=@($componentData.active.shaders|Where-Object{$_.subject -ceq $Subject})
    if($componentShaders.Count -ne 1){throw 'COMPONENT_INSPECTION_SUBJECT: inspect the complete active list first.'}
    $componentData.active.shaders=$componentShaders
}
if($Show){
    $componentLive=Join-Path $componentRoot 'live.json'
    $componentLiveStream=[IO.FileStream]::new($componentLive,[IO.FileMode]::Open,[IO.FileAccess]::Read,([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
    try {$componentLiveReader=[IO.StreamReader]::new($componentLiveStream);$componentState=$componentLiveReader.ReadToEnd()|ConvertFrom-Json}
    finally {if($componentLiveReader){$componentLiveReader.Dispose()};$componentLiveStream.Dispose()}
    if($componentState.status -ne 'running'){throw 'COMPONENT_INSPECTION_SHOW_REQUIRES_RUNNING_LIVE'}
    $componentRequest=Join-Path $componentRoot 'component-inspector.show.request'
    $componentPending=Join-Path $componentRoot ('component-show-'+[Guid]::NewGuid().ToString('N')+'.pending')
    [IO.File]::WriteAllText($componentPending,'show',[Text.UTF8Encoding]::new($false))
    try {[IO.File]::Move($componentPending,$componentRequest,$false)}
    finally {if(Test-Path -LiteralPath $componentPending){Remove-Item -LiteralPath $componentPending}}
}
if($Json){$componentData|ConvertTo-Json -Depth 32;exit 0}
"Active revision $($componentData.active.revision); latest candidate $($componentData.latestCandidate.candidateRevision), applied $($componentData.latestCandidate.applied)"
foreach($componentDiagnostic in $componentData.latestCandidate.diagnostics){
    "$($componentDiagnostic.code): $($componentDiagnostic.message) | expected $($componentDiagnostic.expected); actual $($componentDiagnostic.actual) | $($componentDiagnostic.hint)"
}
foreach($componentShader in $componentData.active.shaders){
    "$($componentShader.subject) | $($componentShader.stage) | metadata $($componentShader.hasComponentAuthoringMetadata) | nodes $($componentShader.cost.authoredNodes)"
    foreach($componentItem in $componentShader.components){
        "  [$($componentItem.structure.invocation)] $($componentItem.structure.componentId) | $($componentItem.source.file):$($componentItem.source.line)"
        foreach($componentPort in $componentItem.resourcePorts){
            $componentBinding=@($componentShader.bindings|Where-Object{$_.bindingName -ceq $componentPort.resourceName})
            "    $($componentPort.portName) -> $($componentPort.resourceName) -> $($componentBinding.resourceId)"
        }
    }
}
