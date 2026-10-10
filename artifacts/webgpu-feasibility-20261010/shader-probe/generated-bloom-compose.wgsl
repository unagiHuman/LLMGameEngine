struct Parameters_std430_0
{
    @align(4) width_0 : u32,
    @align(4) height_0 : u32,
    @align(4) outWidth_0 : u32,
    @align(4) outHeight_0 : u32,
    @align(4) mode_0 : u32,
    @align(4) uiCount_0 : u32,
    @align(4) pad0_0 : u32,
    @align(4) pad1_0 : u32,
    @align(4) threshold_0 : f32,
    @align(4) intensity_0 : f32,
    @align(4) exposure_0 : f32,
    @align(4) contrast_0 : f32,
    @align(4) saturation_0 : f32,
    @align(4) pad2_0 : f32,
    @align(4) pad3_0 : f32,
    @align(4) pad4_0 : f32,
};

var<uniform> p_0 : Parameters_std430_0;
@binding(1) @group(0) var<storage, read> inputValues_0 : array<f32>;

@binding(3) @group(0) var<storage, read> uniformValues_0 : array<f32>;

@binding(5) @group(0) var<storage, read> sampleResource0_0 : array<vec4<f32>>;

@binding(6) @group(0) var<storage, read> sampleResource1_0 : array<vec4<f32>>;

@binding(2) @group(0) var<storage, read_write> outputValues_0 : array<u32>;

var<private> _engineSampleInvalid_0 : bool;

fn _engineSampleFinite_0( v_0 : vec2<f32>) -> bool
{
    var _S1 : vec2<u32> = vec2<u32>(u32(2139095040));
    return (all(((((bitcast<vec2<u32>>((v_0))) & (_S1))) != _S1)));
}

fn _engineSampleFinite_1( v_1 : f32) -> bool
{
    return (((bitcast<u32>((v_1))) & (u32(2139095040)))) != u32(2139095040);
}

fn _engineSampleIndex_0( i_0 : i32,  size_0 : i32,  repeat_0 : bool) -> i32
{
    var _S2 : i32;
    if(repeat_0)
    {
        if(i_0 < i32(0))
        {
            _S2 = i_0 + size_0;
        }
        else
        {
            if(i_0 >= size_0)
            {
                _S2 = i_0 - size_0;
            }
            else
            {
                _S2 = i_0;
            }
        }
    }
    else
    {
        _S2 = clamp(i_0, i32(0), size_0 - i32(1));
    }
    return _S2;
}

fn _engineSampleLevel0_0( uv_0 : vec2<f32>,  level_0 : i32) -> vec4<f32>
{
    var _S3 : u32 = u32(level_0);
    var _S4 : i32 = max(i32(1), (i32(uniformValues_0[i32(0)]) >> (_S3)));
    var _S5 : i32 = max(i32(1), (i32(uniformValues_0[i32(1)]) >> (_S3)));
    var repeat_1 : bool = uniformValues_0[i32(4)] != 0.0f;
    var _S6 : vec2<f32>;
    if(repeat_1)
    {
        _S6 = fract(uv_0);
    }
    else
    {
        _S6 = saturate(uv_0);
    }
    var xy_0 : vec2<f32> = _S6 * vec2<f32>(f32(_S4), f32(_S5));
    if(uniformValues_0[i32(3)] == 0.0f)
    {
        return sampleResource0_0[_engineSampleIndex_0(i32(floor(xy_0.y)), _S5, repeat_1) * _S4 + _engineSampleIndex_0(i32(floor(xy_0.x)), _S4, repeat_1)];
    }
    var xy_1 : vec2<f32> = xy_0 - vec2<f32>(0.5f);
    var _S7 : vec2<i32> = vec2<i32>(floor(xy_1));
    var weight_0 : vec2<f32> = fract(xy_1);
    var _S8 : i32 = _S7.x;
    var x0_0 : i32 = _engineSampleIndex_0(_S8, _S4, repeat_1);
    var x1_0 : i32 = _engineSampleIndex_0(_S8 + i32(1), _S4, repeat_1);
    var _S9 : i32 = _S7.y;
    var _S10 : i32 = _engineSampleIndex_0(_S9, _S5, repeat_1) * _S4;
    var _S11 : vec4<f32> = vec4<f32>(weight_0.x);
    var _S12 : i32 = _engineSampleIndex_0(_S9 + i32(1), _S5, repeat_1) * _S4;
    return mix(mix(sampleResource0_0[_S10 + x0_0], sampleResource0_0[_S10 + x1_0], _S11), mix(sampleResource0_0[_S12 + x0_0], sampleResource0_0[_S12 + x1_0], _S11), vec4<f32>(weight_0.y));
}

