using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    public abstract class Light(Color? color, double intensity) : Object3D
    {
        public Color color { get; set; } = color?.clone() ?? new(0xffffff);
        public double intensity { get; set; } = intensity;
        public bool castShadow { get; set; }
    }

    public sealed class AmbientLight(Color? color = null, double intensity = 1) : Light(color, intensity);

    public sealed class HemisphereLight : Light
    {
        public HemisphereLight(Color? skyColor = null, Color? groundColor = null, double intensity = 1) : base(skyColor, intensity)
        {
            this.groundColor = groundColor?.clone() ?? new(0xffffff);
            position.set(0, 1, 0);
        }

        public Color groundColor { get; set; }
    }

    public sealed class DirectionalLight : Light
    {
        public DirectionalLight(Color? color = null, double intensity = 1) : base(color, intensity) => position.set(0, 1, 0);

        public Object3D target { get; set; } = new();
        public DirectionalLightShadow shadow { get; } = new();
    }

    public sealed class PointLight(Color? color = null, double intensity = 1, double distance = 0, double decay = 2)
        : Light(color, intensity)
    {
        public double distance { get; set; } = distance;
        public double decay { get; set; } = decay;
    }

    public sealed class SpotLight : Light
    {
        public SpotLight(Color? color = null, double intensity = 1, double distance = 0,
            double angle = Math.PI / 3, double penumbra = 0, double decay = 2) : base(color, intensity)
        {
            (this.distance, this.angle, this.penumbra, this.decay) = (distance, angle, penumbra, decay);
            position.set(0, 1, 0);
        }

        public Object3D target { get; set; } = new();
        public double distance { get; set; }
        public double decay { get; set; }
        public double angle { get; set; }
        public double penumbra { get; set; }
    }

    public enum ShadowMapType { BasicShadowMap, PCFShadowMap, PCFSoftShadowMap, VSMShadowMap }
    public const ShadowMapType BasicShadowMap = ShadowMapType.BasicShadowMap;
    public const ShadowMapType PCFShadowMap = ShadowMapType.PCFShadowMap;
    public const ShadowMapType PCFSoftShadowMap = ShadowMapType.PCFSoftShadowMap;
    public const ShadowMapType VSMShadowMap = ShadowMapType.VSMShadowMap;

    public sealed class WebGLShadowMap
    {
        public bool enabled { get; set; }
        public ShadowMapType type { get; set; } = PCFShadowMap;
    }

    public sealed class DirectionalLightShadow
    {
        public Vector2 mapSize { get; } = new(512, 512);
        public OrthographicCamera camera { get; } = new(-5, 5, 5, -5, .5, 500);
        public double bias { get; set; }
        public double normalBias { get; set; }
        public double radius { get; set; } = 1;
    }

    /// <summary>An orthographic lens for a directional shadow. The light supplies its pose.</summary>
    public sealed class OrthographicCamera(double left = -1, double right = 1, double top = 1, double bottom = -1,
        double near = .1, double far = 2000) : Object3D
    {
        public double left { get; set; } = left;
        public double right { get; set; } = right;
        public double top { get; set; } = top;
        public double bottom { get; set; } = bottom;
        public double near { get; set; } = near;
        public double far { get; set; } = far;

        public void updateProjectionMatrix() => _ = Lens().Projection();
        internal ShadowLens Lens() => new(ToFloat(left), ToFloat(right), ToFloat(bottom), ToFloat(top), ToFloat(near), ToFloat(far));
    }

    internal readonly record struct ShadowLens(float Left, float Right, float Bottom, float Top, float Near, float Far)
    {
        internal N.Matrix4x4 Projection()
        {
            if (!(Right > Left && Top > Bottom && Near > 0 && Far > Near) ||
                !float.IsFinite(Right - Left) || !float.IsFinite(Top - Bottom) || !float.IsFinite(Far - Near))
                throw new RenderContractException("THREE_SHADOW_CAMERA", "DirectionalLight.shadow.camera requires finite left < right, bottom < top and 0 < near < far.");
            var projection = N.Matrix4x4.CreateOrthographicOffCenter(Left, Right, Bottom, Top, Near, Far);
            projection.M22 = -projection.M22;
            projection.M42 = -projection.M42;
            return projection;
        }
    }

    public abstract class SceneFog(Color color)
    {
        public Color color { get; set; } = color.clone();
        private protected N.Vector3 FogColor => color?.value ?? new(float.NaN);
        internal abstract ForwardDepthFogSettings Forward();
    }

    public sealed class Fog(Color color, double near = 1, double far = 1000) : SceneFog(color)
    {
        public double near { get; set; } = near;
        public double far { get; set; } = far;
        internal override ForwardDepthFogSettings Forward() => new(FogColor, Near: ToFloat(near), Far: ToFloat(far));
    }

    public sealed class FogExp2(Color color, double density = .00025) : SceneFog(color)
    {
        public double density { get; set; } = density;
        internal override ForwardDepthFogSettings Forward() => new(FogColor, ForwardDepthFogMode.ExponentialSquared, Density: ToFloat(density));
    }

    private static RenderContractException UnsupportedProperty(string subject, string alternatives)
        => new("THREE_UNSUPPORTED", $"{subject}。使える物：{alternatives}") { Hint = alternatives };
}
