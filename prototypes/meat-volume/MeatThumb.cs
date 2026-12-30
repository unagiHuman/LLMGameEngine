using Engine.Rendering;

namespace MeatVolumePrototype;

/// <summary>Bounds shared by the buttons and their hit tests on a 390 CSS px high display.</summary>
internal static class MeatThumb
{
    internal const int Main = 40, Detail = 34, Grip = 64;
    private const int Tall = 128, Step = Tall + 24;

    // The last two actions on a dish are stand/lay and join/separate.
    // Four rows leave space for comments on the left, five fit on the right.
    internal static UiBounds Menu(int index, int count)
    {
        int primary = Math.Min(count, count > 8 ? 5 : 4);
        return index < primary ? Rail(true, index, primary) : Rail(false, index - primary, count - primary);
    }

    internal static UiBounds Cut(int index, int count, bool right) => Rail(right, index, count);

    private static UiBounds Rail(bool right, int index, int count) =>
        new(right ? 1540 : 24, 480 + Step * index - Step * (count - 1) / 2, 356, Tall);

#if !IOS
    // Use the hit rectangles returned to the game, at the requested CSS scale.
    internal static bool Fits(IEnumerable<UiBounds> items)
    {
        const float css = 390f / 1080, gap = 8 / css;
        var boxes = items.ToArray();
        for (int i = 0; i < boxes.Length; i++)
        {
            var a = boxes[i];
            if (a.X < 0 || a.Y < 0 || a.X + a.Width > 1920 || a.Y + a.Height > 1080 ||
                a.Height * css < 44 || a.Width * css < 44) return false;
            for (int j = 0; j < i; j++)
            {
                var b = boxes[j];
                if (a.X < b.X + b.Width + gap && b.X < a.X + a.Width + gap &&
                    a.Y < b.Y + b.Height + gap && b.Y < a.Y + a.Height + gap) return false;
            }
        }
        return boxes.Length > 0 && Main * css >= 14 && Detail * css >= 12;
    }
#endif
}
