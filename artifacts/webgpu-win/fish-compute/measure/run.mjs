import {createRequire} from 'node:module'
import {fileURLToPath} from 'node:url'
import {writeFileSync,appendFileSync,mkdirSync} from 'node:fs'
import {execFileSync} from 'node:child_process'
import {once} from 'node:events'
import {withGpuLock} from '../gpu-lock.cjs'
import {server} from '../serve.mjs'
const puppeteer = createRequire(import.meta.url)('C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/threejs-comparison/tools/node_modules/puppeteer-core')
const [dir,task='all'] = process.argv.slice(2)
if(!/^measure-\d+$/.test(dir)) throw Error('計測先が不正です')
const visible = task==='view'
const root = fileURLToPath(new URL('../',import.meta.url))
process.chdir(root)
mkdirSync(dir)
const log = (...args)=>{
  const message = new Date().toISOString()+' '+args.join(' ')
  console.log(message)
  appendFileSync(dir+'/run.log',message+'\n')
}
function processes(name,phase) {
  const json = execFileSync('powershell.exe',['-NoProfile','-NonInteractive','-Command',
    "Get-Process -Name dotnet,codex,node,chrome -ErrorAction SilentlyContinue | Select-Object ProcessName,Id,CPU | ConvertTo-Json -Compress; exit 0"],
    {encoding:'utf8',windowsHide:true})
  appendFileSync(dir+'/processes.jsonl',JSON.stringify({name,phase,time:new Date(),list:JSON.parse(json)})+'\n')
}

await withGpuLock('webgpu-fish-compute',async waited=>{
  log('ロック取得',waited,'ms',task)
  const srv = server().listen(0,'127.0.0.1')
  await once(srv,'listening')
  const base = 'http://127.0.0.1:'+srv.address().port
  // Only the separate, manual inspection by Claude requests a window.
  let browser, chrome, adapter, headless = visible ? false : 'new'
  async function trial(name,path) {
    processes(name,'before')
    const url = base+path
    const errors = []
    const page = await browser.newPage()
    log(name,url)
    page.on('pageerror',e=>{errors.push(String(e));log(name,e)})
    page.on('console',m=>log(name,m.type(),m.text().slice(0,480)))
    let data
    try {
      if(name==='fallback') await page.evaluateOnNewDocument(()=>{
        Object.defineProperty(navigator,'gpu',{value:undefined})
      })
      await page.goto(url,{waitUntil:'domcontentloaded',timeout:90000})
      await page.waitForFunction(()=>!!window.result,{timeout:300000,polling:300})
      data = await page.evaluate(()=>window.result)
    } catch(e) {
      data = {ok:false,error:String(e),...await page.evaluate(()=>({
        visibilityState:document.visibilityState,hasFocus:document.hasFocus()})).catch(()=>({}))}
    } finally {
      await page.close()
      processes(name,'after')
    }
    writeFileSync(dir+'/'+name+'.json',JSON.stringify({chrome,headless,url,adapter,errors,...data})+'\n')
    log(name,data.ok?'完了':'失敗',data.error??'',JSON.stringify(data.stats?.total??data.total??data.adapter))
    const fallbackOK = name==='fallback'
      ? data.mode==='js' && data.fallback==='Error: navigator.gpu がありません' && data.ticks===600
      : !data.fallback
    if(errors.length || !data.ok || !fallbackOK) throw Error(data.error??data.fallback??errors.join(' / '))
    return data
  }
  try {
    for(;;) {
      browser = await puppeteer.launch({
        executablePath:'C:/Program Files/Google/Chrome/Application/chrome.exe',
        userDataDir:root+'.chrome-profile',headless,pipe:true,
        defaultViewport:{width:1280,height:720,deviceScaleFactor:1},
        args:['--enable-unsafe-webgpu','--disable-background-networking','--disable-component-update',
          '--disable-sync','--no-first-run','--no-default-browser-check','--disable-default-apps',
          '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1']
      })
      chrome = await browser.version()
      log(chrome,'headless',headless,'pid',browser.process().pid)
      try {
        adapter = (await trial(headless?'probe':'window','/test.html?kind=probe')).adapter
        break
      } catch(e) {
        if(!headless || !/navigator.gpu がありません|アダプターを取得できません/.test(e.message)) throw e
        await browser.close()
        headless = false
      }
    }
    if(visible) {
      const page = await browser.newPage()
      await page.goto(base+'/?offload=gpu',{waitUntil:'domcontentloaded'})
      await page.bringToFront()
      log('表示中。確認後はタブを閉じてください',page.url())
      if(!page.isClosed()) await once(page,'close')
    }
    if(['all','check'].includes(task)) await trial('check','/test.html?kind=check')
    if(['all','compat'].includes(task)) {
      await trial('fallback','/?offload=gpu&measure=1')
      await trial('verify','/?offload=verify&measure=1')
    }
    if(['all','bench'].includes(task)) {
      for(const count of [10000,50000,100000]) {
        for(const mode of count===10000?['js','wasm','gpu']:['js','gpu'])
          await trial('bench-'+count+'-'+mode,'/test.html?kind=bench&count='+count+'&mode='+mode)
      }
    }
    if(['all','page','smoke'].includes(task)) {
      for(let r=1;r<=(task==='smoke'?1:3);r++)
        for(const mode of task==='smoke'?['gpu']:['js','wasm','gpu','gpu0']) {
          const data = await trial(mode+'-'+r,'/?offload='+(mode==='gpu0'?'gpu&lag=0':mode)+'&measure=1')
          if(data.ticks!==600 || data.mode!==(mode==='gpu0'?'gpu':mode)) throw Error('計測条件の不一致')
        }
    }
  } finally {
    try { await browser?.close() } finally { srv.close();log('終了') }
  }
}).catch(e=>{log(e.stack);process.exitCode=1})
