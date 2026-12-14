using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    public const string AttachedBindMode = "attached";
    public const string DetachedBindMode = "detached";

    /// <summary>A joint of a Skeleton. Animate its position, quaternion and scale like any Object3D.</summary>
    public sealed class Bone : Object3D
    {
        public bool isBone => true;
    }

    /// <summary>Bones and their inverse bind matrices. Without boneInverses, SkinnedMesh.bind computes them from the
    /// bones' world matrices at bind time.</summary>
    public sealed class Skeleton
    {
        public Bone[] bones { get; }
        public Matrix4[] boneInverses { get; private set; }

        public Skeleton(IReadOnlyList<Bone> bones, IReadOnlyList<Matrix4>? boneInverses = null)
        {
            ArgumentNullException.ThrowIfNull(bones);
            this.bones = bones.ToArray();
            if (this.bones.Length == 0 || this.bones.Any(bone => bone is null))
                throw new RenderContractException("THREE_SKELETON_BONES", "Skeleton needs at least one Bone and no null entries.");
            if (this.bones.Length > CpuSkinning.BudgetedMaximumJoints)
                throw new RenderContractException("THREE_SKELETON_BONES", $"Skeleton supports at most {CpuSkinning.BudgetedMaximumJoints} bones.");
            if (boneInverses is not null && boneInverses.Count != this.bones.Length)
                throw new RenderContractException("THREE_SKELETON_INVERSES", "Supply one inverse matrix per bone, or none.");
            this.boneInverses = boneInverses?.Select(m => m.clone()).ToArray() ?? [];
            if (this.boneInverses.Length == 0) calculateInverses();
        }

        public void calculateInverses()
        {
            boneInverses = new Matrix4[bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                bones[i].RefreshAncestors();
                if (!N.Matrix4x4.Invert(bones[i].World, out var inverse))
                    throw new RenderContractException("THREE_SKELETON_INVERSES", $"Bone '{bones[i].name}' has a singular world matrix.");
                boneInverses[i] = new Matrix4().set(inverse);
            }
        }

        /// <summary>Move the bones back to the bind pose given by boneInverses.</summary>
        public void pose()
        {
            for (int i = 0; i < bones.Length; i++)
            {
                if (!N.Matrix4x4.Invert(boneInverses[i].value, out var world)) continue;
                var bone = bones[i];
                var local = world;
                if (bone.parent is { } parent)
                {
                    parent.RefreshAncestors();
                    if (N.Matrix4x4.Invert(parent.World, out var parentInverse)) local = world * parentInverse;
                }
                if (N.Matrix4x4.Decompose(local, out var s, out var q, out var t))
                {
                    bone.position.set(t);
                    bone.quaternion.set(q);
                    bone.scale.set(s);
                }
                bone.RefreshAncestors(forceWorld: true);
            }
        }

        public Bone? getBoneByName(string name) => bones.FirstOrDefault(bone => bone.name == name);
        public void update() { }
        public Skeleton clone() => new(bones, boneInverses);
        public void dispose() { }
    }

    /// <summary>A mesh deformed on the GPU by a Skeleton, with up to four skinIndex/skinWeight influences per vertex.
    /// The Vulkan deformation pass writes the moved vertices once per frame; color, depth and shadow passes all draw them.</summary>
    public sealed class SkinnedMesh(BufferGeometry geometry, Material material) : Mesh(geometry, material)
    {
        public Skeleton? skeleton { get; private set; }
        public string bindMode { get; set; } = AttachedBindMode;
        public Matrix4 bindMatrix { get; } = new();
        public Matrix4 bindMatrixInverse { get; } = new();
        public bool isSkinnedMesh => true;

        public void bind(Skeleton skeleton, Matrix4? bindMatrix = null)
        {
            ArgumentNullException.ThrowIfNull(skeleton);
            this.skeleton = skeleton;
            if (bindMatrix is null)
            {
                updateMatrixWorld();
                foreach (var bone in skeleton.bones) bone.RefreshAncestors(forceWorld: true);
                skeleton.calculateInverses();
                this.bindMatrix.set(World);
            }
            else this.bindMatrix.copy(bindMatrix);
            if (!N.Matrix4x4.Invert(this.bindMatrix.value, out var inverse))
                throw new RenderContractException("THREE_SKIN_BIND", "SkinnedMesh.bind needs an invertible bind matrix.");
            bindMatrixInverse.set(inverse);
            SkinRevision++;
        }

        public void pose() => skeleton?.pose();

        public void normalizeSkinWeights()
        {
            if (geometry.getAttribute("skinWeight") is not { } weights) return;
            for (int i = 0; i < weights.count; i++)
            {
                int o = i * weights.itemSize;
                float sum = 0;
                for (int k = 0; k < weights.itemSize; k++) sum += weights.array[o + k];
                if (sum <= 0) { weights.array[o] = 1; continue; }
                for (int k = 0; k < weights.itemSize; k++) weights.array[o + k] /= sum;
            }
            weights.needsUpdate = true;
        }

        internal int SkinRevision { get; private set; }

        /// <summary>Bone palette in this mesh's local space: v * bindMatrix * boneInverse * boneWorld * bindMatrixInverse.</summary>
        internal (N.Matrix4x4[] InverseBind, N.Matrix4x4[] Pose) Palette()
        {
            var skin = skeleton!;
            var bindInverse = bindMode == AttachedBindMode
                ? (N.Matrix4x4.Invert(World, out var meshInverse) ? meshInverse
                    : throw new RenderContractException("THREE_SKIN_BIND", $"SkinnedMesh '{name}' has a singular world matrix."))
                : bindMatrixInverse.value;
            var bind = bindMatrix.value;
            var inverseBind = new N.Matrix4x4[skin.bones.Length];
            var pose = new N.Matrix4x4[skin.bones.Length];
            for (int i = 0; i < pose.Length; i++)
            {
                inverseBind[i] = Affine(bind * skin.boneInverses[i].value);
                pose[i] = Affine(skin.bones[i].World * bindInverse);
            }
            return (inverseBind, pose);
        }

        private static N.Matrix4x4 Affine(N.Matrix4x4 m)
        {
            (m.M14, m.M24, m.M34, m.M44) = (0, 0, 0, 1);
            return m;
        }
    }

    /// <summary>Three.js draws the bones as lines. Lines are not available in this engine yet.</summary>
    public sealed class SkeletonHelper : Object3D
    {
        public SkeletonHelper(Object3D @object)
            => throw ThreeContract.Unsupported("SkeletonHelper (bone lines)",
                "Remove the helper, or mark bones with small meshes: bone.add(new THREE.Mesh(new THREE.SphereGeometry(0.05), material)).");
    }

    public partial class Mesh
    {
        private double[]? influences;
        private Dictionary<string, int>? dictionary;

        /// <summary>One weight per geometry.morphAttributes target. Written values are read each frame.</summary>
        public double[] morphTargetInfluences
        {
            get
            {
                if (influences is null || influences.Length != geometry.morphAttributes.Count) updateMorphTargets();
                return influences!;
            }
            set => influences = value ?? throw new ArgumentNullException(nameof(value));
        }

        public Dictionary<string, int> morphTargetDictionary
        {
            get
            {
                if (dictionary is null) updateMorphTargets();
                return dictionary!;
            }
            set => dictionary = value ?? throw new ArgumentNullException(nameof(value));
        }

        /// <summary>Size morphTargetInfluences to the geometry's targets and add each target's name (or its index) to
        /// morphTargetDictionary. Entries the author already set for valid indices are kept.</summary>
        public void updateMorphTargets()
        {
            int count = geometry.morphAttributes.Count;
            var previous = influences ?? [];
            influences = new double[count];
            Array.Copy(previous, influences, Math.Min(previous.Length, count));
            var names = new Dictionary<string, int>(StringComparer.Ordinal);
            if (dictionary is not null)
                foreach (var (key, index) in dictionary)
                    if ((uint)index < (uint)count) names[key] = index;
            var targets = geometry.morphAttributes.position ?? geometry.morphAttributes.normal ?? [];
            for (int i = 0; i < count; i++)
            {
                string name = targets[i].name is { Length: > 0 } named ? named : i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                names.TryAdd(name, i);
            }
            dictionary = names;
        }

        internal bool Deforms => this is SkinnedMesh { skeleton: not null } || geometry.morphAttributes.Count != 0;
    }

    public sealed partial class WebGLRenderer
    {
        /// <summary>A per-mesh geometry registration whose GPU binding carries the skin palette or the morph weights.</summary>
        private sealed record Deformation(string Id, BufferGeometry Source, int Revision, int Position, int Normal, int Uv, int Skin,
            int SkinIndexVersion, int SkinWeightVersion)
        {
            internal RenderGpuSkinning? Skinning { get; set; }
            internal N.Matrix4x4[]? Pose { get; set; }
            internal RenderGpuMorph? Morph { get; set; }
            // The target arrays are mutable independently of geometry.Revision. A
            // weight-only edit may reuse the binding only while all targets match.
            private readonly (BufferAttribute Source, int Version)[]? positions = Capture(Source.morphAttributes.position);
            private readonly (BufferAttribute Source, int Version)[]? normals = Capture(Source.morphAttributes.normal);

            private static (BufferAttribute, int)[]? Capture(BufferAttribute[]? targets) =>
                targets?.Select(attribute => (attribute, attribute?.Version ?? -1)).ToArray();

            private static bool Matches((BufferAttribute Source, int Version)[]? prior, BufferAttribute[]? current)
            {
                if (prior is null || current is null) return prior is null && current is null;
                if (prior.Length != current.Length) return false;
                for (int i = 0; i < prior.Length; i++)
                    if (prior[i].Source != current[i] || prior[i].Version != (current[i]?.Version ?? -1)) return false;
                return true;
            }

            internal bool Changed(Mesh mesh)
            {
                var g = mesh.geometry;
                return !ReferenceEquals(Source, g) || Revision != g.Revision || Position != g.PositionVersion || Normal != g.NormalVersion ||
                    Uv != g.UvVersion || Skin != ((mesh as SkinnedMesh)?.SkinRevision ?? 0) ||
                    !Matches(positions, g.morphAttributes.position) || !Matches(normals, g.morphAttributes.normal) ||
                    SkinIndexVersion != (g.getAttribute("skinIndex")?.Version ?? -1) || SkinWeightVersion != (g.getAttribute("skinWeight")?.Version ?? -1);
            }
        }

        private Dictionary<Mesh, Deformation> deformations = new();

        private Deformation CreateDeformation(Mesh mesh, string id, out ForwardMesh forward)
        {
            var g = mesh.geometry;
            forward = g.ToForward(id, budget).Mesh;
            var entry = new Deformation(id, g, g.Revision, g.PositionVersion, g.NormalVersion, g.UvVersion,
                (mesh as SkinnedMesh)?.SkinRevision ?? 0, g.getAttribute("skinIndex")?.Version ?? -1, g.getAttribute("skinWeight")?.Version ?? -1);
            if (mesh is SkinnedMesh { skeleton: not null } skinned)
            {
                var (inverseBind, pose) = skinned.Palette();
                entry.Skinning = new RenderGpuSkinning(SkinVertices(skinned, forward), inverseBind, pose, budget);
                entry.Pose = pose;
                forward = forward with { GpuSkinning = entry.Skinning };
            }
            if (g.morphAttributes.Count != 0)
            {
                entry.Morph = new RenderGpuMorph(forward.Vertices.Length, MorphDeltas(mesh, forward), Weights(mesh), budget);
                forward = forward with { GpuMorph = entry.Morph };
            }
            return entry;
        }

        private static SkinVertex[] SkinVertices(SkinnedMesh mesh, ForwardMesh forward)
        {
            var g = mesh.geometry;
            if (g.getAttribute("skinIndex") is not { } joints || g.getAttribute("skinWeight") is not { } weights)
                throw new RenderContractException("THREE_SKIN_ATTRIBUTES",
                    $"SkinnedMesh '{mesh.name}' needs geometry attributes skinIndex (Uint16BufferAttribute, 4 per vertex) and skinWeight (Float32BufferAttribute, 4 per vertex).");
            int count = forward.Vertices.Length;
            if (joints.count != count || weights.count != count)
                throw new RenderContractException("THREE_SKIN_ATTRIBUTES",
                    $"SkinnedMesh '{mesh.name}': skinIndex has {joints.count} and skinWeight {weights.count} items for {count} vertices.");
            int bones = mesh.skeleton!.bones.Length;
            var result = new SkinVertex[count];
            for (int i = 0; i < count; i++)
            {
                var index = new int[4];
                var weight = new float[4];
                float sum = 0;
                for (int k = 0; k < 4; k++)
                {
                    float w = weights.array[i * 4 + k];
                    int j = (int)joints.array[i * 4 + k];
                    if (!float.IsFinite(w) || w < 0)
                        throw new RenderContractException("THREE_SKIN_WEIGHT", $"SkinnedMesh '{mesh.name}' vertex {i}: skinWeight must be finite and not negative.");
                    if (w > 0 && (uint)j >= (uint)bones)
                        throw new RenderContractException("THREE_SKIN_INDEX",
                            $"SkinnedMesh '{mesh.name}' vertex {i}: skinIndex {j} is outside the skeleton's {bones} bones.");
                    (index[k], weight[k]) = (w > 0 ? j : 0, w);
                    sum += w;
                }
                if (sum <= 0)
                    throw new RenderContractException("THREE_SKIN_WEIGHT", $"SkinnedMesh '{mesh.name}' vertex {i}: skinWeight sums to zero.");
                // The GPU pass expects weights that sum to one; Three.js leaves that to the author (normalizeSkinWeights).
                for (int k = 0; k < 4; k++) weight[k] /= sum;
                result[i] = new SkinVertex(forward.Vertices[i].Position, forward.Vertices[i].Normal, forward.Vertices[i].Uv, index, weight);
            }
            return result;
        }

        private static N.Vector4[] MorphDeltas(Mesh mesh, ForwardMesh forward)
        {
            var g = mesh.geometry;
            var positions = g.morphAttributes.position;
            var normals = g.morphAttributes.normal;
            int targets = g.morphAttributes.Count, count = forward.Vertices.Length;
            if (positions is not null && normals is not null && positions.Length != normals.Length)
                throw new RenderContractException("THREE_MORPH_TARGETS", "morphAttributes.position and morphAttributes.normal need the same number of targets.");
            var deltas = new N.Vector4[checked(targets * count * 3)];
            bool relative = g.morphTargetsRelative;
            for (int t = 0; t < targets; t++)
            {
                var p = positions?[t];
                var n = normals?[t];
                foreach (var (attribute, label) in new[] { (p, "position"), (n, "normal") })
                    if (attribute is not null && (attribute.count != count || attribute.itemSize != 3))
                        throw new RenderContractException("THREE_MORPH_TARGETS",
                            $"morphAttributes.{label}[{t}] needs 3 values for each of the {count} vertices (has {attribute.count} items of {attribute.itemSize}).");
                for (int v = 0; v < count; v++)
                {
                    int o = (t * count + v) * 3;
                    var vertex = forward.Vertices[v];
                    if (p is not null) deltas[o] = new(relative ? p.XYZ(v) : p.XYZ(v) - vertex.Position, 0);
                    if (n is not null) deltas[o + 1] = new(relative ? n.XYZ(v) : n.XYZ(v) - vertex.Normal, 0);
                    if (!RenderMath.Finite(deltas[o]) || !RenderMath.Finite(deltas[o + 1]))
                        throw new RenderContractException("THREE_MORPH_TARGETS", $"morphAttributes target {t} vertex {v} must be finite.");
                }
            }
            return deltas;
        }

        private static float[] Weights(Mesh mesh)
        {
            var influences = mesh.morphTargetInfluences;
            var weights = new float[influences.Length];
            for (int i = 0; i < weights.Length; i++) weights[i] = ToFloat(influences[i]);
            return weights;
        }

        /// <summary>Register the deformed mesh's own geometry, or replace it when its source changed.</summary>
        private string RegisterDeformation(RenderSceneBuilder candidate, Mesh mesh, Dictionary<Mesh, Deformation> next)
        {
            if (deformations.TryGetValue(mesh, out var previous) && !previous.Changed(mesh))
            {
                next[mesh] = previous;
                return previous.Id;
            }
            string id = previous?.Id ?? (freeGeometryIds.Count != 0 ? freeGeometryIds.Dequeue() : Name("threeGeometry", nextGeometryId++));
            var entry = CreateDeformation(mesh, id, out var forward);
            if (previous is null) candidate.AddRetainedMesh(new RetainedForwardMesh(forward));
            else candidate.SetGeometry(id, forward);
            next[mesh] = entry;
            return id;
        }

        private readonly List<(Mesh Mesh, Deformation Value)> pendingDeformations = [];

        // Keep the last accepted palettes and weights until the entire edit succeeds.
        // An invalid instance later in the same edit must not suppress a pose retry.
        private bool CollectDeformations(out bool rebuild)
        {
            pendingDeformations.Clear();
            rebuild = false;
            foreach (var (mesh, entry) in deformations)
            {
                if (entry.Changed(mesh))
                {
                    rebuild = true;
                    pendingDeformations.Add((mesh, entry));
                    continue;
                }
                var pose = entry.Pose;
                if (entry.Skinning is not null && mesh is SkinnedMesh { skeleton: not null } skinned)
                {
                    var (_, palette) = skinned.Palette();
                    if (pose is null || !pose.AsSpan().SequenceEqual(palette)) pose = palette;
                }
                var morph = entry.Morph?.WithWeights(Weights(mesh));
                if (pose != entry.Pose || !ReferenceEquals(morph, entry.Morph))
                    pendingDeformations.Add((mesh, entry with { Pose = pose, Morph = morph }));
            }
            return pendingDeformations.Count != 0;
        }

        /// <summary>Upload the current bone palettes and morph weights; rebuild a mesh whose source changed.</summary>
        private void ApplyDeformations(RenderSceneBuilder candidate)
        {
            for (int i = 0; i < pendingDeformations.Count; i++)
            {
                var (mesh, entry) = pendingDeformations[i];
                var prior = deformations[mesh];
                if (entry.Changed(mesh))
                {
                    var rebuilt = CreateDeformation(mesh, entry.Id, out var forward);
                    candidate.SetGeometry(entry.Id, forward);
                    pendingDeformations[i] = (mesh, rebuilt);
                    continue;
                }
                var handle = candidate.GetGeometry(entry.Id);
                if (entry.Skinning is { } skin && entry.Pose is { } pose && pose != prior.Pose)
                {
                    entry.Skinning = skin.WithPose(pose);
                    candidate.SetGpuSkinningPose(handle, entry.Skinning);
                }
                if (entry.Morph is { } morph && !ReferenceEquals(morph, prior.Morph))
                    candidate.SetGpuMorphWeights(handle, morph);
            }
        }
    }
}
