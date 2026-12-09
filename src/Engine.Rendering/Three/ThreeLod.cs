using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    /// <summary>Distance-selected child objects. Distances use the LOD root's world position.</summary>
    public sealed class LOD : Object3D
    {
        private sealed record Level(Object3D Object, double Distance, double Hysteresis);
        private readonly List<Level> levels = [];
        private int current;

        public bool autoUpdate { get; set; } = true;
        public bool isLOD => true;
        public int getCurrentLevel() => current;

        public LOD addLevel(Object3D @object, double distance = 0, double hysteresis = 0)
        {
            ArgumentNullException.ThrowIfNull(@object);
            if (!double.IsFinite(distance) || !double.IsFinite(hysteresis) || hysteresis is < 0 or > 1)
                throw new RenderContractException("THREE_LOD_DISTANCE", "LOD requires a finite distance and hysteresis in [0,1].");
            distance = Math.Abs(distance);
            if (levels.Any(level => level.Object == @object))
                throw new RenderContractException("THREE_LOD_LEVEL", "Use a different object for each LOD level.");
            int index = levels.FindIndex(level => level.Distance > distance);
            add(@object);
            levels.Insert(index < 0 ? levels.Count : index, new(@object, distance, hysteresis));
            current = levels.FindIndex(level => level.Object.visible);
            Select(Math.Max(0, current));
            return this;
        }

        public void update(Object3D camera)
        {
            if (!camera.isCamera)
                throw new RenderContractException("THREE_LOD_CAMERA", "LOD.update requires a PerspectiveCamera or OrthographicCamera.");
            if (levels.Count < 2) return;
            camera.RefreshAncestors();
            RefreshAncestors();
            double distance = N.Vector3.Distance(World.Translation, camera.World.Translation);
            int next = 0;
            for (int i = 1; i < levels.Count; i++)
            {
                var level = levels[i];
                double boundary = level.Distance * (i == current ? 1 - level.Hysteresis : 1);
                if (distance < boundary) break;
                next = i;
            }
            Select(next);
        }

        private void Select(int index)
        {
            current = index;
            for (int i = 0; i < levels.Count; i++) levels[i].Object.visible = i == index;
        }
    }
}
