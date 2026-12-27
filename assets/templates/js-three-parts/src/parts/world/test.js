import {Vector3} from 'three';

export default ({part, check}) => {
  const place = part.keepInside(new Vector3(100, 0, -100), 0.5);
  check(place.x === part.half - 0.5 && place.z === 0.5 - part.half, 'a place outside comes back to the edge');
  check(part.keepInside(new Vector3(1, 0, 2), 0.5).equals(new Vector3(1, 0, 2)), 'a place inside stays');
};
