import {ROCKS,grid} from '/world.js'
import {ROCK_TOPS} from '/school.js'

export const fields = 'px py pz len vx vy vz rnd ax ay az shade fx fy fz bank phase amp'.split(' ')
const now = () => performance.now()
const table = 32768
const header = 3*table+260
const passes = {
  step:['countCells','blocks','totals','offsets','scatter','order','steer','integrate','centroid'],
  deposit:['deposit'], write:['write']
}
export async function adapterInfo() {
  if (!navigator.gpu) throw Error('navigator.gpu がありません')
  const adapter = await navigator.gpu.requestAdapter({powerPreference:'high-performance'})
  if (!adapter) throw Error('WebGPU アダプターを取得できません')
  const info = adapter.info ?? await adapter.requestAdapterInfo()
  const {vendor,architecture,device,description,isFallbackAdapter} = info
  return {adapter,info:{vendor,architecture,device,description,isFallbackAdapter,
    timestamp:adapter.features.has('timestamp-query')}}
}

export async function prepare(timing=true) {
  const {adapter,info} = await adapterInfo()
  const stamp = timing && info.timestamp
  const device = await adapter.requestDevice({requiredFeatures:stamp?['timestamp-query']:[]})
  const {queue} = device
  const errors = []
  device.addEventListener('uncapturederror', e=>{errors.push(e.error.message); console.error(e.error.message)})
  device.lost.then(e=>{if(e.reason!=='destroyed') errors.push('デバイス喪失 '+e.message)})
  const code = await (await fetch('/gpu/school.wgsl')).text()
  const shader = device.createShaderModule({code})
  const issues = (await shader.getCompilationInfo()).messages.filter(x=>x.type==='error')
  if (issues.length) throw Error(issues.map(x=>x.lineNum+' '+x.message).join('\n'))
  const group = device.createBindGroupLayout({entries:
    ['uniform','storage','storage','storage','read-only-storage','storage','storage']
      .map((type,binding)=>({binding,visibility:GPUShaderStage.COMPUTE,buffer:{type}}))})
  const layout = device.createPipelineLayout({bindGroupLayouts:[group]})
  const pipelines = {}
  await Promise.all(Object.values(passes).flat().map(async entryPoint=>{
    pipelines[entryPoint] = await device.createComputePipelineAsync({layout,compute:{module:shader,entryPoint}})
  }))
  const U = GPUBufferUsage
  function buffer(words,usage=U.STORAGE|U.COPY_DST|U.COPY_SRC) {
    return device.createBuffer({size:words*4,usage})
  }
  if (ROCKS.length!==12 || grid.length!==181*181) throw Error('地形の構成が異なります')
  const world = buffer(48+grid.length)
  queue.writeBuffer(world,0,new Float32Array(ROCKS.flatMap(({x,z,r},i)=>[x,z,r*1.15+1.4,ROCK_TOPS[i]+1.2])))
  queue.writeBuffer(world,192,grid)

  function create(schools,debug=false) {
    // Bound even the case where every fish hashes to the same cell.
    if(schools.reduce((a,s)=>a+s.n*(s.cfg.lenMax**2*.046875*2**23+1),0)>=2**31)
      throw Error('固定小数点の範囲外です')
    const acc = buffer(table)
    const queries = stamp && device.createQuerySet({type:'timestamp',count:6})
    const resolve = stamp && buffer(12,U.QUERY_RESOLVE|U.COPY_SRC)
    let size = stamp?12:0
    const copies = []
    function take(src,words) {
      const index = size
      copies.push({src,index,words})
      size += words
      return index
    }
    const light = debug && take(acc,table)
    const rows = schools.map(s=>{
      const {n} = s, groups = Math.ceil(n/128)
      const params = buffer(48,U.UNIFORM|U.COPY_DST)
      const state = buffer(n*20), cells = buffer(header+n*12)
      const inst = buffer(n*12), centers = buffer(groups*4)
      const bg = device.createBindGroup({layout:group,entries:
        [params,state,cells,acc,world,inst,centers].map((buffer,binding)=>({binding,resource:{buffer}}))})
      const out = take(inst,n*12), center = take(centers,4)
      const data = debug && take(state,n*20), hash = debug && take(cells,header+n*12)
      const packed = new Float32Array(n*20)
      function upload(source) {
        fields.forEach((name,j)=>{
          const values = source[name]
          for(let i=0;i<n;i++) packed[20*i+j] = values[i]
        })
        queue.writeBuffer(state,0,packed)
        s.parity = source.parity
      }
      upload(s)
      function step(dt,t,cam,reps) {
        if(reps.length>1) throw Error('ページの反発体数を超えました')
        s.updateGuide(t)
        const r = reps[0] ?? {x:0,y:0,z:0,r:0,w:0}
        const c = s.cfg
        queue.writeBuffer(params,0,new Float32Array([
          n,dt,t,s.parity^=1,
          1/c.rNear,c.rNear**2,c.rSep,c.maxNb,
          c.wSep,c.wAli,c.wCoh,c.wHome,
          c.wHead,c.seed*1.7,c.radii[2]*.5,c.radii[1]*.35,
          ...c.radii.map(x=>1/x),c.floorClear??2.4,
          c.cruise,c.minSpeed,c.maxSpeed,c.stride,
          ...s.guide,c.amp,...s.guideVel,0,...s.heading,0,
          cam.x,cam.y,cam.z,c.camRadius,r.x,r.y,r.z,r.r,r.w,reps.length,0,0
        ]))
      }
      function read(f,u) {
        s.inst.set(f.subarray(out,out+n*12))
        s.centroid.fromArray(f,center)
        if(!debug) return
        for(const [name,j] of [['cnt',0],['cur',table],['start',2*table]])
          s[name].set(u.subarray(hash+j,hash+j+s[name].length))
        fields.forEach((name,j)=>{
          const dest = s[name]
          for(let i=0;i<n;i++) dest[i] = f[data+i*20+j]
        })
        for(let i=0;i<n;i++) {
          const j = hash+header+i*12
          s.sx[i]=f[j]; s.sy[i]=f[j+1]; s.sz[i]=f[j+2]; s.sid[i]=u[j+3]
          s.svx[i]=f[j+4]; s.svy[i]=f[j+5]; s.svz[i]=f[j+6]; s.cellOf[i]=u[j+7]
        }
      }
      return {s,cells,bg,groups,upload,step,read}
    })
    const staging = buffer(size,U.MAP_READ|U.COPY_DST)
    const shade = debug && new Float64Array(table)
    let encoder, active, start, sample
    function begin() {
      if(errors.length) throw Error(errors.join('\n'))
      start = now()
      sample = {}
      encoder = device.createCommandEncoder()
      for(const row of rows) encoder.clearBuffer(row.cells,0,table*4)
      encoder.clearBuffer(acc)
    }
    function method(name,index,args) {
      const before = now()
      const row = rows[index]
      if(name==='step') row.step(...args)
      if(index===0) {
        const j = Object.keys(passes).indexOf(name)*2
        active = encoder.beginComputePass(stamp?{timestampWrites:{
          querySet:queries,beginningOfPassWriteIndex:j,endOfPassWriteIndex:j+1}}:{})
      }
      active.setBindGroup(0,row.bg)
      for(const key of passes[name]) {
        active.setPipeline(pipelines[key])
        active.dispatchWorkgroups(({blocks:256,totals:1,offsets:256,centroid:1})[key]??row.groups)
      }
      if(index===rows.length-1) active.end()
      sample[name+'Host'] = (sample[name+'Host']??0)+now()-before
    }
    async function submit() {
      if(stamp) {
        encoder.resolveQuerySet(queries,0,6,resolve,0)
        encoder.copyBufferToBuffer(resolve,0,staging,0,48)
      }
      for(const {src,index,words} of copies) encoder.copyBufferToBuffer(src,0,staging,index*4,words*4)
      const cmd = encoder.finish()
      const sent = now()
      queue.submit([cmd])
      const waiting = now()
      await staging.mapAsync(GPUMapMode.READ)
      const mapped = now()
      try {
        const raw = staging.getMappedRange()
        if(stamp) {
          const ts = new BigUint64Array(raw,0,6)
          Object.keys(passes).forEach((k,i)=>sample[k+'Gpu']=Number(ts[2*i+1]-ts[2*i])/1e6)
          sample.gpuSpan = Number(ts[5]-ts[0])/1e6
        }
        const f = new Float32Array(raw), u = new Uint32Array(raw)
        for(const row of rows) row.read(f,u)
        if(debug) for(let j=0;j<table;j++) shade[j]=u[light+j]/2**23
      } finally { staging.unmap() }
      const end = now()
      if(errors.length) throw Error(errors.join('\n'))
      return Object.assign(sample,{total:end-start,submitToMap:mapped-sent,mapWait:mapped-waiting,
        hostCopy:end-mapped,hostSubmit:waiting-start})
    }
    function tick(inputs) {
      begin()
      for(const name of Object.keys(passes)) rows.forEach((_,i)=>method(name,i,inputs[i]))
      return submit()
    }
    return {rows,shade,begin,method,submit,tick,bytes:size*4}
  }
  return {create,device,info}
}
