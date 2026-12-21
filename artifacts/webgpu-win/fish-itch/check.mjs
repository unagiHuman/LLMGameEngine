import {createServer} from 'node:http'
import {once} from 'node:events'
import {createRequire} from 'node:module'
import {dirname, join, extname} from 'node:path'
import {fileURLToPath} from 'node:url'
import {appendFileSync, existsSync, mkdirSync, readFileSync, readdirSync, writeFileSync} from 'node:fs'
import {withGpuLock} from '../fish-compute/gpu-lock.cjs'

const here = dirname(fileURLToPath(import.meta.url))
const root = join(here, 'out/ReefSchool')
const mount = '/games/reef/'
const files = new Map(readdirSync(root, {recursive:true, withFileTypes:true})
  .filter(f => f.isFile()).map(f => {
    const path = join(f.parentPath, f.name)
    return [mount + path.slice(root.length + 1).replaceAll('\\', '/'), readFileSync(path)]
  }))
const types = {'.html':'text/html; charset=utf-8', '.jpg':'image/jpeg', '.js':'text/javascript',
  '.wgsl':'text/plain; charset=utf-8'}
const coop = 'Cross-Origin-Opener-Policy', coep = 'Cross-Origin-Embedder-Policy'

async function listen(serve) {
  const server = createServer(serve).listen(0, '127.0.0.1')
  await once(server, 'listening')
  return {origin:'http://127.0.0.1:' + server.address().port, close() {
    server.close()
    server.closeAllConnections()
  }}
}
function staticSite(sab, log, embedded) {
  return listen((req, res) => {
    if (embedded && req.url === '/') return embedded(req, res)
    const path = req.url.split('?')[0]
    const data = files.get(path)
    log(data ? 200 : 404, req.url)
    if (!data) { res.writeHead(404); res.end(); return }
    if (sab) res.setHeader(coep, 'require-corp')
    res.setHeader('Content-Type', types[extname(path)] || 'text/plain')
    res.end(data)
  })
}
function wrapper(url, sab, log) {
  return (req, res) => {
    log('外側', req.url)
    if (req.url !== '/') { res.writeHead(404); res.end(); return }
    if (sab) {
      res.setHeader(coop, 'same-origin')
      res.setHeader(coep, 'credentialless')
    }
    res.setHeader('Content-Type', types['.html'])
    res.end('<!doctype html><link rel="icon" href="data:,"><body style="margin:0">' +
      '<iframe style="border:0;display:block" width="1280" height="720" ' +
      'allow="cross-origin-isolated" src="' + url + '"></iframe>')
  }
}

// Sample the drawing buffer in the render callback, before WebGL clears it.
function observe() {
  const reef = window.reefSchool
  const frames = [], intervals = []
  reef.onFrame = (duration, interval) => {
    if (reef.ticks <= 64 || !Number.isFinite(interval)) return
    frames.push(duration)
    intervals.push(interval)
    if (frames.length !== 600) return
    delete reef.onFrame
    const canvas = document.querySelector('canvas')
    const {width, height} = canvas
    const copy = document.createElement('canvas')
    copy.width = width
    copy.height = height
    const ctx = copy.getContext('2d')
    ctx.drawImage(canvas, 0, 0)
    const pixels = ctx.getImageData(0, 0, width, height).data
    let sum = 0, squares = 0
    for (let p = 0; p < pixels.length; p += 4) {
      const y = .2126*pixels[p] + .7152*pixels[p+1] + .0722*pixels[p+2]
      sum += y
      squares += y*y
    }
    const mean = sum / (width*height)
    const variance = squares / (width*height) - mean*mean
    const stats = a => {
      a.sort((x,y) => x-y)
      return {n:a.length, median:(a[299]+a[300])/2, p95:a[569]}
    }
    const badge = document.getElementById('reef-mode')
    const {mode, reason, requested, lag, adapter, ticks, skipped} = reef
    window.sample = {mode, reason, requested, lag, adapter, ticks, skipped,
      badge:badge?.checkVisibility() ? badge.innerText : '', hasGPU:!!navigator.gpu,
      isolated:crossOriginIsolated, viewport:[innerWidth, innerHeight],
      canvas:{width, height, mean, variance}, frameMs:stats(frames), intervalMs:stats(intervals)}
  }
}