fn _engineSample_bloomNarrow_0( uv_1 : vec2<f32>,  lod_0 : f32) -> vec4<f32>
{
    var _S13 : bool;
    if(!_engineSampleFinite_0(uv_1))
    {
        _S13 = true;
    }
    else
    {
        _S13 = !_engineSampleFinite_1(lod_0);
    }
    if(_S13)
    {
        _engineSampleInvalid_0 = true;
        return vec4<f32>(vec4<i32>(i32(0)));
    }
    var _S14 : f32 = clamp(lod_0, 0.0f, uniformValues_0[i32(2)] - 1.0f);
    if(uniformValues_0[i32(3)] == 0.0f)
    {
        return _engineSampleLevel0_0(uv_1, i32(floor(_S14 + 0.5f)));
    }
    var lo_0 : i32 = i32(floor(_S14));
    return mix(_engineSampleLevel0_0(uv_1, lo_0), _engineSampleLevel0_0(uv_1, min(lo_0 + i32(1), i32(uniformValues_0[i32(2)]) - i32(1))), vec4<f32>((_S14 - f32(lo_0))));
}

fn _engineSampleLevel1_0( uv_2 : vec2<f32>,  level_1 : i32) -> vec4<f32>
{
    var _S15 : u32 = u32(level_1);
    var _S16 : i32 = max(i32(1), (i32(uniformValues_0[i32(16)]) >> (_S15)));
    var _S17 : i32 = max(i32(1), (i32(uniformValues_0[i32(17)]) >> (_S15)));
    var repeat_2 : bool = uniformValues_0[i32(20)] != 0.0f;
    var _S18 : vec2<f32>;
    if(repeat_2)
    {
        _S18 = fract(uv_2);
    }
    else
    {
        _S18 = saturate(uv_2);
    }
    var xy_2 : vec2<f32> = _S18 * vec2<f32>(f32(_S16), f32(_S17));
    if(uniformValues_0[i32(19)] == 0.0f)
    {
        return sampleResource1_0[_engineSampleIndex_0(i32(floor(xy_2.y)), _S17, repeat_2) * _S16 + _engineSampleIndex_0(i32(floor(xy_2.x)), _S16, repeat_2)];
    }
    var xy_3 : vec2<f32> = xy_2 - vec2<f32>(0.5f);
    var _S19 : vec2<i32> = vec2<i32>(floor(xy_3));
    var weight_1 : vec2<f32> = fract(xy_3);
    var _S20 : i32 = _S19.x;
    var x0_1 : i32 = _engineSampleIndex_0(_S20, _S16, repeat_2);
    var x1_1 : i32 = _engineSampleIndex_0(_S20 + i32(1), _S16, repeat_2);
    var _S21 : i32 = _S19.y;
    var _S22 : i32 = _engineSampleIndex_0(_S21, _S17, repeat_2) * _S16;
    var _S23 : vec4<f32> = vec4<f32>(weight_1.x);
    var _S24 : i32 = _engineSampleIndex_0(_S21 + i32(1), _S17, repeat_2) * _S16;
    return mix(mix(sampleResource1_0[_S22 + x0_1], sampleResource1_0[_S22 + x1_1], _S23), mix(sampleResource1_0[_S24 + x0_1], sampleResource1_0[_S24 + x1_1], _S23), vec4<f32>(weight_1.y));
}

fn _engineSample_bloomWide_0( uv_3 : vec2<f32>,  lod_1 : f32) -> vec4<f32>
{
    var _S25 : bool;
    if(!_engineSampleFinite_0(uv_3))
    {
        _S25 = true;
    }
    else
    {
        _S25 = !_engineSampleFinite_1(lod_1);
    }
    if(_S25)
    {
        _engineSampleInvalid_0 = true;
        return vec4<f32>(vec4<i32>(i32(0)));
    }
    var _S26 : f32 = clamp(lod_1, 0.0f, uniformValues_0[i32(18)] - 1.0f);
    if(uniformValues_0[i32(19)] == 0.0f)
    {
        return _engineSampleLevel1_0(uv_3, i32(floor(_S26 + 0.5f)));
    }
    var lo_1 : i32 = i32(floor(_S26));
    return mix(_engineSampleLevel1_0(uv_3, lo_1), _engineSampleLevel1_0(uv_3, min(lo_1 + i32(1), i32(uniformValues_0[i32(18)]) - i32(1))), vec4<f32>((_S26 - f32(lo_1))));
}

