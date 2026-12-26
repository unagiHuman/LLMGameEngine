import {g, R, G, clear, px, check} from '../common.js';
// Default two 8 MiB parts. Frame 2 fills the final part up to the 64-word margin.
// A valid 256-byte update in a microtask should reach frame 3 without throwing.
requestAnimationFrame(()=>requestAnimationFrame(()=>{
  const data=new Uint8Array(256*1024);
  g.bindBuffer(g.ARRAY_BUFFER,g.createBuffer());g.bufferData(g.ARRAY_BUFFER,data.length,g.DYNAMIC_DRAW);
  for(let i=0;i<31;i++)g.bufferSubData(g.ARRAY_BUFFER,0,data);
  const words=2097152-64-9-31*(4+65536)-4;
  g.bufferSubData(g.ARRAY_BUFFER,0,data.subarray(0,words*4));
  queueMicrotask(()=>{
    let ok=true;
    try{g.bufferSubData(g.ARRAY_BUFFER,0,data.subarray(0,256));}
    catch(e){ok=false;console.log('between frames '+e.name+' '+e.message);}
    requestAnimationFrame(()=>{clear(ok?G:R);check('update accepted',px(),G);});
  });
}));
