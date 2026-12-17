#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Game,
    [ValidateSet('All','Image','Model','Hdr')][string]$Only = 'All',
    [ValidateRange(0,1)][int]$Variant = 0
)
. (Join-Path $PSScriptRoot '../../sdk-path.ps1')
$ErrorActionPreference = 'Stop'
$gameRoot = (Resolve-SdkPath $Game)
if (-not [IO.File]::Exists((Join-Path $gameRoot 'game-sdk-manifest.json'))) { throw 'Generate a new game-skeleton first.' }
$directory = [IO.Directory]::CreateDirectory((Join-Path $gameRoot 'assets')).FullName

function Save-Asset([string]$Name, [byte[]]$Bytes) {
    $target = Join-Path $directory $Name
    $pending = Join-Path $gameRoot ('work/'+[guid]::NewGuid().ToString('N')+'.asset')
    $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($pending))
    [IO.File]::WriteAllBytes($pending, $Bytes)
    [IO.File]::Move($pending, $target, $true)
}
function BigEndian([uint32]$Value) {
    [byte[]]$bytes = [BitConverter]::GetBytes($Value)
    if ([BitConverter]::IsLittleEndian) { [Array]::Reverse($bytes) }
    $bytes
}
function Write-Chunk([IO.Stream]$Png,[string]$Name,[byte[]]$Data) {
    [byte[]]$type = [Text.Encoding]::ASCII.GetBytes($Name)
    [uint32]$crc = [uint32]::MaxValue
    foreach ($value in ($type + $Data)) {
        $crc = $crc -bxor $value
        for ($bit=0; $bit -lt 8; $bit++) {
            $crc = if ($crc -band 1) { ($crc -shr 1) -bxor [uint32]3988292384 } else { $crc -shr 1 }
        }
    }
    $Png.Write([byte[]](BigEndian $Data.Length))
    $Png.Write($type)
    $Png.Write($Data)
    $Png.Write([byte[]](BigEndian ($crc -bxor [uint32]::MaxValue)))
}
function Write-Png([string]$Name,[byte[]]$A,[byte[]]$B) {
    $size = 32
    $rows = [byte[]]::new($size*(1+$size*3))
    for ($y=0;$y -lt $size;$y++) {
        for ($x=0;$x -lt $size;$x++) {
            $pixel = if ((($x -shr 2) + ($y -shr 2)) % 2) { $A } else { $B }
            [Array]::Copy($pixel, 0, $rows, $y*(1+$size*3)+1+$x*3, 3)
        }
    }
    $packed = [IO.MemoryStream]::new()
    $compressor = [IO.Compression.ZLibStream]::new($packed,[IO.Compression.CompressionLevel]::Optimal,$true)
    try { $compressor.Write($rows) } finally { $compressor.Dispose() }
    $png = [IO.MemoryStream]::new()
    $png.Write([byte[]](137,80,78,71,13,10,26,10))
    Write-Chunk $png IHDR ((BigEndian $size)+(BigEndian $size)+[byte[]](8,2,0,0,0))
    Write-Chunk $png IDAT ($packed.ToArray())
    Write-Chunk $png IEND ([byte[]]::new(0))
    Save-Asset $Name ($png.ToArray())
    $png.Dispose(); $packed.Dispose()
}
if ($Only -in 'All','Image') {
    if ($Variant -eq 0) { Write-Png 'pattern.png' (15,67,91) (231,171,71) }
    else { Write-Png 'pattern.png' (185,33,30) (246,222,158) }
    if ($Only -eq 'All') { Write-Png 'roughness.png' (255,80,180) (255,250,243) }
}

