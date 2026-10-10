@binding(0) @group(1) var baseMap_0 : texture_2d<f32>;

@binding(1) @group(1) var baseSampler_0 : sampler;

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

fn decodeSrgb_0( s_0 : vec3<f32>) -> vec3<f32>
{
    var _S1 : f32 = s_0.x;
    var _S2 : f32;
    if(_S1 <= 0.04044999927282333f)
    {
        _S2 = _S1 / 12.92000007629394531f;
    }
    else
    {
        _S2 = pow((_S1 + 0.05499999970197678f) / 1.0549999475479126f, 2.40000009536743164f);
    }
    var _S3 : f32 = s_0.y;
    var _S4 : f32;
    if(_S3 <= 0.04044999927282333f)
    {
        _S4 = _S3 / 12.92000007629394531f;
    }
    else
    {
        _S4 = pow((_S3 + 0.05499999970197678f) / 1.0549999475479126f, 2.40000009536743164f);
    }
    var _S5 : f32 = s_0.z;
    var _S6 : f32;
    if(_S5 <= 0.04044999927282333f)
    {
        _S6 = _S5 / 12.92000007629394531f;
    }
    else
    {
        _S6 = pow((_S5 + 0.05499999970197678f) / 1.0549999475479126f, 2.40000009536743164f);
    }
    return vec3<f32>(_S2, _S4, _S6);
}

fn normalizedOr_0( value_0 : vec3<f32>,  fallback_0 : vec3<f32>) -> vec3<f32>
{
    var _S7 : f32 = max(abs(value_0.x), max(abs(value_0.y), abs(value_0.z)));
    if(_S7 <= 9.99999968265522539e-21f)
    {
        return fallback_0;
    }
    var scaled_0 : vec3<f32> = value_0 / vec3<f32>(_S7);
    return scaled_0 * vec3<f32>(rsqrt_0(dot(scaled_0, scaled_0)));
}

fn transformRows_0( _S8 : vec4<f32>) -> vec4<f32>
{
    return vec4<f32>(_S8.x) * frame_0.lightRows_0[i32(0)] + vec4<f32>(_S8.y) * frame_0.lightRows_0[i32(1)] + vec4<f32>(_S8.z) * frame_0.lightRows_0[i32(2)] + vec4<f32>(_S8.w) * frame_0.lightRows_0[i32(3)];
}

fn visibility_0( position_0 : vec3<f32>) -> f32
{
    if((frame_0.shadowParameters_0.x) == 0.0f)
    {
        return 1.0f;
    }
    var _S9 : vec4<f32> = transformRows_0(vec4<f32>(position_0, 1.0f));
    var _S10 : f32 = _S9.w;
    if((abs(_S10)) <= 9.99999968265522539e-21f)
    {
        return 1.0f;
    }
    var p_0 : vec3<f32> = _S9.xyz / vec3<f32>(_S10);
    var _S11 : vec2<f32> = vec2<f32>(0.5f);
    var uv_0 : vec2<f32> = p_0.xy * _S11 + _S11;
    var _S12 : bool;
    if((any((uv_0 < vec2<f32>(0.0f)))))
    {
        _S12 = true;
    }
    else
    {
        _S12 = (any((uv_0 > vec2<f32>(1.0f))));
    }
    if(_S12)
    {
        _S12 = true;
    }
    else
    {
        _S12 = (p_0.z) < 0.0f;
    }
    if(_S12)
    {
        _S12 = true;
    }
    else
    {
        _S12 = (p_0.z) > 1.0f;
    }
    if(_S12)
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
    var _S13 : i32 = - radius_0;
    var y_0 : i32 = _S13;
    var lit_0 : f32 = 0.0f;
    var count_0 : f32 = 0.0f;
    loop
    {
        if(y_0 <= radius_0)
        {
        }
        else
        {
            break;
        }
        var x_1 : i32 = _S13;
        loop
        {
            if(x_1 <= radius_0)
            {
            }
            else
            {
                break;
            }
            var _S14 : i32;
            if((p_0.z - frame_0.shadowParameters_0.w) <= (textureSampleLevel((shadowMap_0), (shadowSampler_0), (uv_0 + vec2<f32>(f32(x_1), f32(y_0)) / vec2<f32>(frame_0.shadowParameters_0.y)), (0.0f)).x))
            {
                _S14 = i32(1);
            }
            else
            {
                _S14 = i32(0);
            }
            var lit_1 : f32 = lit_0 + f32(_S14);
            var _S15 : f32 = count_0 + 1.0f;
            x_1 = x_1 + i32(1);
            lit_0 = lit_1;
            count_0 = _S15;
        }
        y_0 = y_0 + i32(1);
    }
    return lit_0 / count_0;
}

