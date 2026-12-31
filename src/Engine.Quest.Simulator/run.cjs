const fs = require('node:fs'), path = require('node:path'), cp = require('node:child_process')
const common = cp.execFileSync('git', ['rev-parse','--path-format=absolute','--git-common-dir'], {cwd:__dirname, encoding:'utf8'}).trim()
const root = path.dirname(common)
const {withGpuLock} = require(path.join(root,'artifacts/gpu-lock/gpu-lock.cjs'))
const sdk = JSON.parse(fs.readFileSync(path.join(root,'artifacts/engine-sdk/current.json'),'utf8')).sdk
const env = {...process.env, XR_RUNTIME_JSON:process.argv[5] || path.join(process.env.LOCALAPPDATA,'MetaXR/MetaXrSimulator/76/meta_openxr_simulator.json')}
const frames = Number(process.argv[3] || 120)
const mode = process.argv[4] || 'live'
if (!process.argv[2] || !Number.isInteger(frames) || frames < 1 || frames > 7200) throw Error('run.cjs GAME_OUTPUT [1..7200] [live|exercise|fail-eye|fail-gpu] [runtime.json]')
if (!path.isAbsolute(env.XR_RUNTIME_JSON) || !fs.existsSync(env.XR_RUNTIME_JSON)) throw Error('Missing simulator')
const html = path.resolve(process.argv[2],'src/index.html')
if (!fs.existsSync(html)) throw Error('Missing game page')
const dir = path.join(root,'artifacts/engine-quest')
fs.mkdirSync(dir,{recursive:true})
const cwd = fs.mkdtempSync(path.join(dir,'stereo-'))
console.log(cwd)
withGpuLock('quest-stereo',async()=>{
  const app = path.join(__dirname,'bin/Release/net10.0/win-x64/Engine.Quest.Simulator.dll')
  const a = cp.spawnSync(path.join(root,'.tools/dotnet/dotnet.exe'),[app,path.join(sdk,'shaders'),html,String(frames),mode],
    {cwd,env,timeout:150000+frames*100,maxBuffer:32<<20,encoding:'utf8',windowsHide:true})
  const log = [a.stdout,a.stderr,a.error||'', 'exit='+a.status].join('\n')
  fs.writeFileSync(path.join(cwd,'session.log'),log)
  const summary = {mode, frames, submitted:(log.match(/^xrEndFrame layers=1 Success/gm)||[]).length,
    empty:(log.match(/^xrEndFrame layers=0 Success/gm)||[]).length,
    pulses:log.match(/^pulse .*$/gm)||[], resources:log.match(/^ForwardNativeResources .*$/m)?.[0],
    warnings:log.split('\n').filter(s=>s.includes('[W]')), exit:a.status}
  fs.writeFileSync(path.join(cwd,'session.json'),JSON.stringify(summary,null,2))
  console.log(summary.submitted,summary.resources,summary.pulses)
  if (a.status!==0 || summary.submitted!==frames || !summary.resources?.includes('Live = 0,') || !fs.existsSync(path.join(cwd,'stereo.png'))) {
    console.error(log.split('\n').filter(s=>s.includes('Exception')||s.includes('Error')).slice(-6))
    process.exitCode=1
  }
}).catch(e=>{console.error(e);process.exitCode=1})
