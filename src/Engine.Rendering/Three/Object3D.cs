using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    /// <summary>A transform node in a right-handed, Y-up hierarchy.</summary>
    public partial class Object3D
    {
        private readonly List<Object3D> nodes = [];
        private readonly IReadOnlyList<Object3D> childView;
        private N.Vector3 lastPosition, lastScale;
        private N.Quaternion lastRotation;
        private TransformTable? transforms;
        private int slot;
        private sealed class DetachedPose { internal N.Matrix4x4 Local, World; }
        private DetachedPose? detached = new();
        // Kept while bound, so a subtree moved between scenes every frame (shadowScene.add(group); render; scene.add(group))
        // does not allocate a pose per node on each removal.
        private DetachedPose? sparePose;
        private ref N.Matrix4x4 local => ref (transforms is null ? ref detached!.Local : ref transforms.Local[slot]);
        private bool initialized, isVisible = true;

        public Vector3 position { get; } = new();
        public Euler rotation { get; } = new();
        public Quaternion quaternion { get; } = new();
        public Vector3 scale { get; } = new(1, 1, 1);
        private Matrix4? exposedMatrix;
        public Matrix4 matrix
        {
            get
            {
                if (exposedMatrix is null)
                {
                    exposedMatrix = new();
                    if (initialized) exposedMatrix.WriteLocal(local);
                    exposedMatrix.elements.Table = transforms;
                    exposedMatrix.elements.Slot = slot;
                }
                return exposedMatrix;
            }
        }
        public Vector3 up { get; } = new(0, 1, 0);
        public bool isObject3D => true;
        public bool isMesh => this is Mesh and not (Points or Sprite);
        public bool isInstancedMesh => this is InstancedMesh;
        public bool isGroup => this is Group;
        public bool isScene => this is Scene;
        public bool isCamera => isPerspectiveCamera || isOrthographicCamera;
        public bool isPerspectiveCamera => this is PerspectiveCamera;
        public bool isOrthographicCamera => this is OrthographicCamera;
        public bool isLight => this is Light;
        public bool isAmbientLight => this is AmbientLight;
        public bool isHemisphereLight => this is HemisphereLight;
        public bool isDirectionalLight => this is DirectionalLight;
        public bool isPointLight => this is PointLight;
        public bool isSpotLight => this is SpotLight;
        public bool isRectAreaLight => this is RectAreaLight;
        internal void InvalidateDraw()
        {
            if (transforms is not null) transforms.DrawChanged = true;
        }
        public bool castShadow { get; set { if (value != field) InvalidateDraw(); field = value; } }
        public bool receiveShadow { get; set { if (value != field) InvalidateDraw(); field = value; } }
        /// <summary>Ascending draw priority within the opaque or transparent queue.</summary>
        public double renderOrder
        {
            get;
            set
            {
                if (!double.IsFinite(value))
                    throw new RenderContractException("THREE_RENDER_ORDER", "Object3D.renderOrder requires a finite number.");
                if (value != field) InvalidateDraw();
                field = value;
            }
        }
        public ObjectUserData userData => field ??= new();

        /// <summary>Include this object and its descendants in subsequent render calls.</summary>
        public bool visible
        {
            get => isVisible;
            set
            {
                if (isVisible == value) return;
                isVisible = value;
                int delta = value ? -1 : 1;
                for (Object3D? node = this; node is not null; node = node.parent) node.HiddenSubtreeCount += delta;
            }
        }
        public Object3D? parent { get; private set; }
        public IReadOnlyList<Object3D> children => childView;
        internal int TreeRevision { get; private set; }
        /// <summary>Bound to row <paramref name="index"/> of <paramref name="table"/>.</summary>
        internal bool BoundTo(TransformTable table, int index) => ReferenceEquals(transforms, table) && slot == index;
        /// <summary>Holds its pose outside any renderer table (removed from its scene since the last Collect).</summary>
        internal bool TransformsDetached => transforms is null;
        internal int HiddenSubtreeCount { get; private set; }
        internal N.Matrix4x4 World => transforms is null ? detached!.World : transforms.World[slot];

        internal void BindTransforms(TransformTable table, int index)
        {
            if (transforms is not null) transforms.Displaced = true;
            table.Local[index] = local;
            table.World[index] = World;
            position.Bind(table, table.Position, index);
            quaternion.Bind(table, index);
            scale.Bind(table, table.Scale, index);
            sparePose = detached ?? sparePose;
            (transforms, slot, detached) = (table, index, null);
            if (exposedMatrix is not null)
            {
                exposedMatrix.elements.Table = table;
                exposedMatrix.elements.Slot = index;
            }
        }

        // Removed nodes can outlive the renderer. Keep their handles and values,
        // without retaining the old scene's transform arrays through a single leaf.
        private void UnbindTransforms()
        {
            if (transforms is null) return;
            transforms.Displaced = true;
            var pose = sparePose ?? new();
            (pose.Local, pose.World) = (local, World);
            (detached, sparePose) = (pose, null);
            position.Unbind();
            quaternion.Unbind();
            scale.Unbind();
            if (exposedMatrix is not null) exposedMatrix.elements.Table = null;
            transforms = null;
        }

        private void UnbindSubtree()
        {
            UnbindTransforms();
            foreach (var child in nodes) child.UnbindSubtree();
        }

        public Object3D()
        {
            childView = nodes.AsReadOnly();
            rotation.Changed = () => quaternion.set(rotation.ToQuaternion(), notify: false);
            quaternion.Changed = () => rotation.Read(quaternion.value);
        }

        public Object3D add(Object3D child)
        {
            ArgumentNullException.ThrowIfNull(child);
            for (Object3D? ancestor = this; ancestor is not null; ancestor = ancestor.parent)
                if (ReferenceEquals(ancestor, child))
                    throw new RenderContractException("THREE_OBJECT_CYCLE", "Object3D.add would create a cycle.");
            child.removeFromParent();
            child.parent = this;
            nodes.Add(child);
            MarkTree(child.HiddenSubtreeCount);
            return this;
        }

        public Object3D add(params Object3D[] objects)
        {
            foreach (var child in objects) add(child);
            return this;
        }

        public Object3D remove(Object3D child)
        {
            if (nodes.Remove(child))
            {
                Object3D root = this;
                while (root.parent is { } up) root = up;
                MaterialAssignments.NoteRemoved(child, root);
                child.parent = null;
                if (child.transforms is not null) child.UnbindSubtree();
                MarkTree(-child.HiddenSubtreeCount);
            }
            return this;
        }

        public Object3D removeFromParent()
        {
            parent?.remove(this);
            return this;
        }

        private void MarkTree(int hiddenDelta)
        {
            for (Object3D? node = this; node is not null; node = node.parent)
            {
                node.TreeRevision++;
                node.HiddenSubtreeCount += hiddenDelta;
            }
        }

        public void updateMatrix()
        {
            (lastPosition, lastRotation, lastScale) = (position.value, quaternion.value, scale.value);
            local = Matrix4.Compose(position, quaternion, scale);
            matrix.set(local);
            // A detached object's matrix can be read now. The world still needs refreshing.
            initialized = false;
        }

        public virtual void updateMatrixWorld()
        {
            RefreshAncestors();
            RefreshDescendants();
        }

        internal bool RefreshWorld(bool parentChanged, bool inTraversal = false)
        {
            var p = position.value;
            var q = quaternion.value;
            var s = scale.value;
            bool localChanged;
            if (matrixAutoUpdate)
            {
                localChanged = !initialized || p != lastPosition || q != lastRotation || s != lastScale;
                if (localChanged)
                {
                    (lastPosition, lastRotation, lastScale) = (p, q, s);
                    initialized = true;
                    local = Matrix4.Compose(position, quaternion, scale);
                    exposedMatrix?.WriteLocal(local);
                }
            }
            else
            {
                // matrixAutoUpdate = false: use matrix as written by updateMatrix() or the author.
                var written = matrix.value;
                localChanged = !initialized || written != local;
                (local, initialized) = (written, true);
            }
            if (!localChanged && !parentChanged && !ParentMoved) return false;
            if (transforms is { } table)
            {
                int pIndex = table.Parent[slot];
                table.World[slot] = inTraversal && pIndex >= 0 ? local * table.World[pIndex] :
                    parent is null ? local : local * parent.World;
                if (!inTraversal) table.Mark(slot);
            }
            else detached!.World = parent is null ? local : local * parent.World;
            WorldUpdated();
            return true;
        }

        internal void RefreshAncestors(bool forceWorld = false)
        {
            parent?.RefreshAncestors(forceWorld);
            // A detached camera can be refreshed independently of scene traversal.
            RefreshWorld(forceWorld || parent is not null);
        }

        public void lookAt(double x, double y, double z) => lookAt(new Vector3(x, y, z));

        public void lookAt(Vector3 target)
        {
            RefreshAncestors();
            var z = isCamera || isRectAreaLight ? World.Translation - target.value : target.value - World.Translation;
            z = z.LengthSquared() == 0 ? N.Vector3.UnitZ : N.Vector3.Normalize(z);
            var x = N.Vector3.Cross(up.value, z);
            if (x.LengthSquared() < 1e-12f)
            {
                z += MathF.Abs(z.Z) > .999f ? N.Vector3.UnitX * .0001f : N.Vector3.UnitZ * .0001f;
                z = N.Vector3.Normalize(z);
                x = N.Vector3.Cross(up.value, z);
            }
            x = N.Vector3.Normalize(x);
            var y = N.Vector3.Cross(z, x);
            var orientation = N.Quaternion.CreateFromRotationMatrix(new(
                x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1));
            if (parent is not null)
            {
                if (!N.Matrix4x4.Decompose(parent.World, out var s, out var q, out _) ||
                    MathF.Abs(s.X - s.Y) > .0001f || MathF.Abs(s.X - s.Z) > .0001f)
                    throw ThreeContract.Unsupported("Object3D.lookAt with a non-uniformly scaled parent");
                orientation = N.Quaternion.Inverse(q) * orientation;
            }
            quaternion.set(orientation);
        }
    }

    public sealed partial class Scene : Object3D
    {
        public object? background
        {
            get;
            // Keep the hex assignment supported when background accepted Color directly.
            set => field = value is int hex ? new Color(hex) : value;
        }
        public SceneFog? fog { get; set; }
    }
    public partial class Group : Object3D;

    /// <summary>A drawable reference to shared geometry and a shared material.</summary>
    public partial class Mesh(BufferGeometry geometry, Material material) : Object3D
    {
        public bool frustumCulled { get; set { if (value != field) InvalidateDraw(); field = value; } } = true;
        public BufferGeometry geometry
        {
            get;
            set { if (!ReferenceEquals(field, value)) InvalidateDraw(); field = value; }
        } = geometry ?? throw new ArgumentNullException(nameof(geometry));
        private Material assignedMaterial = MarkScreenPlane(geometry, material ?? throw new ArgumentNullException(nameof(material)));

        // A screen-plane mesh created in ThreeScene.Create() is cooked as a fullscreen pass (see WebGLRenderer.render).
        private static Material MarkScreenPlane(BufferGeometry? geometry, Material material)
        {
            if (resourceRegistration is not null && geometry is not null && material is ShaderMaterial { CustomVertexShader: true } shader &&
                shader.FullscreenVarying is not null && WebGLRenderer.CoversScreen(geometry))
                shader.UsedAsQuad = true;
            return material;
        }
        public Material material
        {
            get => assignedMaterial;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                if (assignedMaterial == value) return;
                if (!assignedMaterial.visible || !value.visible) Interlocked.Increment(ref materialSelectionRevision);
                var previous = assignedMaterial;
                assignedMaterial = value;
                InvalidateDraw();
                MaterialAssignments.Note(this, previous);
            }
        }
    }

    /// <summary>The matrices shared by PerspectiveCamera and OrthographicCamera, for code that takes either.</summary>
    public abstract class Camera : Object3D
    {
        private protected Camera() { }
        public Matrix4 projectionMatrix { get; } = new();
        /// <summary>The inverse of projectionMatrix, updated by updateProjectionMatrix as in Three.js.</summary>
        public Matrix4 projectionMatrixInverse { get; } = new();
        /// <summary>Written by updateMatrixWorld and by rendering, as in Three.js.</summary>
        public Matrix4 matrixWorldInverse { get; } = new();
    }

    /// <summary>A perspective camera with vertical FOV in degrees and a WebGL-style projection matrix.</summary>
    public sealed partial class PerspectiveCamera : Camera
    {
        private float fieldOfView, aspectRatio, nearPlane, farPlane;
        public double fov { get => fieldOfView; set => fieldOfView = ToFloat(value); }
        public double aspect { get => aspectRatio; set => aspectRatio = ToFloat(value); }
        public double near { get => nearPlane; set => nearPlane = ToFloat(value); }
        public double far { get => farPlane; set => farPlane = ToFloat(value); }

        public PerspectiveCamera(double fov = 50, double aspect = 1, double near = .1, double far = 2000)
        {
            (this.fov, this.aspect, this.near, this.far) = (fov, aspect, near, far);
            updateProjectionMatrix();
        }

        public void updateProjectionMatrix()
        {
            var (fov, aspect, near, far) = (fieldOfView, aspectRatio, nearPlane, farPlane);
            if (fov is <= 0 or >= 180 || !float.IsFinite(fov) || aspect <= 0 || !float.IsFinite(aspect) ||
                near <= 0 || !float.IsFinite(near) || !(far > near))
                throw new RenderContractException("THREE_CAMERA_PROJECTION", "PerspectiveCamera requires 0 < fov < 180, aspect > 0 and 0 < near < far.");
            var a = float.IsPositiveInfinity(far) ? -1 : -(far + near) / (far - near);
            var b = float.IsPositiveInfinity(far) ? -2 * near : -2 * far * near / (far - near);
            if (zoom == 1 && view is null && filmOffset == 0)
            {
                var y = 1 / MathF.Tan(fov * (MathF.PI / 360));
                projectionMatrix.set(new N.Matrix4x4(y / aspect, 0, 0, 0, 0, y, 0, 0, 0, 0, a, -1, 0, 0, b, 0));
                projectionMatrixInverse.copy(projectionMatrix).invert();
                return;
            }
            if (!(zoom > 0) || !double.IsFinite(zoom) || !double.IsFinite(filmOffset))
                throw new RenderContractException("THREE_CAMERA_PROJECTION", "PerspectiveCamera.zoom must be finite and > 0, and filmOffset finite.");
            // Near-plane window of the symmetric frustum, narrowed by zoom, then cropped by the view offset.
            double top = near * Math.Tan(fov * Math.PI / 360) / zoom, height = 2 * top, width = aspect * height, left = -.5 * width;
            if (view is { } v)
            {
                left += v.OffsetX * width / v.FullWidth;
                top -= v.OffsetY * height / v.FullHeight;
                width *= v.Width / v.FullWidth;
                height *= v.Height / v.FullHeight;
            }
            if (filmOffset != 0) left += near * filmOffset / getFilmWidth();
            double right = left + width, bottom = top - height;
            projectionMatrix.set(new N.Matrix4x4(
                (float)(2 * near / width), 0, 0, 0,
                0, (float)(2 * near / height), 0, 0,
                (float)((right + left) / width), (float)((top + bottom) / height), a, -1,
                0, 0, b, 0));
            projectionMatrixInverse.copy(projectionMatrix).invert();
        }

        internal sealed record ViewOffset(double FullWidth, double FullHeight, double OffsetX, double OffsetY, double Width, double Height);
        internal ViewOffset? view;
        /// <summary>Divides the field of view. Call updateProjectionMatrix after changing it.</summary>
        public double zoom { get; set; } = 1;
        public double focus { get; set; } = 10;
        /// <summary>Film height (mm) for the larger image side, used by setFocalLength/getFocalLength.</summary>
        public double filmGauge { get; set; } = 35;
        /// <summary>Horizontal film shift in mm; shifts the image without rotating the camera.</summary>
        public double filmOffset { get; set; }

        public double getFilmWidth() => filmGauge * Math.Min(aspect, 1);
        public double getFilmHeight() => filmGauge / Math.Max(aspect, 1);

        /// <summary>Set fov from a focal length in mm on the current filmGauge (35 mm film by default).</summary>
        public void setFocalLength(double focalLength)
        {
            fov = 360 / Math.PI * Math.Atan(.5 * getFilmHeight() / focalLength);
            updateProjectionMatrix();
        }
        public double getFocalLength() => .5 * getFilmHeight() / Math.Tan(fov * Math.PI / 360);
        public double getEffectiveFOV() => 360 / Math.PI * Math.Atan(Math.Tan(fov * Math.PI / 360) / zoom);

        /// <summary>Render the sub-rectangle (x, y, width, height) of a full fullWidth × fullHeight image, as tiled multi-monitor views do.</summary>
        public void setViewOffset(double fullWidth, double fullHeight, double x, double y, double width, double height)
        {
            if (!(fullWidth > 0 && fullHeight > 0 && width > 0 && height > 0) || !double.IsFinite(x + y + fullWidth + fullHeight + width + height))
                throw new RenderContractException("THREE_CAMERA_VIEW_OFFSET", "setViewOffset requires finite positive sizes.");
            aspect = fullWidth / fullHeight;
            view = new(fullWidth, fullHeight, x, y, width, height);
            updateProjectionMatrix();
        }

        public void clearViewOffset()
        {
            view = null;
            updateProjectionMatrix();
        }

        public new PerspectiveCamera clone(bool recursive = true) => (PerspectiveCamera)base.clone(recursive);

        public override void updateMatrixWorld() => matrixWorldInverse.set(View());

        internal N.Matrix4x4 View()
        {
            RefreshAncestors();
            if (!N.Matrix4x4.Invert(World, out var view))
                throw new RenderContractException("THREE_CAMERA_TRANSFORM", "PerspectiveCamera matrixWorld is singular.");
            matrixWorldInverse.set(view);
            return view;
        }

        internal ForwardCamera Forward(N.Matrix4x4 view, N.Matrix4x4 projection, N.Vector4? clear = null, TextureType? depth = null)
        {
            // OpenGL clip Y and depth [-w,w] become Vulkan -Y and [0,w].
            var clip = N.Matrix4x4.Identity;
            clip.M22 = -1;
            clip.M33 = clip.M43 = .5f;
            return new(view * projection * clip, World.Translation,
                N.Vector3.Normalize(N.Vector3.TransformNormal(N.Vector3.UnitZ, World)),
                false, N.Matrix4x4.Identity, N.Vector3.UnitY, N.Vector3.Zero, 0, 0, 1)
                { ClearColor = clear, ThreeDepthType = depth };
        }
    }

    internal static class ThreeContract
    {
        internal static RenderContractException Unsupported(string subject, string? hint = null)
            => new("THREE_UNSUPPORTED", subject) { Hint = hint };
    }
}
