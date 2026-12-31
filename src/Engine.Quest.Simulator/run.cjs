const fs = require('node:fs'), path = require('node:path'), cp = require('node:child_process')
const common = cp.execFileSync('git', ['rev-parse','--path-format=absolute','--git-common-dir'], {cwd:__dirname, encoding:'utf8'}).trim()
const root = path.dirname(common)
const {withGpuLock} = require(path.join(root,'artifacts/gpu-lock/gpu-lock.cjs'))
const sdk = process.argv[6] || JSON.parse(fs.readFileSync(path.join(root,'artifacts/engine-sdk/current.json'),'utf8')).sdk
const env = {...process.env, XR_RUNTIME_JSON:process.argv[5] || path.join(process.env.LOCALAPPDATA,'MetaXR/MetaXrSimulator/76/meta_openxr_simulator.json')}
const frames = Number(process.argv[3] || 120)
const mode = process.argv[4] || 'live'
if (!process.argv[2] || !Number.isInteger(frames) || frames < 1 || frames > 7200) throw Error('run.cjs GAME_OUTPUT [1..7200] [live|exercise|restart|fail-eye|fail-gpu] [runtime.json]')
if (!path.isAbsolute(env.XR_RUNTIME_JSON) || !fs.existsSync(env.XR_RUNTIME_JSON)) throw Error('Missing simulator')
if (!['live','restart','exercise','fail-eye','fail-gpu'].includes(mode)) throw Error('Unknown mode')
const runs = mode==='restart'?2:1
if (mode==='restart' && frames<60)throw Error('Restart test needs 60 or more frames')
const native=process.argv[2]==="--native"
const html = native?"--native":path.resolve(process.argv[2],'src/index.html')
if (!native && !fs.existsSync(html)) throw Error('Missing game page')
const dir = path.join(root,'artifacts/engine-quest')
fs.mkdirSync(dir,{recursive:true})
const cwd = fs.mkdtempSync(path.join(dir,'stereo-'))
console.log(cwd)
withGpuLock('quest-stereo',async()=>{
  const app = path.join(__dirname,'bin/Release/net10.0/win-x64/Engine.Quest.Simulator.dll')
  const a = cp.spawnSync(path.join(root,'.tools/dotnet/dotnet.exe'),[app,path.join(sdk,'shaders'),html,String(frames),mode],
    {cwd,env,timeout:runs*(150000+frames*100),maxBuffer:32<<20,encoding:'utf8',windowsHide:true})
  const log = [a.stdout,a.stderr,a.error||'', 'exit='+a.status].join('\n')
  fs.writeFileSync(path.join(cwd,'session.log'),log)
  const xr = [...log.matchAll(/^xrStatus=(.+)$/gm)].map(m=>JSON.parse(m[1]))
  const closed = (log.match(/^session-closed=/gm)||[]).length
  if(a.status===0){
    const {png}=require('../Samples.ThreeJs/js/png.js')
    const eyes=[0,1].map(i=>{
      const {width,height}=JSON.parse(fs.readFileSync(path.join(cwd,'eye'+i+'.json')))
      const pixels=fs.readFileSync(path.join(cwd,'eye'+i+'.rgba'))
      if(pixels.length!==width*height*4)throw Error('Truncated XR readback')
      return {width,height,pixels}
    })
    if(eyes[0].pixels.equals(eyes[1].pixels)) throw Error('Identical eye readbacks')
    const width=eyes[0].width+eyes[1].width,height=Math.max(...eyes.map(e=>e.height))
    const stereo=Buffer.alloc(width*height*4)
    for(const [i,e] of eyes.entries())for(let y=0;y<e.height;y++)
      e.pixels.copy(stereo,(y*width+i*eyes[0].width)*4,y*e.width*4,(y+1)*e.width*4)
    fs.writeFileSync(path.join(cwd,'stereo.png'),png(stereo,width,height,require('node:zlib'),false))
  }
  const owned=[...log.matchAll(/^owned-spaces=([0-9A-F,]+)/gm)].flatMap(m=>m[1].split(','))
  const destroyed=[...log.matchAll(/^released-space=([0-9A-F]+)/gm)].map(m=>m[1])
  const missing=owned.filter(handle=>{const i=destroyed.indexOf(handle);if(i<0)return true;destroyed.splice(i,1);return false})
  const multiview = [...log.matchAll(/^XR multiview=(True|False)/gm)].map(m=>m[1]==="True")
  const quality = [...log.matchAll(/^XR quality FFR=(\w+) level=(\d+) scale=(\d+) dynamic=(True|False)/gm)]
    .map(([,method,level,scale,dynamic])=>({method,requestedLevel:+level,startPercent:+scale,dynamic:dynamic==='True'}))
  const timing = [...log.matchAll(/^XR timing frame=(\d+) scale=(\d+) gpu=([\d.]+) work=([\d.]+) period=(\d+)/gm)]
  let session=-1
  const rows=timing.map(([,frame,scale,gpu,work,period])=>{
    if(+frame===0)session++
    return [session,+frame,+scale,+gpu,+work,+period]
  })
  fs.writeFileSync(path.join(cwd,'timing.csv'),['session,frame,percent,gpuMs,workMs,periodNs',...rows.map(row=>row.join(','))].join('\n')+'\n')
  const display=require('./cadence.cjs').cadence(log,rows)
  if(display){
    fs.writeFileSync(path.join(cwd,'cadence.csv'),display.csv)
    console.log('XR cadence',display.sessions)
  }
  for(const [i,q] of quality.entries()){
    const scales=rows.filter(row=>row[0]===i).map(row=>row[2])
    if(scales.length)Object.assign(q,{minPercent:Math.min(...scales),maxPercent:Math.max(...scales),endPercent:scales.at(-1)})
  }
  console.log('XR quality',quality)
  const summary = {mode,multiview,quality,cadence:display?.sessions??null,ownedSpaces:owned.length,unconfirmedSpaces:missing,cleanupFailures:log.match(/^XR cleanup failed.*$/gm)||[], frames, runs, closed, xr, submitted:(log.match(/^xrEndFrame layers=1 Success/gm)||[]).length,
    empty:(log.match(/^xrEndFrame layers=0 Success/gm)||[]).length,
    pulses:log.match(/^pulse .*$/gm)||[], resources:log.match(/^ForwardNativeResources .*$/m)?.[0],
    warnings:log.split('\n').filter(s=>s.includes('[W]')), exit:a.status}
  fs.writeFileSync(path.join(cwd,'session.json'),JSON.stringify(summary,null,2))
  console.log(summary.submitted,summary.resources,summary.pulses)
  const state=xr.at(-1)
  console.log("XR",state)
  const actions=state?.workshop
  const expectedDraws = multiview.reduce((n,m)=>n+frames*(m && !native ? 1 : 2),0)
  console.log("Multiview",multiview)
  const invalidTiming=!display || quality.length!==runs || rows.length!==frames*runs || rows.some(([s,f,k],i)=>
    s!==Math.floor(i/frames) || f!==i%frames || k<70 || k>100 ||
    (f===0 || !quality[s].dynamic ? k!==quality[s].startPercent : k - rows[i-1][2] > 5 || rows[i-1][2] - k > 20))
  const broken=invalidTiming || missing.length!==0 || owned.length!==runs*6 || summary.cleanupFailures.length>0 || xr.length!==runs || multiview.length!==runs || state?.draws!==expectedDraws || (mode==="restart" && !native && !actions) || actions && (actions.updates!==frames*runs || state.frames!==frames*runs ||
    (mode!=='live' && frames>=60 && ['grabs','throws','clicks','teleports'].some(k=>actions[k]<runs)))
  if (broken && !mode.startsWith("fail-")) console.error('Workshop verification failed',state)
  if (broken || a.status!==0 || closed!==runs || summary.submitted!==frames*runs || !summary.resources?.includes('Live = 0,') || !fs.existsSync(path.join(cwd,'stereo.png'))) {
    console.error(log.split('\n').filter(s=>s.includes('Exception')||s.includes('Error')).slice(-6))
    process.exitCode=1
  }
}).catch(e=>{console.error(e);process.exitCode=1})
