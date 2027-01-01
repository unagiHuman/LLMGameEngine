using System.Numerics;
using System.Runtime.InteropServices;

namespace MeatVolumePrototype;

[Flags] internal enum CameraGesture { Cancel=1, Pinch=2, Busy=4, Zoom=8, Turn=16, Pan=32, Map=64 }
[Flags] internal enum CameraFact {
    Flow=1, Still=2, Busy=4, Looking=8, Blocked=16, Roam=32, Map=64, Pair=128
}

internal static unsafe class WebCamera
{
    [DllImport("__Internal", EntryPoint="web_camera_duration")]
    internal static extern int Duration(int around, float yaw);
    [DllImport("__Internal", EntryPoint="web_camera_project")]
    private static extern int Project(float* data, float elapsed, int duration);
    [DllImport("__Internal", EntryPoint="web_camera_contact")]
    internal static extern CameraGesture Contact(CameraFact facts, int age, int afterCancel);
    [DllImport("__Internal", EntryPoint="web_camera_pinch")]
    internal static extern CameraGesture Pinch(CameraFact facts, float width, float next, float rotation);

    internal static int Apply(MeatScene scene,
        (float Yaw, float Pitch, float Distance, Vector3 Target) from,
        (float Yaw, float Pitch, float Distance, Vector3 Target) to, float elapsed, int duration)
    {
        float* data = stackalloc float[12] {
            from.Yaw, from.Pitch, from.Distance, from.Target.X, from.Target.Y, from.Target.Z,
            to.Yaw, to.Pitch, to.Distance, to.Target.X, to.Target.Y, to.Target.Z
        };
        int result = Project(data,elapsed,duration);
        scene.Yaw = data[0];
        scene.Pitch = data[1];
        scene.Distance = data[2];
        scene.Target = new(data[3],data[4],data[5]);
        return result;
    }
}
