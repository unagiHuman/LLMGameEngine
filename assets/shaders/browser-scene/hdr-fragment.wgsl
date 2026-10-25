@binding(0) @group(1) var baseMap_0 : texture_2d<f32>;

struct FrameParameters_std140_0
{
    @align(16) viewRows_0 : array<vec4<f32>, i32(4)>,
    @align(16) lightRows_0 : array<vec4<f32>, i32(4)>,
    @align(16) eyeExposure_0 : vec4<f32>,
    @align(16) viewDirectionOrtho_0 : vec4<f32>,
    @align(16) lightDirectionIntensity_0 : vec4<f32>,
    @align(16) lightColorAmbient_0 : vec4<f32>,
    @align(16) shadowParameters_0 : vec4<f32>,
};

@binding(0) @group(0) var<uniform> frame_0 : FrameParameters_std140_0;
@binding(1) @group(0) var shadowMap_0 : texture_2d<f32>;

@binding(2) @group(0) var shadowSampler_0 : sampler;

fn rsqrt_0( x_0 : f32) -> f32
{
    return 1.0f / sqrt(x_0);
}

fn engineAddressTexel_0( p_0 : vec2<i32>,  size_0 : vec2<i32>,  repeat_0 : bool) -> vec2<i32>
{
    var _S1 : vec2<i32>;
    if(repeat_0)
    {
        var _S2 : vec2<i32> = p_0 % size_0;
        var _S3 : vec2<i32> = (_S2 + size_0) % size_0;
        _S1 = _S3;
    }
    else
    {
        _S1 = clamp(p_0, vec2<i32>(i32(0)), size_0 - vec2<i32>(i32(1)));
    }
    return _S1;
}

fn decodeSrgb_0( s_0 : vec3<f32>) -> vec3<f32>
{
    var _S4 : f32 = s_0.x;
    var _S5 : f32;
    if(_S4 <= 0.04044999927282333f)
    {
        _S5 = _S4 / 12.92000007629394531f;
    }
    else
    {
        _S5 = pow((_S4 + 0.05499999970197678f) / 1.0549999475479126f, 2.40000009536743164f);
    }
    var _S6 : f32 = s_0.y;
    var _S7 : f32;
    if(_S6 <= 0.04044999927282333f)
    {
        _S7 = _S6 / 12.92000007629394531f;
    }
    else
    {
        _S7 = pow((_S6 + 0.05499999970197678f) / 1.0549999475479126f, 2.40000009536743164f);
    }
    var _S8 : f32 = s_0.z;
    var _S9 : f32;
    if(_S8 <= 0.04044999927282333f)
    {
        _S9 = _S8 / 12.92000007629394531f;
    }
    else
    {
        _S9 = pow((_S8 + 0.05499999970197678f) / 1.0549999475479126f, 2.40000009536743164f);
    }
    return vec3<f32>(_S5, _S7, _S9);
}

fn commonLoadBase_0( p_1 : vec3<i32>) -> vec4<f32>
{
    var t_0 : vec4<f32> = (textureLoad((baseMap_0), ((p_1)).xy, ((p_1)).z));
    return vec4<f32>(decodeSrgb_0(t_0.xyz), t_0.w);
}

fn engineSampleLevel_0( uv_0 : vec2<f32>,  level_0 : i32,  linear_0 : bool,  repeat_1 : bool) -> vec4<f32>
{
    var w_0 : u32;
    var h_0 : u32;
    var count_0 : u32;
    {var dim = textureDimensions((baseMap_0), (u32(level_0)));((w_0)) = dim.x;((h_0)) = dim.y;((count_0)) = textureNumLevels((baseMap_0));};
    var size_1 : vec2<i32> = vec2<i32>(i32(w_0), i32(h_0));
    var _S10 : vec2<f32>;
    if(repeat_1)
    {
        _S10 = fract(uv_0);
    }
    else
    {
        _S10 = saturate(uv_0);
    }
    if(!linear_0)
    {
        var _S11 : vec2<i32> = engineAddressTexel_0(vec2<i32>(floor(_S10 * vec2<f32>(size_1))), size_1, repeat_1);
        return commonLoadBase_0(vec3<i32>(_S11, level_0));
    }
    var p_2 : vec2<f32> = _S10 * vec2<f32>(size_1) - vec2<f32>(0.5f);
    var _S12 : vec2<i32> = vec2<i32>(floor(p_2));
    var f_0 : vec2<f32> = fract(p_2);
    var _S13 : vec2<i32> = engineAddressTexel_0(_S12, size_1, repeat_1);
    var a_0 : vec4<f32> = commonLoadBase_0(vec3<i32>(_S13, level_0));
    var _S14 : vec2<i32> = engineAddressTexel_0(_S12 + vec2<i32>(i32(1), i32(0)), size_1, repeat_1);
    var b_0 : vec4<f32> = commonLoadBase_0(vec3<i32>(_S14, level_0));
    var _S15 : vec2<i32> = engineAddressTexel_0(_S12 + vec2<i32>(i32(0), i32(1)), size_1, repeat_1);
    var c_0 : vec4<f32> = commonLoadBase_0(vec3<i32>(_S15, level_0));
    var _S16 : vec2<i32> = engineAddressTexel_0(_S12 + vec2<i32>(i32(1), i32(1)), size_1, repeat_1);
    var _S17 : vec4<f32> = vec4<f32>(f_0.x);
    return mix(mix(a_0, b_0, _S17), mix(c_0, commonLoadBase_0(vec3<i32>(_S16, level_0)), _S17), vec4<f32>(f_0.y));
}

