import {g, R, G, clear, px, check, program, draw} from '../common.js';
// Start this page in a development run, then replace it with reload-fail.html.
// Expected after the intentional failure: this green draw continues to succeed.
const p=program();let n=0;
function frame(){
  g.useProgram(p);clear(R);draw();
  if(n++%30===0)check('old page '+n,px(),G);
  requestAnimationFrame(frame);
}
requestAnimationFrame(frame);
