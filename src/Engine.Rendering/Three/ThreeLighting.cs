using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    public abstract class Light(Color? color, double intensity) : Object3D
    {
        public Color color { get; set; } = color?.clone() ?? new(0xffffff);
        public double intensity { get; set; } = intensity;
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
        internal Addons.CSM? CascadeOwner { get; init; }
        internal int CascadeIndex { get; init; }
        public DirectionalLight(Color? color = null, double intensity = 1) : base(color, intensity) => position.set(0, 1, 0);

        public Object3D target { get; set; } = new();
        public DirectionalLightShadow shadow { get; } = new();
    }

    public sealed class PointLight(Color? color = null, double intensity = 1, double distance = 0, double decay = 2)
        : Light(color, intensity)
    {
        public double distance { get; set; } = distance;
        public double decay { get; set; } = decay;
        /// <summary>Cube distance shadow (six faces). Far follows distance when distance is positive.</summary>
        public PointLightShadow shadow { get; } = new();
    }

    /// <summary>One-sided emitter facing local -Z. Width and height are independent of object scale.</summary>
    public sealed class RectAreaLight(Color? color = null, double intensity = 1, double width = 10, double height = 10)
        : Light(color, intensity)
    {
        public double width { get; set; } = width;
        public double height { get; set; } = height;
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
        /// <summary>Perspective shadow map. Its fov follows 2 × angle × focus; far follows distance when distance is positive.</summary>
        public SpotLightShadow shadow { get; } = new();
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

    /// <summary>Shared settings of a point or spot light shadow. Bias is in normalized shadow depth, normalBias in world units.</summary>
    public abstract class LocalLightShadow(double fov)
    {
        public Vector2 mapSize { get; } = new(512, 512);
        public PerspectiveCamera camera { get; } = new(fov, 1, .5, 500);
        public double bias { get; set; }
        public double normalBias { get; set; }
        public double radius { get; set; } = 1;
    }

    public sealed class PointLightShadow() : LocalLightShadow(90);

    public sealed class SpotLightShadow() : LocalLightShadow(50)
    {
        public double focus { get; set; } = 1;
    }

    /// <summary>An orthographic camera in Three.js clip space. Directional shadows may also use its lens.</summary>
    public sealed class OrthographicCamera : Object3D
    {
        public double left { get; set; }
        public double right { get; set; }
        public double top { get; set; }
        public double bottom { get; set; }
        public double near { get; set; }
        public double far { get; set; }

        public OrthographicCamera(double left = -1, double right = 1, double top = 1, double bottom = -1,
            double near = .1, double far = 2000)
        {
            (this.left, this.right, this.top, this.bottom, this.near, this.far) = (left, right, top, bottom, near, far);
            updateProjectionMatrix();
        }

        public Matrix4 projectionMatrix { get; } = new();
        /// <summary>The inverse of projectionMatrix, updated by updateProjectionMatrix as in Three.js.</summary>
        public Matrix4 projectionMatrixInverse { get; } = new();
        public Matrix4 matrixWorldInverse { get; } = new();
        public void updateProjectionMatrix()
        {
            var lens = Lens();
            if (!(lens.Right > lens.Left && lens.Top > lens.Bottom && lens.Near >= 0 && lens.Far > lens.Near) ||
                !float.IsFinite(lens.Right - lens.Left) || !float.IsFinite(lens.Top - lens.Bottom) || !float.IsFinite(lens.Far - lens.Near))
                throw new RenderContractException("THREE_ORTHOGRAPHIC_PROJECTION", "OrthographicCamera requires finite left < right, bottom < top and 0 ≤ near < far.");
            var matrix = N.Matrix4x4.CreateOrthographicOffCenter(lens.Left, lens.Right, lens.Bottom, lens.Top, lens.Near, lens.Far);
            matrix.M33 *= 2;
            matrix.M43 = matrix.M43 * 2 - 1;
            projectionMatrix.set(matrix);
            projectionMatrixInverse.copy(projectionMatrix).invert();
        }

        public override void updateMatrixWorld() => _ = View();

        internal N.Matrix4x4 View()
        {
            RefreshAncestors();
            if (!N.Matrix4x4.Invert(World, out var view))
                throw new RenderContractException("THREE_CAMERA_TRANSFORM", "OrthographicCamera matrixWorld is singular.");
            matrixWorldInverse.set(view);
            return view;
        }

        internal ForwardCamera Forward(N.Matrix4x4 view, N.Matrix4x4 projection, N.Vector4? clear = null, TextureType? depth = null)
        {
            var clip = N.Matrix4x4.Identity;
            clip.M22 = -1;
            clip.M33 = clip.M43 = .5f;
            return new(view * projection * clip, World.Translation,
                N.Vector3.Normalize(N.Vector3.TransformNormal(N.Vector3.UnitZ, World)),
                true, N.Matrix4x4.Identity, N.Vector3.UnitY, N.Vector3.Zero, 0, 0, 1)
                { ClearColor = clear, ThreeDepthType = depth };
        }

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
