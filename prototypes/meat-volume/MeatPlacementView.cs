using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

internal sealed partial class MeatMake
{
    private Vector3[]? previewShape;
    private UiLayer? previewLayer;
    private (Matrix4x4 View, Vector3 Bottom, int Angle, bool Valid) previewPose;
    private void DrawPlacement(List<UiLayer> layers, MeatWords words)
    {
        if (pending == null || cut is not { } fit) return;
        var view = Scene.Camera().ViewProjection;
        var bottom = Landing is { } p ? p.At with { Y = p.Bottom } : aim;
        var pose = (view, bottom, pending.Angle, Landing != null);
        if (previewLayer == null || previewPose != pose)
        {
            // Sample the actual cut once, in the same bottom-centred frame as LayOnBed.
            if (previewShape == null)
            {
                var shell = Scene.Soft.PoleShell(fit.Piece, fit.Base);
                int stride = Math.Max(1, shell.Count / 512);
                previewShape = shell.Where((_, i) => i % stride == 0).ToArray();
            }
            var transform = Matrix4x4.CreateRotationY(pending.Angle * (MathF.PI / 2)) *
                Matrix4x4.CreateTranslation(bottom) * view;
            previewLayer = words.Placement(previewShape, transform, Landing != null);
            previewPose = pose;
        }
        layers.Add(previewLayer);
    }
}

internal sealed partial class MeatWords
{
    internal UiLayer Placement(Vector3[] shape, Matrix4x4 transform, bool valid)
    {
        var points = new List<Vector2>(shape.Length);
        foreach (var point in shape)
        {
            var c = Vector4.Transform(new Vector4(point, 1), transform);
            if (c.W > .02f) points.Add(new((1 + c.X / c.W) * Width / 2, (1 + c.Y / c.W) * Height / 2));
        }
        var edge = MeatMakeView.ConvexOutline(points);
        int count = edge.Length;
        var canvas = new UiCanvas(Width, Height);
        // A convex fan keeps opacity uniform, even where the meat folds over.
        var ink = valid ? new Vector3(.18f, 1, .47f) : new Vector3(1, .14f, .08f);
        for (int i = 0; i < count; i++)
        {
            var a = edge[i];
            var b = edge[(i + 1) % count];
            if (a == b) continue;
            if (a != edge[0] && b != edge[0])
                canvas.AddImageQuad(White, new(edge[0], a, b, edge[0]), new(ink, .39f));
            var side = Vector2.Normalize(new(a.Y - b.Y, b.X - a.X)) * 3;
            canvas.AddImageQuad(White, new(a - side, b - side, b + side, a + side), new(ink, .98f));
        }
        return canvas.Build();
    }
}