fn engineSampleMaterial_0( uv_1 : vec2<f32>,  filter_0 : f32,  address_0 : f32) -> vec4<f32>
{
    var w_1 : u32;
    var h_1 : u32;
    var count_1 : u32;
    {var dim = textureDimensions((baseMap_0), (u32(0)));((w_1)) = dim.x;((h_1)) = dim.y;((count_1)) = textureNumLevels((baseMap_0));};
    var lod_0 : f32 = clamp(log2(max(max(length(dpdx(uv_1 * vec2<f32>(f32(w_1), f32(h_1)))), length(dpdy(uv_1 * vec2<f32>(f32(w_1), f32(h_1))))), 9.99999968265522539e-21f)), 0.0f, f32(count_1 - u32(1)));
    var repeat_2 : bool = address_0 > 0.0f;
    if(!(filter_0 > 0.0f))
    {
        var _S18 : vec4<f32> = engineSampleLevel_0(uv_1, i32(floor(lod_0 + 0.5f)), false, repeat_2);
        return _S18;
    }
    var low_0 : i32 = i32(floor(lod_0));
    var _S19 : vec4<f32> = engineSampleLevel_0(uv_1, low_0, true, repeat_2);
    var _S20 : vec4<f32> = engineSampleLevel_0(uv_1, min(low_0 + i32(1), i32(count_1 - u32(1))), true, repeat_2);
    return mix(_S19, _S20, vec4<f32>(fract(lod_0)));
}

fn engineMaterial_0( sampled_0 : vec4<f32>,  factor_0 : vec4<f32>) -> vec4<f32>
{
    return sampled_0 * factor_0;
}

fn normalizedOr_0( value_0 : vec3<f32>,  fallback_0 : vec3<f32>) -> vec3<f32>
{
    var _S21 : f32 = max(abs(value_0.x), max(abs(value_0.y), abs(value_0.z)));
    if(_S21 <= 9.99999968265522539e-21f)
    {
        return fallback_0;
    }
    var scaled_0 : vec3<f32> = value_0 / vec3<f32>(_S21);
    return scaled_0 * vec3<f32>(rsqrt_0(dot(scaled_0, scaled_0)));
}

fn transformRows_0( _S22 : vec4<f32>) -> vec4<f32>
{
    return vec4<f32>(_S22.x) * frame_0.lightRows_0[i32(0)] + vec4<f32>(_S22.y) * frame_0.lightRows_0[i32(1)] + vec4<f32>(_S22.z) * frame_0.lightRows_0[i32(2)] + vec4<f32>(_S22.w) * frame_0.lightRows_0[i32(3)];
}

fn visibility_0( position_0 : vec3<f32>) -> f32
{
    if((frame_0.shadowParameters_0.x) == 0.0f)
    {
        return 1.0f;
    }
    var _S23 : vec4<f32> = transformRows_0(vec4<f32>(position_0, 1.0f));
    var _S24 : f32 = _S23.w;
    if((abs(_S24)) <= 9.99999968265522539e-21f)
    {
        return 1.0f;
    }
    var p_3 : vec3<f32> = _S23.xyz / vec3<f32>(_S24);
    var _S25 : vec2<f32> = vec2<f32>(0.5f);
    var uv_2 : vec2<f32> = p_3.xy * _S25 + _S25;
    var _S26 : bool;
    if((any((uv_2 < vec2<f32>(0.0f)))))
    {
        _S26 = true;
    }
    else
    {
        _S26 = (any((uv_2 > vec2<f32>(1.0f))));
    }
    if(_S26)
    {
        _S26 = true;
    }
    else
    {
        _S26 = (p_3.z) < 0.0f;
    }
    if(_S26)
    {
        _S26 = true;
    }
    else
    {
        _S26 = (p_3.z) > 1.0f;
    }
    if(_S26)
    {
        return 1.0f;
    }
    var radius_0 : i32;
    if((frame_0.shadowParameters_0.z) > 1.0f)
    {
        radius_0 = i32(1);
    }
    else
    {
        radius_0 = i32(0);
    }
    var _S27 : i32 = - radius_0;
    var y_0 : i32 = _S27;
    var lit_0 : f32 = 0.0f;
    var count_2 : f32 = 0.0f;
    loop
    {
        if(y_0 <= radius_0)
        {
        }
        else
        {
            break;
        }
        var x_1 : i32 = _S27;
        loop
        {
            if(x_1 <= radius_0)
            {
            }
            else
            {
                break;
            }
            var _S28 : i32;
            if((p_3.z - frame_0.shadowParameters_0.w) <= (textureSampleLevel((shadowMap_0), (shadowSampler_0), (uv_2 + vec2<f32>(f32(x_1), f32(y_0)) / vec2<f32>(frame_0.shadowParameters_0.y)), (0.0f)).x))
            {
                _S28 = i32(1);
            }
            else
            {
                _S28 = i32(0);
            }
            var lit_1 : f32 = lit_0 + f32(_S28);
            var _S29 : f32 = count_2 + 1.0f;
            x_1 = x_1 + i32(1);
            lit_0 = lit_1;
            count_2 = _S29;
        }
        y_0 = y_0 + i32(1);
    }
    return lit_0 / count_2;
}

