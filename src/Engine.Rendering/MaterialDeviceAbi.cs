namespace Engine.Rendering;

/// <summary>明示予算で選択するMaterial ABI。旧ABIのoffsetとhashは変更しない。</summary>
public static partial class MaterialShaderAuthoring
{
    public const string DeviceBindingAbi = "engine-material-device-v1";
    public const string DeviceMaterialCapability = "material-device-abi-v1";
    public static bool UsesDeviceAbi(ShaderProgram program) => program.UsesDeviceMaterialAbi;
    public static int TextureMetadataSlot(ShaderProgram program) => UsesDeviceAbi(program) ? UserUniforms(program).Length : 16;
    public static int TextureMetadataSlot(ShaderProgram fragment,ShaderProgram vertex) => UsesDeviceAbi(fragment) ? UserUniforms(fragment,vertex).Length : 16;
    public static int FieldMetadataSlot(ShaderProgram program) => UsesDeviceAbi(program) ? checked(TextureMetadataSlot(program) + TextureResources(program).Length) : 20;
    public static int FieldMetadataSlot(ShaderProgram fragment,ShaderProgram vertex) => UsesDeviceAbi(fragment) ? checked(TextureMetadataSlot(fragment,vertex) + TextureResources(fragment).Length) : 20;
    public static int TextureBinding(ShaderProgram program, int index) => UsesDeviceAbi(program) ? checked(16 + index) : checked(1 + index);
    public static int FieldBinding(ShaderProgram program, int index) => UsesDeviceAbi(program) ? checked(16 + TextureResources(program).Length + index) : checked(12 + index);
    public static string[] InspectDeviceAbi(ShaderProgram program, MaterialProgramBinding binding)
    {
        ValidateBinding(program, binding);
        return [$"ABI={AbiFor(program)}、Uniform={UserUniforms(program).Length}、UBO={UniformByteCount(program)} byte、Texture={TextureResources(program).Length}、Field={FieldResources(program).Length}",
            $"照明は全{binding.Lighting?.Count ?? 0}件を各fragmentで走査する。費用は画素数とLight数に比例する。"+(binding.Lighting?.Count>16?" 警告：旧16件を超えるため、実SceneのGPU時間を確認してください。":"")];
    }
}
