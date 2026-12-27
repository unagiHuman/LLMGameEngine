import * as THREE from 'three';
import {colors} from '../../look.js';

export function create({scene}) {
  const half = 8;
  const ground = new THREE.Mesh(new THREE.PlaneGeometry(2 * half, 2 * half), new THREE.MeshStandardMaterial({color: colors.ground, roughness: 0.9}));
  ground.rotation.x = -Math.PI / 2;
  scene.add(ground);
  return {
    half,
    keepInside(place, radius) {
      const most = half - radius;
      place.x = Math.max(-most, Math.min(most, place.x));
      place.z = Math.max(-most, Math.min(most, place.z));
      return place;
    },
    dispose() { scene.remove(ground); ground.geometry.dispose(); ground.material.dispose(); },
  };
}
