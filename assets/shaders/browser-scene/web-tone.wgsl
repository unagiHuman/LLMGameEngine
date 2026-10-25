@binding(1) @group(2) var webLdr_0 : texture_storage_2d<rgba8unorm, write>;

@binding(0) @group(2) var webHdr_0 : texture_2d<f32>;

fn encodeSrgb_0( l_0 : vec3<f32>) -> vec3<f32>
{
    var _S1 : f32 = l_0.x;
    var _S2 : f32;
    if(_S1 <= 0.00313080009073019f)
    {
        _S2 = 12.92000007629394531f * _S1;
    }
    else
    {
        _S2 = 1.0549999475479126f * pow(_S1, 0.4166666567325592f) - 0.05499999970197678f;
    }
    var _S3 : f32 = l_0.y;
    var _S4 : f32;
    if(_S3 <= 0.00313080009073019f)
    {
        _S4 = 12.92000007629394531f * _S3;
    }
    else
    {
        _S4 = 1.0549999475479126f * pow(_S3, 0.4166666567325592f) - 0.05499999970197678f;
    }
    var _S5 : f32 = l_0.z;
    var _S6 : f32;
    if(_S5 <= 0.00313080009073019f)
    {
        _S6 = 12.92000007629394531f * _S5;
    }
    else
    {
        _S6 = 1.0549999475479126f * pow(_S5, 0.4166666567325592f) - 0.05499999970197678f;
    }
    return vec3<f32>(_S2, _S4, _S6);
}

@compute
@workgroup_size(8, 8, 1)
fn toneMain(@builtin(global_invocation_id) tid_0 : vec3<u32>)
{
    var width_0 : u32;
    var height_0 : u32;
    {var dim = textureDimensions((webLdr_0));((width_0)) = dim.x;((height_0)) = dim.y;};
    var _S7 : bool;
    if((tid_0.x) >= width_0)
    {
        _S7 = true;
    }
    else
    {
        _S7 = (tid_0.y) >= height_0;
    }
    if(_S7)
    {
        return;
    }
    var _S8 : vec2<u32> = tid_0.xy;
    var _S9 : vec3<i32> = vec3<i32>(vec2<i32>(_S8), i32(0));
    var linear_0 : vec3<f32> = max((textureLoad((webHdr_0), ((_S9)).xy, ((_S9)).z)).xyz, vec3<f32>(vec3<i32>(i32(0))));
    textureStore((webLdr_0), (_S8), (vec4<f32>(encodeSrgb_0(linear_0 / (vec3<f32>(1.0f) + linear_0)), 1.0f)));
    return;
}

