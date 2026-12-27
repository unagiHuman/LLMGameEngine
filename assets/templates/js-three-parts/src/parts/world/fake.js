// The world for the tests of other parts: a small one, and nothing to see.
export function create() {
  return {
    half: 5,
    keepInside(place, radius) {
      place.x = Math.max(radius - 5, Math.min(5 - radius, place.x));
      place.z = Math.max(radius - 5, Math.min(5 - radius, place.z));
      return place;
    },
  };
}
