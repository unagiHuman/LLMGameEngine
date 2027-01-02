// The same steps as src/boids.ts.
public static class Plugin
{
    public static double step(Span<float> p, Span<float> v, double dt)
    {
        const double near = 1, far = 9;
        int n = p.Length / 3;
        for (int i = 0; i < n; i++) {
            double x = p[i * 3], y = p[i * 3 + 1], z = p[i * 3 + 2];
            double ax = -x * 0.05, ay = -y * 0.05, az = -z * 0.05, sx = 0, sy = 0, sz = 0, c = 0;
            for (int j = 0; j < n; j++) {
                double dx = p[j * 3] - x, dy = p[j * 3 + 1] - y, dz = p[j * 3 + 2] - z, d = dx * dx + dy * dy + dz * dz;
                if (d >= far || j == i) continue;
                if (d < near) { ax -= dx; ay -= dy; az -= dz; }
                sx += v[j * 3]; sy += v[j * 3 + 1]; sz += v[j * 3 + 2]; c++;
            }
            if (c > 0) { ax += sx / c - v[i * 3]; ay += sy / c - v[i * 3 + 1]; az += sz / c - v[i * 3 + 2]; }
            double vx = v[i * 3] + ax * dt, vy = v[i * 3 + 1] + ay * dt, vz = v[i * 3 + 2] + az * dt;
            double s = Math.Sqrt(vx * vx + vy * vy + vz * vz); if (s > 2) { vx *= 2 / s; vy *= 2 / s; vz *= 2 / s; }
            v[i * 3] = (float)vx; v[i * 3 + 1] = (float)vy; v[i * 3 + 2] = (float)vz;
        }
        for (int i = 0; i < n * 3; i++) p[i] = (float)(p[i] + v[i] * dt);
        return n;
    }
}
