namespace Engine.Rendering;

/// <summary>Fog functions for authored Forward fragments. Use vMaterialViewDepth for the current surface.</summary>
public static class GlslMaterialFog
{
    public const string Functions = """
        vec3 applyRangeFog(vec3 color, vec3 fog, float depth, float nearDepth, float farDepth)
        {
            return mix(color, fog, smoothstep(nearDepth, farDepth, depth));
        }

        vec3 applyExponentialSquaredFog(vec3 color, vec3 fog, float depth, float density)
        {
            float scaled = min(depth * density, 16.0);
            return mix(color, fog, 1.0 - exp(-scaled * scaled));
        }
        """ + "\n";
}
