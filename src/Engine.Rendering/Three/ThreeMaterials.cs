using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    public abstract partial class Material
    {
        public string name { get; set; } = "";
        public Side side { get; set; } = FrontSide;
        public bool transparent { get; set; }
        public double opacity { get; set; } = 1;
        private bool isVisible = true;
        public bool visible
        {
            get => isVisible;
            set
            {
                if (isVisible == value) return;
                isVisible = value;
                Interlocked.Increment(ref materialSelectionRevision);
            }
        }
        internal int Revision { get; private set; }
        internal bool Disposed { get; private set; }
        public bool needsUpdate { set { if (value) Revision++; } }
        public void dispose()
        {
            if (Disposed) return;
            Disposed = true;
            Interlocked.Increment(ref materialLifetimeRevision);
        }

        internal void CheckAlive()
        {
            if (Disposed)
                throw UnsupportedProperty(GetType().Name + ".dispose() on a material still in use", "Remove it from the scene before disposing it.");
        }
    }

    public abstract class MeshColorMaterialParameters : MaterialBlendingParameters
    {
        public Color color { get; init; } = new(0xffffff);
        public Texture? map { get; init; }
        public Side side { get; init; } = FrontSide;
        public bool transparent { get; init; }
        public double opacity { get; init; } = 1;
        public bool visible { get; init; } = true;
        public bool fog { get; init; } = true;
        public bool depthWrite { get; init; } = true;
        public bool depthTest { get; init; } = true;
        public bool wireframe { get; init; }
    }

    public sealed class MeshBasicMaterialParameters : MeshColorMaterialParameters;

    public abstract class MeshLitMaterialParameters : MeshColorMaterialParameters
    {
        public Color emissive { get; init; } = new(0x000000);
        public double emissiveIntensity { get; init; } = 1;
        public bool flatShading { get; init; }
    }

    public sealed class MeshLambertMaterialParameters : MeshLitMaterialParameters;
    public sealed class MeshStandardMaterialParameters : MeshLitMaterialParameters
    {
        public double roughness { get; init; } = 1;
        public double metalness { get; init; }
        public Texture? envMap { get; init; }
    }

    public sealed class MeshPhongMaterialParameters : MeshLitMaterialParameters
    {
        public Color specular { get; init; } = new(0x111111);
        public double shininess { get; init; } = 30;
    }

    public abstract class MeshColorMaterial : Material
    {
        private protected MeshColorMaterial(MeshColorMaterialParameters parameters)
        {
            color = parameters.color.clone();
            (map, side, transparent, opacity, visible, fog, depthWrite, depthTest, wireframe) =
                (parameters.map, parameters.side, parameters.transparent, parameters.opacity, parameters.visible,
                 parameters.fog, parameters.depthWrite, parameters.depthTest, parameters.wireframe);
            InitializeBlend(parameters);
            resourceRegistration?.ForwardMaterials.Add(this);
        }

        public Color color { get; set; }
        public Texture? map { get; set; }
        public bool fog { get; set; }
        public bool depthWrite { get; set; }
        public bool depthTest { get; set; }
        public bool wireframe { get; set; }
    }

    public sealed class MeshBasicMaterial(MeshBasicMaterialParameters? parameters = null)
        : MeshColorMaterial(parameters ?? new());

    public abstract class MeshLitMaterial : MeshColorMaterial
    {
        private protected MeshLitMaterial(MeshLitMaterialParameters parameters) : base(parameters)
            => (emissive, emissiveIntensity, flatShading) =
                (parameters.emissive.clone(), parameters.emissiveIntensity, parameters.flatShading);

        public Color emissive { get; set; }
        public double emissiveIntensity { get; set; }
        public bool flatShading { get; set; }
    }

    public sealed class MeshLambertMaterial(MeshLambertMaterialParameters? parameters = null)
        : MeshLitMaterial(parameters ?? new());

    public sealed partial class MeshStandardMaterial : MeshLitMaterial
    {
        public MeshStandardMaterial(MeshStandardMaterialParameters? parameters = null) : base(parameters ?? new())
            => (roughness, metalness, envMap) = (parameters?.roughness ?? 1, parameters?.metalness ?? 0, parameters?.envMap);

        public double roughness { get; set; }
        public double metalness { get; set; }
        public Texture? envMap { get; set; }
    }

    public sealed class MeshPhongMaterial : MeshLitMaterial
    {
        public MeshPhongMaterial(MeshPhongMaterialParameters? parameters = null) : base(parameters ?? new())
            => (specular, shininess) = (parameters?.specular.clone() ?? new(0x111111), parameters?.shininess ?? 30);

        public Color specular { get; set; }
        public double shininess { get; set; }
    }
}
