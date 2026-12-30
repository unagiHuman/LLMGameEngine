// Leave the cube green at the simulated height only after the DLL steps the world.
import {World, Body, Box, Vec3} from 'engine/physics';
const physics = new World({gravity: new Vec3(0, -9.81, 0)});
const body = new Body({mass: 1, shape: new Box(new Vec3(0.5, 0.5, 0.5)), position: new Vec3(0, 1.32, 0)});
physics.addBody(body);
for (let step = 0; step < 24; ++step) physics.step(1 / 60);
if (!(body.position.y > 0.45 && body.position.y < 0.58)) throw Error('SoftStep did not advance the body');
box.position.copy(body.position);
box.material.color.set(0x29ed55);
scene.add(ground);
