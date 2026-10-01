// Intentional compile failure. This fixture must never replace a working shader.
[shader("fragment")]
float4 fragmentMain() : SV_Target0
{
    return symbolThatDoesNotExist;
}
