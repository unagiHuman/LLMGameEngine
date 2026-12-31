// One game clock, one set of scene commands per XR frame. Both views consume the same immutable camera and instance data.
export function host(page, stats) {
  const hud={button(){},label(){},timer(){},trim(){}};
  page.host={hud,ui:{cardFont:23},options:0,input:{stage(multi,outside){page.multi=multi;}},
    run(self,frame,pointer,key,wheel,renew,command,hear){
      Object.assign(self,{frame,pointer,key,wheel,renew,command,hear});
    }};
  page.files=(FS,home)=>{
    const zone = new DataView(new ArrayBuffer(54));
    [0x54,0x5a,0x69,0x66].forEach((b,n)=>zone.setUint8(n,b));
    zone.setInt32(36,1); zone.setInt32(40,4); zone.setInt32(44,-60*new Date().getTimezoneOffset());
    [0x4c,0x4f,0x43,0].forEach((b,n)=>zone.setUint8(50+n,b));
    FS.mkdirTree('/zone');FS.writeFile('/zone/Here',new Uint8Array(zone.buffer));
    FS.mkdirTree(home.slice(0,home.lastIndexOf('/')));
  };
  page.photo=()=>{stats.photos=(stats.photos||0)+1};
  page.step=()=>{
    let n=0, state;
    do {state=page.frame();if(state<0||++n>1000)throw Error('Wild Cooking stage failed');} while(state===2);
    stats.ticks++;
  };
  return page;
}
