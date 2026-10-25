// Submission-only conservative culling. Simulation, Geometry, Motion and validation remain complete.
export const frustumCullingRecipe='engine-webgpu-frustum-aabb-v1';
const f=Math.fround,finite=v=>typeof v==='number'&&Number.isFinite(v)&&Number.isFinite(f(v));
const vector=(v,n)=>(Array.isArray(v)||ArrayBuffer.isView(v))&&v.length===n&&Array.from(v).every(finite);
const epsilon=64*2**-24,underflow=2**-126;
export function validateFrustumCullingOption(value){if(value!==undefined&&typeof value!=='boolean')throw new Error('WEBGPU_FRUSTUM_CULLING_OPTION');return value!==false;}

/** Bounds cover the f32 positions actually uploaded, including unused vertices conservatively. */
export function meshPositionBounds(vertices){
  if(!(Array.isArray(vertices)||ArrayBuffer.isView(vertices))||vertices.length<24||vertices.length%8)return null;
  const minimum=[Infinity,Infinity,Infinity],maximum=[-Infinity,-Infinity,-Infinity];
  for(let i=0;i<vertices.length;i+=8)for(let j=0;j<3;j++){const v=vertices[i+j];if(!finite(v))return null;const p=f(v);minimum[j]=Math.min(minimum[j],p);maximum[j]=Math.max(maximum[j],p);}
  return {minimum,maximum};
}
function roundedBounds(bounds){
  if(!bounds||!vector(bounds.minimum,3)||!vector(bounds.maximum,3))return null;
  const minimum=Array.from(bounds.minimum,f),maximum=Array.from(bounds.maximum,f);
  return minimum.some((v,i)=>v>maximum[i])?null:{minimum,maximum};
}
function transform(p,errors,m){
  const value=[],error=[];
  for(let c=0;c<4;c++){
    let sum=0,magnitude=0,propagated=0;
    for(let r=0;r<4;r++){sum+=p[r]*m[r*4+c];magnitude+=Math.abs(p[r]*m[r*4+c]);propagated+=errors[r]*Math.abs(m[r*4+c]);}
    // Wide error envelope covers f32 products, alternative/FMA sum orders and subnormal flush.
    value[c]=sum;error[c]=propagated+epsilon*(magnitude+propagated)+underflow;
    if(!finite(sum)||!Number.isFinite(error[c]))return null;
  }
  return {value,error};
}

/** Row-vector local -> world -> actual current VP; WebGPU -w<=x,y<=w and 0<=z<=w. */
export function aabbFrustumVisibility(bounds,world,viewProjection){
  bounds=roundedBounds(bounds);
  if(!bounds||!vector(world,16)||!vector(viewProjection,16))return {visible:true,reason:'unknown-bound-or-matrix'};
  const model=Array.from(world,f),view=Array.from(viewProjection,f),maximum=Array(6).fill(-Infinity),margins=Array(6).fill(0);
  for(let corner=0;corner<8;corner++){
    const local=[0,1,2].map(i=>(corner>>i)&1?bounds.maximum[i]:bounds.minimum[i]);
    const transformed=transform([...local,1],[0,0,0,0],model),clip=transformed&&transform(transformed.value,transformed.error,view);
    if(!clip)return {visible:true,reason:'projection-overflow'};
    const [x,y,z,w]=clip.value,[ex,ey,ez,ew]=clip.error;
    const planes=[w+x,w-x,w+y,w-y,z,w-z],errors=[ew+ex,ew+ex,ew+ey,ew+ey,ez,ew+ez];
    for(let i=0;i<6;i++){if(!Number.isFinite(planes[i])||!Number.isFinite(errors[i]))return {visible:true,reason:'projection-overflow'};maximum[i]=Math.max(maximum[i],planes[i]);margins[i]=Math.max(margins[i],errors[i]+epsilon*Math.max(1,Math.abs(w),Math.abs(planes[i])));}
  }
  const plane=maximum.findIndex((v,i)=>v < -margins[i]);
  return plane<0?{visible:true,reason:'inside-or-boundary'}:{visible:false,reason:'outside',plane};
}

/** Candidate-local state. publish inspect() only after the entire draw transaction succeeds. */
export class FrustumCullingFrame {
  constructor(frame,meshes=[],geometryInputs=[],option){
    this.enabled=validateFrustumCullingOption(option);this.frame=frame;this.meshes=new Map(meshes.map(m=>[m.name,m]));
    this.generated=new Map(geometryInputs.map(g=>[g.meshId,g.bounds]));this.views=new Map();this.drawCalls=0;this.culledDrawCalls=0;this.submittedIndices=0;
  }
  view(id,viewProjection,selected=null,kind='camera'){
    if(this.views.has(id))return this.views.get(id);
    const visible=new Set(),stats={id,kind,consideredObjects:0,submittedObjects:0,culledObjects:0,unknownObjects:0,drawCalls:0,culledDrawCalls:0,submittedIndices:0};
    for(const instance of this.frame.instances){
      if(selected&&!selected.has(instance.objectId))continue;stats.consideredObjects++;
      const bounds=this.generated.has(instance.meshId)?this.generated.get(instance.meshId):this.meshes.get(instance.meshId)?.bounds;
      const decision=this.enabled?aabbFrustumVisibility(bounds,instance.values.slice(0,16),viewProjection):{visible:true,reason:'disabled'};
      if(decision.visible){visible.add(instance.objectId);stats.submittedObjects++;if(decision.reason.startsWith('unknown')||decision.reason==='projection-overflow')stats.unknownObjects++;}
      else stats.culledObjects++;
    }
    const view={visible,stats};this.views.set(id,view);return view;
  }
  submit(view,instance,mesh){
    const visible=view.visible.has(instance.objectId);
    if(visible){this.drawCalls++;view.stats.drawCalls++;this.submittedIndices+=mesh.count;view.stats.submittedIndices+=mesh.count;}
    else{this.culledDrawCalls++;view.stats.culledDrawCalls++;}
    return visible;
  }
  inspect(){return {recipe:frustumCullingRecipe,enabled:this.enabled,scope:'draw submission only; full Geometry, validation, Motion and History updates; no occlusion/backface/LOD',inputObjects:this.frame.instances.length,drawCalls:this.drawCalls,culledDrawCalls:this.culledDrawCalls,submittedIndices:this.submittedIndices,views:[...this.views.values()].map(v=>({...v.stats}))};}
}
