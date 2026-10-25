namespace Engine.Gameplay.Scene;

public sealed partial class GltfAnimationMixer
{
    private void Collect(GltfAnimationPlayer before, GltfAnimationPlayer after, int index, int voice,
        List<(double Offset, int Voice, int Marker, GltfAnimationEvent Event)> result)
    {
        double a = before.Frame.Clock.ElapsedSeconds, b = after.Frame.Clock.ElapsedSeconds, length = before.Clip.Duration;
        if (b <= a || !markers.Any(m => m.ClipIndex == index)) return;
        long first = (long)Math.Floor(a / length), last = (long)Math.Floor(b / length);
        // Endpoint markers from the traversal just finished belong to that traversal.
        if (first > 0) first--;
        var playback = before.Settings;
        if (playback.Iterations > 0) last = Math.Min(last, playback.Iterations - 1);
        if (last - first > capacity + 2) throw new GameException("ANIMATION_EVENT_OVERFLOW");
        for (long cycle = first; cycle <= last; cycle++)
        {
            bool reverse = playback.Reverse ^ (playback.Loop == TweenLoopMode.PingPong && (cycle & 1) != 0);
            for (int i = 0; i < markers.Length; i++)
            {
                var marker = markers[i]; if (marker.ClipIndex != index) continue;
                double local = reverse ? length - marker.Seconds : marker.Seconds;
                // Initial position is silent. A ping-pong turnaround fires the endpoint once, on arrival.
                if (local == 0 && (cycle == 0 || playback.Loop == TweenLoopMode.PingPong)) continue;
                double at = cycle * length + local; if (at <= a || at > b) continue;
                double offset = (at - a) / before.Frame.Speed;
                float weight = incoming is null ? 1 : (float)Math.Clamp((elapsed + offset) / duration, 0, 1);
                if (incoming is not null && voice == 0) weight = 1 - weight;
                if (weight <= 0) continue;
                if (result.Count == capacity) throw new GameException("ANIMATION_EVENT_OVERFLOW");
                result.Add((offset, voice, i, new(index, cycle, reverse, marker.Seconds, marker.Name, marker.Value, weight)));
            }
        }
    }
}
