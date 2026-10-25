struct WebPresentOutput_0
{
    @builtin(position) position_0 : vec4<f32>,
};

@vertex
fn presentVertex(@builtin(vertex_index) id_0 : u32) -> WebPresentOutput_0
{
    var o_0 : WebPresentOutput_0;
    var _S1 : i32;
    if(id_0 == u32(1))
    {
        _S1 = i32(3);
    }
    else
    {
        _S1 = i32(-1);
    }
    var _S2 : f32 = f32(_S1);
    if(id_0 == u32(2))
    {
        _S1 = i32(3);
    }
    else
    {
        _S1 = i32(-1);
    }
    o_0.position_0 = vec4<f32>(_S2, f32(_S1), 0.0f, 1.0f);
    return o_0;
}

