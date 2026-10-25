@binding(2) @group(2) var webPresent_0 : texture_2d<f32>;

struct pixelOutput_0
{
    @location(0) output_0 : vec4<f32>,
};

@fragment
fn presentFragment(@builtin(position) position_0 : vec4<f32>) -> pixelOutput_0
{
    var _S1 : vec3<i32> = vec3<i32>(vec2<i32>(position_0.xy), i32(0));
    var _S2 : pixelOutput_0 = pixelOutput_0( (textureLoad((webPresent_0), ((_S1)).xy, ((_S1)).z)) );
    return _S2;
}

