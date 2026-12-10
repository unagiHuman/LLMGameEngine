namespace Engine.Three.Addons
{
    /// <summary>Not available: the build reports the alternative instead of an unknown type.</summary>
    [Obsolete("THREE_KTX2_UNSUPPORTED: KTX2/Basis textures are not loaded by Engine.Three. Convert the file to PNG and use " +
        "new THREE.TextureLoader().load(\"assets/name.png\"); the engine cooks PNG textures for the GPU.", true)]
    public sealed class KTX2Loader;

    /// <summary>Not available: the build reports the alternative instead of an unknown type.</summary>
    [Obsolete("THREE_DDS_UNSUPPORTED: DDS textures are not loaded by Engine.Three. Convert the file to PNG and use " +
        "new THREE.TextureLoader().load(\"assets/name.png\").", true)]
    public sealed class DDSLoader;
}

namespace Engine.Three
{
    public static partial class THREE
    {
        /// <summary>Not available: the build reports the alternative instead of an unknown type.</summary>
        [Obsolete("THREE_VIDEO_UNSUPPORTED: video decoding is not available to Engine.Three. Put the frames in one PNG atlas " +
            "(TextureLoader) and pick the frame in a ShaderMaterial with a uniform frame index (flipbook), or draw each frame into " +
            "a CanvasTexture and set needsUpdate = true.", true)]
        public sealed class VideoTexture;

        /// <summary>Not available: the build reports the alternative instead of an unknown type.</summary>
        [Obsolete("THREE_BATCHED_MESH_UNSUPPORTED: use one THREE.InstancedMesh per geometry (setMatrixAt, count, " +
            "instanceMatrix.needsUpdate), or merge static parts with BufferGeometryUtils.mergeGeometries into one Mesh.", true)]
        public sealed class BatchedMesh;
    }
}
