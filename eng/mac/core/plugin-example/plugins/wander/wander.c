// The same steps as src/wander.ts.
#include <math.h>

double push(float* v, int length, double seed) {
  double s = seed;
  for (int i = 0; i < length; i++) { s = fmod(s * 16807, 2147483647); v[i] = (float)(v[i] + (s / 2147483647 - 0.5) * 0.02); }
  return s;
}