fn encodeSrgb_0( l_0 : vec3<f32>) -> vec3<f32>
{
    var _S16 : f32 = l_0.x;
    var _S17 : f32;
    if(_S16 <= 0.00313080009073019f)
    {
        _S17 = 12.92000007629394531f * _S16;
    }
    else
    {
        _S17 = 1.0549999475479126f * pow(_S16, 0.4166666567325592f) - 0.05499999970197678f;
    }
    var _S18 : f32 = l_0.y;
    var _S19 : f32;
    if(_S18 <= 0.00313080009073019f)
    {
        _S19 = 12.92000007629394531f * _S18;
    }
    else
    {
        _S19 = 1.0549999475479126f * pow(_S18, 0.4166666567325592f) - 0.05499999970197678f;
    }
    var _S20 : f32 = l_0.z;
    var _S21 : f32;
    if(_S20 <= 0.00313080009073019f)
    {
        _S21 = 12.92000007629394531f * _S20;
    }
    else
    {
        _S21 = 1.0549999475479126f * pow(_S20, 0.4166666567325592f) - 0.05499999970197678f;
    }
    return vec3<f32>(_S17, _S19, _S21);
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
    @location(2) uv_1 : vec2<f32>,
    @location(5) color_1 : vec4<f32>,
    @location(3) material_0 : vec4<f32>,
    @interpolate(flat) @location(4) objectId_1 : u32,
};

@fragment
fn fragmentMain( _S22 : pixelInput_0, @builtin(position) position_1 : vec4<f32>) -> FragmentOutput_0
{
    var base_0 : vec3<f32> = decodeSrgb_0((textureSample((baseMap_0), (baseSampler_0), (_S22.uv_1))).xyz) * _S22.color_1.xyz;
    var metallic_0 : f32 = _S22.material_0.x;
    var _S23 : f32 = max(_S22.material_0.y, 0.04500000178813934f);
    var n_0 : vec3<f32> = normalizedOr_0(_S22.normal_0, vec3<f32>(0.0f, 0.0f, 1.0f));
    var v_0 : vec3<f32>;
    if((frame_0.viewDirectionOrtho_0.w) > 0.0f)
    {
        v_0 = normalizedOr_0(frame_0.viewDirectionOrtho_0.xyz, n_0);
    }
    else
    {
        v_0 = normalizedOr_0(frame_0.eyeExposure_0.xyz - _S22.world_0, n_0);
    }
    var l_1 : vec3<f32> = normalizedOr_0(frame_0.lightDirectionIntensity_0.xyz, n_0);
    var h_0 : vec3<f32> = normalizedOr_0(v_0 + l_1, n_0);
    var _S24 : f32 = max(dot(n_0, v_0), 0.0f);
    var _S25 : f32 = max(dot(n_0, l_1), 0.0f);
    var _S26 : f32 = max(dot(n_0, h_0), 0.0f);
    var alpha_0 : f32 = _S23 * _S23;
    var a2_0 : f32 = alpha_0 * alpha_0;
    var denom_0 : f32 = _S26 * _S26 * (a2_0 - 1.0f) + 1.0f;
    var d_0 : f32 = a2_0 / (3.14159274101257324f * denom_0 * denom_0);
    var _S27 : f32 = _S23 + 1.0f;
    var k_0 : f32 = _S27 * _S27 / 8.0f;
    var _S28 : f32 = 1.0f - k_0;
    var g_0 : f32 = _S24 / (_S24 * _S28 + k_0) * (_S25 / (_S25 * _S28 + k_0));
    var f0_0 : vec3<f32> = mix(vec3<f32>(0.03999999910593033f), base_0, vec3<f32>(metallic_0));
    var _S29 : vec3<f32> = vec3<f32>(1.0f);
    var _S30 : vec3<f32> = vec3<f32>((1.0f - max(dot(v_0, h_0), 0.0f)));
    var f_0 : vec3<f32> = f0_0 + (_S29 - f0_0) * _S30 * _S30 * _S30 * _S30 * _S30;
    var diffuse_0 : vec3<f32> = (_S29 - f_0) * vec3<f32>((1.0f - metallic_0)) * base_0 / vec3<f32>(3.14159274101257324f);
    var _S31 : bool;
    if(_S24 > 0.0f)
    {
        _S31 = _S25 > 0.0f;
    }
    else
    {
        _S31 = false;
    }
    var specular_0 : vec3<f32>;
    if(_S31)
    {
        specular_0 = vec3<f32>((d_0 * g_0)) * f_0 / vec3<f32>(max(4.0f * _S24 * _S25, 0.00009999999747379f));
    }
    else
    {
        specular_0 = vec3<f32>(vec3<i32>(i32(0)));
    }
    var linear_0 : vec3<f32> = max(((diffuse_0 + specular_0) * frame_0.lightColorAmbient_0.xyz * vec3<f32>(frame_0.lightDirectionIntensity_0.w) * vec3<f32>(_S25) * vec3<f32>(visibility_0(_S22.world_0)) + base_0 * vec3<f32>(frame_0.lightColorAmbient_0.w)) * vec3<f32>(frame_0.eyeExposure_0.w), vec3<f32>(vec3<i32>(i32(0))));
    var o_0 : FragmentOutput_0;
    o_0.color_0 = vec4<f32>(encodeSrgb_0(linear_0 / (_S29 + linear_0)), 1.0f);
    o_0.objectId_0 = _S22.objectId_1;
    return o_0;
}

