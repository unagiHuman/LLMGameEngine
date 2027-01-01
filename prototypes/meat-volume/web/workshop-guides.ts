// Render-only geometry, expanded once per changed slot. Both renderers upload
// synchronously, so every guide can share the same staging arrays.
type GuidePoint = [number, number, number];
class WorkshopGuides {
  // One footprint (72 faces) plus up to eight landing rings (12 each).
  private vertices = new Float32Array(168*4*8);
  private colors = new Float32Array(168*4*4);
  private indices = new Uint32Array(168*6);
  private count = 0;

  private quad(kind: number, rgb: number[], a: GuidePoint, b: GuidePoint, c: GuidePoint, d: GuidePoint) {
    const x=b[0]-a[0], y=b[1]-a[1], z=b[2]-a[2];
    const u=c[0]-a[0], v=c[1]-a[1], w=c[2]-a[2];
    const nx=y*w-z*v, ny=z*u-x*w, nz=x*v-y*u;
    const n=Math.hypot(nx,ny,nz) || 1;
    let k=this.count*4;
    this.indices.set([k,k+1,k+2,k,k+2,k+3],this.count++*6);
    for (const p of [a,b,c,d]) {
      this.vertices.set([p[0],p[1],p[2],nx/n,ny/n,nz/n,kind,0],k*8);
      this.colors.set([rgb[0],rgb[1],rgb[2],1],k++*4);
    }
  }

  build(data: Float32Array) {
    this.count=0;
    const tau=2*Math.PI;
    for (let i=0;i<data.length;) {
      const tag=data[i++], x=data[i++], y=data[i++], z=data[i++];
      if (tag===1) {
        const step=data[i++], nx=data[i++], nz=data[i++];
        for (const sign of [-1,1]) for (const vertical of [false,true]) {
          const size=vertical ? nz : nx, radius=step*(vertical ? nx : nz)/2;
          const point=(t:number, width:number): GuidePoint => {
            const along=sign*step*(t-size/2), inward=sign*(width-radius);
            return [x+(vertical ? -inward : along),y+.002,z+(vertical ? along : inward)];
          };
          const mark=(a:number,b:number,w:number,color:number[]) =>
            this.quad(18.46,color,point(a,0),point(a,w),point(b,w),point(b,0));
          mark(0,1.7,.006,[1,.66,.24]);
          mark(size-1.7,size,.006,[1,.66,.24]);
          for (let j=3;j<=size-3;j++) mark(j-.15,j+.15,.0035,[.58,.38,.165]);
        }
      } else if (tag===2) {
        const kind=data[i++], editing=data[i++], tilt=data[i++], odd=data[i++];
        const hx=data[i++], hy=data[i++], hz=data[i++], basis=i;
        i+=9;
        const power=kind===MaterialKind.Slab || kind===MaterialKind.Branch ? .31 : .77;
        const round=(t:number)=>Math.abs(t)<1e-10 ? 0 : Math.sign(t)*Math.abs(t)**power;
        const light=editing ? [.42,1,.58] : kind===MaterialKind.Food ? [.86,.92,.36] : [1,.66,.195];
        const inset=editing ? .84 : .93;
        const point=(j:number,r:number,top:boolean): GuidePoint => {
          const a=round(Math.cos(tau*j/32)), b=round(-Math.sin(tau*j/32));
          const h=.0026+(top ? 1 : -1)*(tilt ? .016 : hy)+tilt*(hy-.016)*(odd ? b : a);
          const delta=(k:number)=>a*hx*r*data[k]+h*data[k+3]+b*hz*r*data[k+6];
          return [x+delta(basis),y+delta(basis+1),z+delta(basis+2)];
        };
        for (let j=0;j<32;j++) {
          this.quad(5,[.042,.028,.016],point(j,1.04,false),point(j+1,1.04,false),point(j+1,.70,false),point(j,.70,false));
          this.quad(editing ? 18.46 : 5,light,point(j,1,true),point(j+1,1,true),point(j+1,inset,true),point(j,inset,true));
          if (j%4===0) this.quad(5,light,point(j,1,false),point(j+1,1,false),point(j+1,1,true),point(j,1,true));
        }
      } else if (tag===3) {
        const point=(j:number,r:number): GuidePoint => [x+r*Math.cos(tau*j/12),y+.002,z-r*Math.sin(tau*j/12)];
        for (let j=0;j<12;j++)
          this.quad(5,[.94,.81,.30],point(j,.016),point(j+1,.016),point(j+1,.012),point(j,.012));
      } else if (tag===4) {
        for (const sign of [-1,1]) {
          const point=(a:number,b:number): GuidePoint => [x+a*.023-b*sign*.004,y,z+a*sign*.023+b*.004];
          this.quad(18.46,[1,.096,.044],point(-1,-1),point(-1,1),point(1,1),point(1,-1));
        }
      } else throw new Error('Unknown placement guide');
    }
    return {vertexCapacity:this.count*4, vertices:this.vertices.subarray(0,this.count*32),
      colors:this.colors.subarray(0,this.count*16), indices:this.indices.subarray(0,this.count*6), tinted:true};
  }
}
