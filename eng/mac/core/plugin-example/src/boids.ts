// Every fish looks at every other one: a heavy loop over numbers. The C# and C versions beside it do the same steps.
export function step(p: Float32Array, v: Float32Array, dt: number): number {
  const n = p.length / 3, near = 1, far = 9;
  for (let i = 0; i < n; i++) {
    const x = p[i * 3], y = p[i * 3 + 1], z = p[i * 3 + 2];
    let ax = -x * 0.05, ay = -y * 0.05, az = -z * 0.05, sx = 0, sy = 0, sz = 0, c = 0;
    for (let j = 0; j < n; j++) {
      const dx = p[j * 3] - x, dy = p[j * 3 + 1] - y, dz = p[j * 3 + 2] - z, d = dx * dx + dy * dy + dz * dz;
      if (d >= far || j === i) continue;
      if (d < near) { ax -= dx; ay -= dy; az -= dz; }
      sx += v[j * 3]; sy += v[j * 3 + 1]; sz += v[j * 3 + 2]; c++;
    }
    if (c > 0) { ax += sx / c - v[i * 3]; ay += sy / c - v[i * 3 + 1]; az += sz / c - v[i * 3 + 2]; }
    let vx = v[i * 3] + ax * dt, vy = v[i * 3 + 1] + ay * dt, vz = v[i * 3 + 2] + az * dt;
    const s = Math.sqrt(vx * vx + vy * vy + vz * vz); if (s > 2) { vx *= 2 / s; vy *= 2 / s; vz *= 2 / s; }
    v[i * 3] = vx; v[i * 3 + 1] = vy; v[i * 3 + 2] = vz;
  }
  for (let i = 0; i < n * 3; i++) p[i] += v[i] * dt;
  return n;
}