async function trial(browser, dir, kind, scenario) {
  const name = kind + '-' + scenario
  const base = join(dir, name)
  const log = (...args) => appendFileSync(base + '.log', new Date().toISOString() + ' ' + args.join(' ') + '\n')
  const sab = kind === 'itch-sab'
  const result = {kind, scenario, chrome:await browser.version(), exceptions:[], consoleErrors:[],
    failed:[], httpErrors:[], documents:[], announcements:[]}
  const expected = scenario === 'auto' ? 'gpu' : 'js'
  const reason = {auto:'', js:'URL で JS を指定', missing:'Error: navigator.gpu がありません'}[scenario]
  let site, outer, page
  try {
    const path = mount + 'index.html' + (scenario === 'js' ? '?offload=js' : '')
    const embedded = sab && process.argv[2] !== '--split-sab'
    site = await staticSite(sab, log, embedded && wrapper(path, sab, log))
    const url = site.origin + path
    if (kind !== 'plain' && !embedded) outer = await listen(wrapper(url, sab, log))
    result.embedding = embedded ? 'same-origin' : outer ? 'cross-origin' : 'direct'
    log(kind, scenario, result.embedding)
    page = await browser.newPage()
    const cdp = await page.createCDPSession()
    cdp.on('Network.loadingFailed', e => log('Network.loadingFailed', JSON.stringify(e)))
    cdp.on('Audits.issueAdded', e => log('Audits.issueAdded', JSON.stringify(e.issue)))
    await cdp.send('Network.enable')
    await cdp.send('Audits.enable')
    page.on('pageerror', e => { result.exceptions.push(String(e)); log(e.stack ?? e) })
    page.on('error', e => { result.exceptions.push(String(e)); log(e) })
    page.on('console', m => {
      log(m.type(), m.text())
      if (m.type() === 'error') result.consoleErrors.push(m.text())
      if (m.text().startsWith('ReefSchool ')) result.announcements.push(m.text())
    })
    page.on('requestfailed', r => { result.failed.push([r.url(), r.failure()]); log('通信失敗', r.url()) })
    page.on('response', r => {
      if (r.status() >= 400) result.httpErrors.push([r.status(), r.url()])
      if (r.request().resourceType() === 'document') {
        const headers = r.headers()
        result.documents.push({url:r.url(), status:r.status(), coop:headers[coop.toLowerCase()] ?? null,
          coep:headers[coep.toLowerCase()] ?? null})
      }
    })
    if (scenario === 'missing') await page.evaluateOnNewDocument(() => {
      Object.defineProperty(navigator, 'gpu', {value:undefined})
    })
    await page.goto(embedded ? site.origin : outer?.origin ?? url, {waitUntil:'load', timeout:90000})
    const frame = page.frames().find(f => f.url() === url)
    if (!frame || !!frame.parentFrame() !== (kind !== 'plain')) throw Error('ゲームの表示先が異なります')
    await frame.waitForFunction(() => !!window.reefSchool, {timeout:30000})
    await frame.evaluate(observe)
    await frame.waitForFunction(() => window.sample || window.reefSchool.error, {timeout:180000, polling:200})
    Object.assign(result, await frame.evaluate(() => ({...window.sample, error:window.reefSchool.error})))
  } catch (e) {
    result.error = String(e)
    log(e.stack)
  } finally {
    if (page) {
      try {
        await page.screenshot({path:base + '.png'})
      } catch (e) { result.exceptions.push(String(e)) }
      await page.close().catch(e => result.exceptions.push(String(e)))
    }
    outer?.close()
    site?.close()
  }
  result.notFound = result.httpErrors.filter(([status]) => status === 404).length
  const {canvas, badge, documents} = result
  result.checks = {
    delivery:documents.length === (kind === 'plain' ? 1 : 2) && result.isolated === sab && documents.every((doc, i) =>
      doc.status === 200 && doc.coop === (sab && !i ? 'same-origin' : null) &&
      doc.coep === (sab ? (i ? 'require-corp' : 'credentialless') : null)),
    mode:result.mode === expected && result.reason === reason && result.lag === (expected === 'gpu' ? 1 : 0)
      && result.hasGPU === (scenario !== 'missing'),
    notice:!!badge && badge.startsWith(expected.toUpperCase()) && badge.includes(reason)
      && result.announcements.includes('ReefSchool ' + badge),
    ticks:result.ticks >= 600 && result.frameMs?.n === 600 && result.intervalMs?.n === 600,
    canvas:!!canvas && canvas.width === 1280 && canvas.height === 720 &&
      result.viewport.join('x') === '1280x720' && canvas.mean > 1 && canvas.mean < 254 && canvas.variance > 1,
    errors:!result.error && !result.exceptions.length && !result.consoleErrors.length &&
      !result.httpErrors.length && !result.failed.length && result.notFound === 0
  }
  result.ok = Object.values(result.checks).every(Boolean)
  writeFileSync(base + '.json', JSON.stringify(result, null, 2) + '\n')
  log(result.ok ? '成功' : '失敗', JSON.stringify(result.checks))
  console.log(name, result.ok, result.ticks, result.mode, result.error ?? result.checks)
  return result.ok
}