fn bloomComposite_0( source_0 : vec4<f32>,  narrow_0 : vec4<f32>,  wide_0 : vec4<f32>,  intensity_1 : f32,  fraction_0 : f32) -> vec4<f32>
{
    var _S27 : vec4<u32> = vec4<u32>(u32(2139095040));
    var _S28 : bool;
    if((all(((((bitcast<vec4<u32>>((source_0))) & (_S27))) != _S27))))
    {
        _S28 = (all(((source_0.xyz) >= vec3<f32>(0.0f))));
    }
    else
    {
        _S28 = false;
    }
    if(_S28)
    {
        _S28 = (all(((source_0.xyz) <= vec3<f32>(65504.0f))));
    }
    else
    {
        _S28 = false;
    }
    if(_S28)
    {
        _S28 = (source_0.w) >= 0.0f;
    }
    else
    {
        _S28 = false;
    }
    if(_S28)
    {
        _S28 = (source_0.w) <= 1.0f;
    }
    else
    {
        _S28 = false;
    }
    if(_S28)
    {
        _S28 = (all(((((bitcast<vec4<u32>>((narrow_0))) & (_S27))) != _S27)));
    }
    else
    {
        _S28 = false;
    }
    if(_S28)
    {
        _S28 = (all(((((bitcast<vec4<u32>>((wide_0))) & (_S27))) != _S27)));
    }
    else
    {
        _S28 = false;
    }
    if(_S28)
    {
        _S28 = (all(((narrow_0.xyz) >= vec3<f32>(0.0f))));
    }
    else
    {
        _S28 = false;
    }
    if(_S28)
    {
        _S28 = (all(((wide_0.xyz) >= vec3<f32>(0.0f))));
    }
    else
    {
        _S28 = false;
    }
    if(_S28)
    {
        _S28 = (narrow_0.w) == 0.0f;
    }
    else
    {
        _S28 = false;
    }
    if(_S28)
    {
        _S28 = (wide_0.w) == 0.0f;
    }
    else
    {
        _S28 = false;
    }
    var _S29 : vec4<f32>;
    if(_S28)
    {
        _S29 = vec4<f32>(source_0.xyz + vec3<f32>(intensity_1) * (vec3<f32>((1.0f - fraction_0)) * narrow_0.xyz + vec3<f32>(fraction_0) * wide_0.xyz), source_0.w);
    }
    else
    {
        _S29 = vec4<f32>((bitcast<f32>((i32(2143289344)))));
    }
    return _S29;
}

fn multiScaleBloomComposeMain_0( uv_4 : vec2<f32>,  color_0 : vec4<f32>) -> vec4<f32>
{
    var _engineN3_0 : vec4<f32> = _engineSample_bloomNarrow_0(uv_4, 0.0f);
    var _engineN5_0 : vec4<f32> = _engineSample_bloomWide_0(uv_4, 0.0f);
    return bloomComposite_0(color_0, _engineN3_0, _engineN5_0, 0.62000000476837158f, 0.40000000596046448f);
}

fn _engineSampleFinite_2( v_2 : vec4<f32>) -> bool
{
    var _S30 : vec4<u32> = vec4<u32>(u32(2139095040));
    return (all(((((bitcast<vec4<u32>>((v_2))) & (_S30))) != _S30)));
}

@compute
@workgroup_size(8, 8, 1)
fn authoredMain(@builtin(global_invocation_id) tid_0 : vec3<u32>)
{
    var _S31 : u32 = tid_0.x;
    var _S32 : bool;
    if(_S31 >= (p_0.outWidth_0))
    {
        _S32 = true;
    }
    else
    {
        _S32 = (tid_0.y) >= (p_0.outHeight_0);
    }
    if(_S32)
    {
        return;
    }
    var index_0 : u32 = (tid_0.y * p_0.outWidth_0 + _S31) * u32(4);
    var _S33 : u32 = index_0 + u32(1);
    var _S34 : u32 = index_0 + u32(2);
    var _S35 : u32 = index_0 + u32(3);
    var color_1 : vec4<f32> = vec4<f32>(inputValues_0[index_0], inputValues_0[_S33], inputValues_0[_S34], inputValues_0[_S35]);
    var uv_5 : vec2<f32> = (vec2<f32>(tid_0.xy) + vec2<f32>(0.5f)) / vec2<f32>(f32(p_0.outWidth_0), f32(p_0.outHeight_0));
    _engineSampleInvalid_0 = false;
    var result_0 : vec4<f32> = multiScaleBloomComposeMain_0(uv_5, color_1);
    if(_engineSampleInvalid_0)
    {
        _S32 = true;
    }
    else
    {
        _S32 = !_engineSampleFinite_2(result_0);
    }
    var bits_0 : vec4<u32>;
    if(_S32)
    {
        bits_0 = vec4<u32>(u32(2143289344));
    }
    else
    {
        bits_0 = (bitcast<vec4<u32>>((result_0)));
    }
    outputValues_0[index_0] = bits_0.x;
    outputValues_0[_S33] = bits_0.y;
    outputValues_0[_S34] = bits_0.z;
    outputValues_0[_S35] = bits_0.w;
    return;
}