if ($Only -in 'All','Model') {
    $top = if ($Variant -eq 0) { 1.86 } else { 1.38 }
    $radius = if ($Variant -eq 0) { .66 } else { .88 }
    $points = @(
        [Numerics.Vector3]::new(0,$top,0), [Numerics.Vector3]::new(0,.06,0),
        [Numerics.Vector3]::new($radius,.55,0), [Numerics.Vector3]::new(0,.55,$radius),
        [Numerics.Vector3]::new(-$radius,.55,0), [Numerics.Vector3]::new(0,.55,-$radius)
    )
    $positions = [Collections.Generic.List[float]]::new()
    $normals = [Collections.Generic.List[float]]::new()
    for ($i=2; $i -lt 6; $i++) {
        $j = if ($i -eq 5) {2} else {$i+1}
        foreach ($face in @(@(0,$j,$i),@(1,$i,$j))) {
            $a,$b,$c = $points[$face[0]],$points[$face[1]],$points[$face[2]]
            $n = [Numerics.Vector3]::Normalize([Numerics.Vector3]::Cross($b-$a,$c-$a))
            foreach ($p in $a,$b,$c) {
                $positions.Add($p.X);$positions.Add($p.Y);$positions.Add($p.Z)
                $normals.Add($n.X);$normals.Add($n.Y);$normals.Add($n.Z)
            }
        }
    }
    $bin = [IO.MemoryStream]::new()
    $writer = [IO.BinaryWriter]::new($bin)
    foreach ($v in $positions) { $writer.Write($v) }
    foreach ($v in $normals) { $writer.Write($v) }
    $indexOffset = [int]$bin.Length
    for ($i=0;$i -lt 24;$i++) { $writer.Write([uint16]$i) }
    $baseColor = if ($Variant -eq 0) { @(.48,.22,.075,1) } else { @(.095,.27,.63,1) }
    $document = @{
        asset=@{version='2.0'}; scene=0; scenes=@(@{nodes=@(0)}); nodes=@(@{mesh=0})
        buffers=@(@{byteLength=$bin.Length})
        bufferViews=@(
            @{buffer=0;byteOffset=0;byteLength=288}, @{buffer=0;byteOffset=288;byteLength=288},
            @{buffer=0;byteOffset=$indexOffset;byteLength=48}
        )
        accessors=@(
            @{bufferView=0;componentType=5126;count=24;type='VEC3';min=@(-$radius,.06,-$radius);max=@($radius,$top,$radius)},
            @{bufferView=1;componentType=5126;count=24;type='VEC3'},
            @{bufferView=2;componentType=5123;count=24;type='SCALAR'}
        )
        materials=@(@{pbrMetallicRoughness=@{baseColorFactor=$baseColor;metallicFactor=.77;roughnessFactor=.25};emissiveFactor=@(.014,.008,.004)})
        meshes=@(@{primitives=@(@{attributes=@{POSITION=0;NORMAL=1};indices=2;material=0})})
    } | ConvertTo-Json -Depth 12 -Compress
    $document = $document.PadRight($document.Length + (4-$document.Length%4)%4,' ')
    $json = [Text.Encoding]::UTF8.GetBytes($document)
    $glb = [IO.MemoryStream]::new()
    $header = [IO.BinaryWriter]::new($glb)
    foreach ($value in 0x46546c67,2,(28+$json.Length+$bin.Length),$json.Length,0x4e4f534a) { $header.Write([uint32]$value) }
    $header.Write($json)
    $header.Write([uint32]$bin.Length)
    $header.Write([uint32]0x004e4942)
    $header.Write($bin.ToArray())
    Save-Asset 'model.glb' ($glb.ToArray())
    $writer.Dispose();$header.Dispose()
}

if ($Only -in 'All','Hdr') {
    $width = 128; $height = 64
    $hdr = [IO.MemoryStream]::new()
    $hdr.Write([Text.Encoding]::ASCII.GetBytes("#?RADIANCE`nFORMAT=32-bit_rle_rgbe`n`n-Y $height +X $width`n"))
    $warm = if ($Variant -eq 0) { [byte[]](255,166,87,131) } else { [byte[]](162,231,255,132) }
    $pixels = [byte[]]::new($width*$height*4)
    for ($y=0; $y -lt $height; $y++) {
        for ($x=0; $x -lt $width; $x++) {
            $light = if ($x -in (81..92) -and $y -in (13..36)) { $warm }
                elseif ($x -in (18..32) -and $y -in (16..23)) { [byte[]](58,113,251,130) }
                else { [byte[]](25,31,[byte](36+($height-$y)),127) }
            [Array]::Copy($light,0,$pixels,($y*$width+$x)*4,4)
        }
    }
    $hdr.Write($pixels)
    Save-Asset 'studio.hdr' ($hdr.ToArray())
    $hdr.Dispose()
}