struct FragmentOutput_0
{
    @location(0) color_0 : vec4<f32>,
    @location(1) objectId_0 : u32,
};

struct pixelInput_0
{
    @location(0) world_0 : vec3<f32>,
    @location(1) normal_0 : vec3<f32>,
    @location(2) uv_3 : vec2<f32>,
    @location(5) color_1 : vec4<f32>,
    @location(3) material_0 : vec4<f32>,
    @interpolate(flat) @location(4) objectId_1 : u32,
};

@fragment
fn fragmentHdrMain( _S30 : pixelInput_0, @builtin(position) position_1 : vec4<f32>) -> FragmentOutput_0
{
    var _S31 : vec4<f32> = engineSampleMaterial_0(_S30.uv_3, _S30.material_0.z, _S30.material_0.w);
    var base_0 : vec3<f32> = engineMaterial_0(_S31, _S30.color_1).xyz;
    var metallic_0 : f32 = _S30.material_0.x;
    var _S32 : f32 = max(_S30.material_0.y, 0.04500000178813934f);
    var n_0 : vec3<f32> = normalizedOr_0(_S30.normal_0, vec3<f32>(0.0f, 0.0f, 1.0f));
    var v_0 : vec3<f32>;
    if((frame_0.viewDirectionOrtho_0.w) > 0.0f)
    {
        v_0 = normalizedOr_0(frame_0.viewDirectionOrtho_0.xyz, n_0);
    }
    else
    {
        v_0 = normalizedOr_0(frame_0.eyeExposure_0.xyz - _S30.world_0, n_0);
    }
    var l_0 : vec3<f32> = normalizedOr_0(frame_0.lightDirectionIntensity_0.xyz, n_0);
    var h_2 : vec3<f32> = normalizedOr_0(v_0 + l_0, n_0);
    var _S33 : f32 = max(dot(n_0, v_0), 0.0f);
    var _S34 : f32 = max(dot(n_0, l_0), 0.0f);
    var _S35 : f32 = max(dot(n_0, h_2), 0.0f);
    var alpha_0 : f32 = _S32 * _S32;
    var a2_0 : f32 = alpha_0 * alpha_0;
    var denom_0 : f32 = _S35 * _S35 * (a2_0 - 1.0f) + 1.0f;
    var d_0 : f32 = a2_0 / (3.14159274101257324f * denom_0 * denom_0);
    var _S36 : f32 = _S32 + 1.0f;
    var k_0 : f32 = _S36 * _S36 / 8.0f;
    var _S37 : f32 = 1.0f - k_0;
    var g_0 : f32 = _S33 / (_S33 * _S37 + k_0) * (_S34 / (_S34 * _S37 + k_0));
    var f0_0 : vec3<f32> = mix(vec3<f32>(0.03999999910593033f), base_0, vec3<f32>(metallic_0));
    var _S38 : vec3<f32> = vec3<f32>(1.0f);
    var _S39 : vec3<f32> = vec3<f32>((1.0f - max(dot(v_0, h_2), 0.0f)));
    var f_1 : vec3<f32> = f0_0 + (_S38 - f0_0) * _S39 * _S39 * _S39 * _S39 * _S39;
    var diffuse_0 : vec3<f32> = (_S38 - f_1) * vec3<f32>((1.0f - metallic_0)) * base_0 / vec3<f32>(3.14159274101257324f);
    var _S40 : bool;
    if(_S33 > 0.0f)
    {
        _S40 = _S34 > 0.0f;
    }
    else
    {
        _S40 = false;
    }
    var specular_0 : vec3<f32>;
    if(_S40)
    {
        specular_0 = vec3<f32>((d_0 * g_0)) * f_1 / vec3<f32>(max(4.0f * _S33 * _S34, 0.00009999999747379f));
    }
    else
    {
        specular_0 = vec3<f32>(vec3<i32>(i32(0)));
    }
    var o_0 : FragmentOutput_0;
    o_0.color_0 = vec4<f32>(max(((diffuse_0 + specular_0) * frame_0.lightColorAmbient_0.xyz * vec3<f32>(frame_0.lightDirectionIntensity_0.w) * vec3<f32>(_S34) * vec3<f32>(visibility_0(_S30.world_0)) + base_0 * vec3<f32>(frame_0.lightColorAmbient_0.w)) * vec3<f32>(frame_0.eyeExposure_0.w), vec3<f32>(vec3<i32>(i32(0)))), 1.0f);
    o_0.objectId_0 = _S30.objectId_1;
    return o_0;
}

