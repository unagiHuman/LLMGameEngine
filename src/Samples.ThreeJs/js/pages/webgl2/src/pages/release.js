import {g, G, px, check, program, draw} from '../common.js';
// Same sources. Count program objects, pipelines and layouts, not shader variants.
// After frame 32 reference counts should settle as fences finish.
let i=0;
function frame(){
  if(i++<32){const p=program();draw();g.useProgram(null);g.deleteProgram(p);}
  if(i===33)check('after deleting programs',px(),G);
  if(i<40) requestAnimationFrame(frame);
}
requestAnimationFrame(frame);
