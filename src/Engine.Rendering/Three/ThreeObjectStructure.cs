using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    /// <summary>A 32-bit membership mask. A mesh is drawn by a camera when their masks share a bit.</summary>
    public sealed class Layers
    {
        // Objects whose mask is not the default layer 0. While none exist the renderer skips the layer walk.
        internal static int NonDefaultCount;
        private int bits = 1;
        public int mask
        {
            get => bits;
            set
            {
                if (bits == value) return;
                if (bits == 1) Interlocked.Increment(ref NonDefaultCount);
                else if (value == 1) Interlocked.Decrement(ref NonDefaultCount);
                bits = value;
            }
        }

        private static int Bit(int layer) => layer is >= 0 and < 32
            ? 1 << layer : throw new RenderContractException("THREE_LAYER", "Layers use channels 0 to 31.");
        public void set(int layer) => mask = Bit(layer);
        public void enable(int layer) => mask = bits | Bit(layer);
        public void enableAll() => mask = -1;
        public void toggle(int layer) => mask = bits ^ Bit(layer);
        public void disable(int layer) => mask = bits & ~Bit(layer);
        public void disableAll() => mask = 0;
        public bool test(Layers layers) => (bits & (layers ?? throw new ArgumentNullException(nameof(layers))).bits) != 0;
        public bool isEnabled(int layer) => (bits & Bit(layer)) != 0;
    }

    public partial class Object3D
    {
        private static int objectIdCounter;
        private static long worldRevisionCounter;
        internal static int BeforeRenderCount;
        private long worldRevision, parentRevisionSeen;
        private Matrix4? worldMatrix;
        private Action<WebGLRenderer, Scene, Object3D, BufferGeometry, Material, object?>? beforeRender, afterRender;

        /// <summary>A process-unique integer, as Three.js assigns in creation order.</summary>
        public int id { get; } = Interlocked.Increment(ref objectIdCounter);
        public string uuid { get; } = Guid.NewGuid().ToString().ToUpperInvariant();
        public Layers layers { get; } = new();
        /// <summary>When false, the renderer uses <see cref="matrix"/> as set by updateMatrix() or a direct write.</summary>
        public bool matrixAutoUpdate
        {
            get;
            set { field = value; transforms?.Mark(slot); }
        } = true;
        public static Vector3 DEFAULT_UP => new(0, 1, 0);

        /// <summary>The world transform. Reading it refreshes this object's ancestors and itself.</summary>
        public Matrix4 matrixWorld
        {
            get
            {
                RefreshAncestors();
                return (worldMatrix ??= new()).set(World);
            }
        }

        /// <summary>
        /// Called once per renderer.render (or CubeCamera.update) for each visible mesh on a layer the camera sees,
        /// while the frame is recorded and before its draw is submitted. Frustum culling happens later on the GPU
        /// side, so culled meshes are still called.
        /// </summary>
        public Action<WebGLRenderer, Scene, Object3D, BufferGeometry, Material, object?>? onBeforeRender
        {
            get => beforeRender;
            set
            {
                if ((beforeRender is null) != (value is null)) Interlocked.Add(ref BeforeRenderCount, value is null ? -1 : 1);
                beforeRender = value;
            }
        }

        /// <summary>Called right after the mesh's render call is recorded (see onBeforeRender).</summary>
        public Action<WebGLRenderer, Scene, Object3D, BufferGeometry, Material, object?>? onAfterRender
        {
            get => afterRender;
            set
            {
                if ((afterRender is null) != (value is null)) Interlocked.Add(ref BeforeRenderCount, value is null ? -1 : 1);
                afterRender = value;
            }
        }

        internal bool HasRenderCallbacks => beforeRender is not null || afterRender is not null;
        internal void BeforeRender(WebGLRenderer r, Scene s, Object3D c, BufferGeometry g, Material m) => beforeRender?.Invoke(r, s, c, g, m, null);
        internal void AfterRender(WebGLRenderer r, Scene s, Object3D c, BufferGeometry g, Material m) => afterRender?.Invoke(r, s, c, g, m, null);

        // A child compares its parent's world revision so that a parent refreshed outside the renderer
        // (lookAt, getWorldPosition, matrixWorld) still moves every child on the next refresh.
        private bool ParentMoved => parent is not null && parent.worldRevision != parentRevisionSeen;
        private void WorldUpdated()
        {
            parentRevisionSeen = parent?.worldRevision ?? 0;
            worldRevision = Interlocked.Increment(ref worldRevisionCounter);
        }

        public void updateMatrixWorld(bool force)
        {
            _ = force;
            updateMatrixWorld();
        }

        public void updateWorldMatrix(bool updateParents, bool updateChildren)
        {
            if (updateParents) RefreshAncestors();
            else RefreshWorld(parent is not null);
            if (updateChildren) RefreshDescendants();
        }

        internal void RefreshDescendants()
        {
            var pending = new Stack<Object3D>();
            foreach (var child in children) pending.Push(child);
            while (pending.TryPop(out var node))
            {
                node.RefreshWorld(false);
                foreach (var child in node.children) pending.Push(child);
            }
        }

        public Vector3 getWorldPosition(Vector3 target)
        {
            ArgumentNullException.ThrowIfNull(target);
            RefreshAncestors();
            return target.set(World.Translation);
        }

        public Quaternion getWorldQuaternion(Quaternion target)
        {
            ArgumentNullException.ThrowIfNull(target);
            RefreshAncestors();
            N.Matrix4x4.Decompose(World, out _, out var rotation, out _);
            return target.set(rotation);
        }

        public Vector3 getWorldScale(Vector3 target)
        {
            ArgumentNullException.ThrowIfNull(target);
            RefreshAncestors();
            N.Matrix4x4.Decompose(World, out var s, out _, out _);
            return target.set(s);
        }

        /// <summary>The world +Z axis of an object; cameras return the viewing direction (world −Z).</summary>
        public Vector3 getWorldDirection(Vector3 target)
        {
            ArgumentNullException.ThrowIfNull(target);
            RefreshAncestors();
            var axis = N.Vector3.TransformNormal(isCamera ? -N.Vector3.UnitZ : N.Vector3.UnitZ, World);
            return target.set(axis.LengthSquared() == 0 ? axis : N.Vector3.Normalize(axis));
        }

        public Vector3 localToWorld(Vector3 vector)
        {
            ArgumentNullException.ThrowIfNull(vector);
            RefreshAncestors();
            return vector.set(N.Vector3.Transform(vector.value, World));
        }

        public Vector3 worldToLocal(Vector3 vector)
        {
            ArgumentNullException.ThrowIfNull(vector);
            RefreshAncestors();
            if (!N.Matrix4x4.Invert(World, out var inverse))
                throw new RenderContractException("THREE_OBJECT_TRANSFORM", $"Object3D.worldToLocal: '{name}' has a singular matrixWorld.");
            return vector.set(N.Vector3.Transform(vector.value, inverse));
        }

        /// <summary>Add <paramref name="child"/> to this object while keeping its world transform.</summary>
        public Object3D attach(Object3D child)
        {
            ArgumentNullException.ThrowIfNull(child);
            child.RefreshAncestors();
            var childWorld = child.World;
            RefreshAncestors();
            if (!N.Matrix4x4.Invert(World, out var inverse))
                throw new RenderContractException("THREE_OBJECT_TRANSFORM", $"Object3D.attach: '{name}' has a singular matrixWorld.");
            if (!N.Matrix4x4.Decompose(childWorld * inverse, out var s, out var q, out var t))
                throw ThreeContract.Unsupported("Object3D.attach with a sheared relative transform", "Use uniform scale on the old and new parents.");
            add(child);
            child.position.set(t);
            child.quaternion.set(q);
            child.scale.set(s);
            return this;
        }

        public Object3D? getObjectById(int id)
        {
            var pending = new Stack<Object3D>();
            pending.Push(this);
            while (pending.TryPop(out var node))
            {
                if (node.id == id) return node;
                for (int i = node.children.Count - 1; i >= 0; i--) pending.Push(node.children[i]);
            }
            return null;
        }

        public void traverseVisible(Action<Object3D> callback)
        {
            ArgumentNullException.ThrowIfNull(callback);
            if (!visible) return;
            callback(this);
            foreach (var child in children.ToArray()) child.traverseVisible(callback);
        }

        public void traverseAncestors(Action<Object3D> callback)
        {
            ArgumentNullException.ThrowIfNull(callback);
            for (var node = parent; node is not null; node = node.parent) callback(node);
        }

        public Object3D clear()
        {
            while (children.Count != 0) remove(children[^1]);
            return this;
        }

        public Object3D translateOnAxis(Vector3 axis, double distance)
        {
            position.set(position.value + N.Vector3.Transform(axis.value, quaternion.value) * ToFloat(distance));
            return this;
        }
        public Object3D translateX(double distance) => translateOnAxis(new(1, 0, 0), distance);
        public Object3D translateY(double distance) => translateOnAxis(new(0, 1, 0), distance);
        public Object3D translateZ(double distance) => translateOnAxis(new(0, 0, 1), distance);
        public Object3D rotateOnAxis(Vector3 axis, double angle)
        {
            quaternion.set(quaternion.value * N.Quaternion.CreateFromAxisAngle(axis.value, ToFloat(angle)));
            return this;
        }
        public Object3D rotateOnWorldAxis(Vector3 axis, double angle)
        {
            quaternion.set(N.Quaternion.CreateFromAxisAngle(axis.value, ToFloat(angle)) * quaternion.value);
            return this;
        }
        public Object3D rotateX(double angle) => rotateOnAxis(new(1, 0, 0), angle);
        public Object3D rotateY(double angle) => rotateOnAxis(new(0, 1, 0), angle);
        public Object3D rotateZ(double angle) => rotateOnAxis(new(0, 0, 1), angle);
        public Object3D applyMatrix4(Matrix4 matrix)
        {
            if (!N.Matrix4x4.Decompose(Matrix4.Compose(position, quaternion, scale) * matrix.value, out var s, out var q, out var t))
                throw ThreeContract.Unsupported("Object3D.applyMatrix4 with shear");
            position.set(t); quaternion.set(q); scale.set(s);
            return this;
        }
        public Object3D applyQuaternion(Quaternion q)
        {
            quaternion.set(q.value * quaternion.value);
            return this;
        }
        public Object3D setRotationFromQuaternion(Quaternion q) { quaternion.copy(q); return this; }
        public Object3D setRotationFromEuler(Euler e) { quaternion.setFromEuler(e); return this; }
        public Object3D setRotationFromAxisAngle(Vector3 axis, double angle) { quaternion.setFromAxisAngle(axis, angle); return this; }

        /// <summary>
        /// Copy transform, flags, name, layers and userData from <paramref name="source"/>, and (when recursive) add clones
        /// of its children. Mesh copies also take the shared geometry and material.
        /// </summary>
        public virtual Object3D copy(Object3D source, bool recursive = true)
        {
            ArgumentNullException.ThrowIfNull(source);
            name = source.name;
            up.copy(source.up);
            position.copy(source.position);
            rotation.order = source.rotation.order;
            quaternion.copy(source.quaternion);
            scale.copy(source.scale);
            matrix.copy(source.matrix);
            matrixAutoUpdate = source.matrixAutoUpdate;
            layers.mask = source.layers.mask;
            visible = source.visible;
            castShadow = source.castShadow;
            receiveShadow = source.receiveShadow;
            renderOrder = source.renderOrder;
            if (source.userData.Count != 0) userData.CopyFrom(source.userData);
            if (recursive)
                foreach (var child in source.children) add(child.clone());
            return this;
        }

        /// <summary>A new object of the same type with this object's state (see copy). Geometry and materials are shared.</summary>
        public Object3D clone(bool recursive = true) => CreateClone().copy(this, recursive);

        private protected virtual Object3D CreateClone() => GetType() == typeof(Object3D)
            ? new Object3D()
            : throw ThreeContract.Unsupported($"Object3D.clone on {GetType().Name}", "Create a new object and copy its settings, or clone its parent Group or Mesh.");
    }

    public sealed partial class Scene
    {
        private protected override Object3D CreateClone() => new Scene();
        public new Scene clone(bool recursive = true) => (Scene)base.clone(recursive);
    }

    public sealed partial class Group
    {
        private protected override Object3D CreateClone() => new Group();
        public new Group clone(bool recursive = true) => (Group)base.clone(recursive);
    }

    public partial class Mesh
    {
        private protected override Object3D CreateClone() => GetType() == typeof(Mesh)
            ? new Mesh(geometry, material)
            : throw ThreeContract.Unsupported($"Object3D.clone on {GetType().Name}", "Create a new object with the same geometry and material.");
        public new Mesh clone(bool recursive = true) => (Mesh)base.clone(recursive);

        public override Object3D copy(Object3D source, bool recursive = true)
        {
            base.copy(source, recursive);
            if (source is Mesh mesh)
            {
                geometry = mesh.geometry;
                material = mesh.material;
                frustumCulled = mesh.frustumCulled;
            }
            return this;
        }
    }

    public sealed partial class PerspectiveCamera
    {
        private protected override Object3D CreateClone() => new PerspectiveCamera(fov, aspect, near, far);

        public override Object3D copy(Object3D source, bool recursive = true)
        {
            base.copy(source, recursive);
            if (source is PerspectiveCamera camera)
            {
                (fov, aspect, near, far, zoom, focus, filmGauge, filmOffset) =
                    (camera.fov, camera.aspect, camera.near, camera.far, camera.zoom, camera.focus, camera.filmGauge, camera.filmOffset);
                view = camera.view;
                updateProjectionMatrix();
                projectionMatrix.copy(camera.projectionMatrix);
            }
            return this;
        }
    }
}
