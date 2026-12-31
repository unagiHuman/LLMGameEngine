using Engine.XR;
using Engine.XR.OpenXR;
using Silk.NET.Vulkan;
using System.Numerics;

// Direct Vulkan check. The head and both aim poses are sampled by OpenXR, with no game page.
sealed class NativeCheck : VulkanXRGame
{
    XRFrame current = null!;
    public override void Update(XRFrame frame) => current = frame;
    public override void Capture(int index, int width, int height, byte[] rgba)
    {
        File.WriteAllBytes($"eye{index}.rgba", rgba);
        File.WriteAllText($"eye{index}.json", System.Text.Json.JsonSerializer.Serialize(new { width, height }));
    }
    public override unsafe void RecordEye(Vk vk, Device device, CommandBuffer commands, int index, XRCamera view)
    {
        var matrix = view.View * view.Projection(.05f, 100);
        void Point(Vector3 position, int radius, float r, float g, float b)
        {
            var clip = Vector4.Transform(new Vector4(position, 1), matrix);
            if (clip.W <= 0) return;
            int x = (int)((clip.X / clip.W + 1) * view.Width * .5f), y = (int)((clip.Y / clip.W + 1) * view.Height * .5f);
            if (x < radius || y < radius || x + radius >= view.Width || y + radius >= view.Height) return;
            var rect = new ClearRect(new(new(x - radius, y - radius), new((uint)radius * 2, (uint)radius * 2)), 0, 1);
            var color = new ClearAttachment(ImageAspectFlags.ColorBit, 0, new ClearValue(color: new ClearColorValue(r, g, b, 1f)));
            vk.CmdClearAttachments(commands, 1, &color, 1, &rect);
        }
        for (int i = -8; i <= 8; i++) for (int j = -5; j <= 5; j++)
            Point(new(i * .18f, j * .18f, -2), 3, .055f, .22f, .34f);
        Point(new(0, 0, -1), 20, .1f, .95f, .6f);
        if (current.LeftController is { } left) Point(left.Aim.Position, 32, .05f, .55f, .95f);
        if (current.RightController is { } right) Point(right.Aim.Position, 32, .95f, .22f, .08f);
    }
}
