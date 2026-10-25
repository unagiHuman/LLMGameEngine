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
fn rsqrt_0( x_0 : f32) -> f32
{
    return 1.0f / sqrt(x_0);
}

fn normalizedOr_0( value_0 : vec3<f32>,  fallback_0 : vec3<f32>) -> vec3<f32>
{
    var _S1 : f32 = max(abs(value_0.x), max(abs(value_0.y), abs(value_0.z)));
    if(_S1 <= 9.99999968265522539e-21f)
    {
        return fallback_0;
    }
    var scaled_0 : vec3<f32> = value_0 / vec3<f32>(_S1);
    return scaled_0 * vec3<f32>(rsqrt_0(dot(scaled_0, scaled_0)));
}

struct VertexOutput_0
{
    @builtin(position) position_0 : vec4<f32>,
    @location(0) world_0 : vec3<f32>,
    @location(1) normal_0 : vec3<f32>,
    @location(2) uv_0 : vec2<f32>,
    @location(5) color_0 : vec4<f32>,
    @location(3) material_0 : vec4<f32>,
    @interpolate(flat) @location(4) objectId_0 : u32,
};

struct VertexInput_0
{
     position_1 : vec3<f32>,
     normal_1 : vec3<f32>,
     uv_1 : vec2<f32>,
     m0_0 : vec4<f32>,
     m1_0 : vec4<f32>,
     m2_0 : vec4<f32>,
     m3_0 : vec4<f32>,
     n0_0 : vec4<f32>,
     n1_0 : vec4<f32>,
     n2_0 : vec4<f32>,
     color_1 : vec4<f32>,
     material_1 : vec4<f32>,
     objectId_1 : u32,
};

fn transformRows_0( _S2 : vec4<f32>) -> vec4<f32>
{
    return vec4<f32>(_S2.x) * frame_0.viewRows_0[i32(0)] + vec4<f32>(_S2.y) * frame_0.viewRows_0[i32(1)] + vec4<f32>(_S2.z) * frame_0.viewRows_0[i32(2)] + vec4<f32>(_S2.w) * frame_0.viewRows_0[i32(3)];
}

fn vertexMain_0( i_0 : VertexInput_0) -> VertexOutput_0
{
    var world_1 : vec4<f32> = vec4<f32>(i_0.position_1.x) * i_0.m0_0 + vec4<f32>(i_0.position_1.y) * i_0.m1_0 + vec4<f32>(i_0.position_1.z) * i_0.m2_0 + i_0.m3_0;
    var o_0 : VertexOutput_0;
    o_0.position_0 = transformRows_0(world_1);
    o_0.world_0 = world_1.xyz;
    o_0.normal_0 = normalizedOr_0(vec3<f32>(i_0.normal_1.x) * i_0.n0_0.xyz + vec3<f32>(i_0.normal_1.y) * i_0.n1_0.xyz + vec3<f32>(i_0.normal_1.z) * i_0.n2_0.xyz, vec3<f32>(0.0f, 0.0f, 1.0f));
    o_0.uv_0 = i_0.uv_1;
    o_0.color_0 = i_0.color_1;
    o_0.material_0 = i_0.material_1;
    o_0.objectId_0 = i_0.objectId_1;
    return o_0;
}

struct vertexInput_0
{
    @location(0) position_2 : vec3<f32>,
    @location(10) normal_2 : vec3<f32>,
    @location(11) uv_2 : vec2<f32>,
    @location(1) m0_1 : vec4<f32>,
    @location(2) m1_1 : vec4<f32>,
    @location(3) m2_1 : vec4<f32>,
    @location(4) m3_1 : vec4<f32>,
    @location(5) n0_1 : vec4<f32>,
    @location(6) n1_1 : vec4<f32>,
    @location(7) n2_1 : vec4<f32>,
    @location(12) color_2 : vec4<f32>,
    @location(8) material_2 : vec4<f32>,
    @location(9) objectId_2 : u32,
};

@vertex
fn commonVertexMain( _S3 : vertexInput_0) -> VertexOutput_0
{
    var _S4 : VertexInput_0 = VertexInput_0( _S3.position_2, _S3.normal_2, _S3.uv_2, _S3.m0_1, _S3.m1_1, _S3.m2_1, _S3.m3_1, _S3.n0_1, _S3.n1_1, _S3.n2_1, _S3.color_2, _S3.material_2, _S3.objectId_2 );
    var o_1 : VertexOutput_0 = vertexMain_0(_S4);
    o_1.position_0[i32(1)] = - o_1.position_0.y;
    return o_1;
}