if (process.argv[2] === '--serve') {
  const site = await staticSite(false, console.log)
  console.log(site.origin + mount + 'index.html')
} else {
  const puppeteer = createRequire(import.meta.url)('C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/threejs-comparison/tools/node_modules/puppeteer-core')
  await withGpuLock('webgpu-fish-itch', async waited => {
    let i = 1, dir
    do {
      dir = join(here, 'check-' + String(i++).padStart(2, '0'))
    } while (existsSync(dir))
    mkdirSync(dir)
    const log = (...args) => {
      console.log(...args)
      appendFileSync(join(dir, 'run.log'), new Date().toISOString() + ' ' + args.join(' ') + '\n')
    }
    log('GPU ロック取得、待ち時間', waited, 'ms', dir)
    let browser
    try {
      for (const headless of ['new', false]) {
        const profile = join(here, '.chrome-profile')
        mkdirSync(profile, {recursive:true})
        browser = await puppeteer.launch({
          executablePath:'C:/Program Files/Google/Chrome/Application/chrome.exe',
          userDataDir:profile, headless, pipe:true, env:{...process.env, TMP:profile, TEMP:profile},
          defaultViewport:{width:1280, height:720, deviceScaleFactor:1},
          args:['--enable-unsafe-webgpu', '--disable-background-networking', '--disable-component-update',
            '--disable-sync', '--no-first-run', '--no-default-browser-check', '--disable-default-apps',
            '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1']
        })
        log(await browser.version(), 'headless', headless, 'pid', browser.process().pid)
        const probe = await listen((req,res) => res.end('<!doctype html><link rel="icon" href="data:,">'))
        try {
          const page = await browser.newPage()
          await page.goto(probe.origin)
          const available = await page.evaluate(async () => !!await navigator.gpu?.requestAdapter({powerPreference:'high-performance'}))
          await page.close()
          log('WebGPU アダプター', available)
          if (available || !headless) break
        } finally { probe.close() }
        await browser.close()
        browser = null
      }
      const kinds = process.argv[2] === '--split-sab' ? ['itch-sab'] : ['plain', 'itch-sab', 'itch-plain']
      for (const kind of kinds) {
        for (const scenario of ['auto', 'js', 'missing']) {
          const ok = await trial(browser, dir, kind, scenario)
          log(kind, scenario, ok ? '成功' : '失敗')
          if (!ok) process.exitCode = 1
        }
      }
    } catch (e) {
      log(e.stack)
      throw e
    } finally {
      await browser?.close()
      log('Chrome 終了')
    }
  })
}
