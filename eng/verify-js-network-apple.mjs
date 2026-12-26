// node eng/verify-js-network-apple.mjs [--no-build]   (Node 24 and .tools/dotnet; no GPU, nothing outside this computer; about 20 s)
// The network of the Mac's and the iPhone's page host (Engine.Js/Jsc/JscNetwork.cs, js/jsc/web.js): a page packed as for the phone, against servers here.
// On a Mac it runs on JavaScriptCore; on Windows V8 takes its place (tests/JsAppleNetwork/V8Stand.cs). The certificates are the system's own: https is checked on the device.
import {spawn, spawnSync} from 'node:child_process'; import fs from 'node:fs'; import http from 'node:http'; import os from 'node:os'; import path from 'node:path'; import zlib from 'node:zlib'; import {fileURLToPath, pathToFileURL} from 'node:url';
import {gameServer, webSocket} from '../src/Samples.ThreeJs/js/pages/online/server.mjs'; import {openRooms} from './binary-sdk/examples/js-online/rooms.mjs';
const root = path.join(path.dirname(fileURLToPath(import.meta.url)), '..'), at = (...p) => path.join(root, ...p), out = at('artifacts/js-apple-network'), dotnet = at('.tools/dotnet'), env = {...process.env, DOTNET_ROOT: dotnet, DOTNET_CLI_TELEMETRY_OPTOUT: '1', DOTNET_NOLOGO: '1'};
if (!process.argv.includes('--no-build')) { const b = spawnSync(path.join(dotnet, 'dotnet'), ['build', at('tests/JsAppleNetwork/JsAppleNetwork.csproj'), '-c', 'Release', '-v', 'q', '-nologo', '-o', out], {env, encoding: 'utf8'}); if (b.status) { console.error(b.stdout + b.stderr); process.exit(1); } }

// The page's folder, as build-js-game-package.sh makes it.
const app = fs.mkdtempSync(path.join(os.tmpdir(), 'js-apple-')), copy = (from, to) => { fs.mkdirSync(path.dirname(path.join(app, to)), {recursive: true}); fs.copyFileSync(at(from), path.join(app, to)); };
for (const f of ['network.js', 'resources.js', 'jsc/web.js']) copy('src/Engine.Js/js/' + f, 'js/engine/' + f); for (const f of ['room.js', 'storage.js', 'save.js']) copy('src/Engine.Js.Game/js/' + f, 'js/engine/' + f); for (const f of ['package.json', 'build/three.module.js', 'build/three.core.js']) copy('third_party/three/r174/' + f, 'node_modules/three/' + f); copy('tests/JsAppleNetwork/page.js', 'src/index.js'); fs.writeFileSync(path.join(app, 'src/a.txt'), 'file'); fs.writeFileSync(path.join(app, 'package.json'), '{"type":"module"}');
const pack = spawnSync(process.execPath, ['--experimental-import-meta-resolve', at('src/Engine.Js/bundle/bundle.mjs'), '--root', app, '--module', 'src/index.js', '--out', path.join(app, 'page.bundle.js')], {encoding: 'utf8'}); if (pack.status) { console.error(pack.stdout + pack.stderr); process.exit(1); }

const listen = s => new Promise(g => s.listen(0, '127.0.0.1', () => g('http://127.0.0.1:' + s.address().port))), seen = {left: 0, code: null}, large = Buffer.from(Uint8Array.from({length: 24e6}, (_, i) => i % 251));
const plain = http.createServer(async (q, r) => {
  const url = q.url.split('?')[0], b = []; if (url === '/slow') { r.on('close', () => { if (!r.writableEnded) seen.left++; }); return; } for await (const c of q) b.push(c); const body = Buffer.concat(b), turn = (n, to) => { r.writeHead(n, {location: to}); r.end(); };
  switch (url) {
    case '/echo': return r.end(JSON.stringify({method: q.method, url: q.url, headers: q.headers, body: body.toString()})); case '/state': return r.end(JSON.stringify(seen)); case '/plain': return r.end('plain'); case '/bad': r.statusCode = 404; return r.end('no'); case '/empty': r.statusCode = 204; return r.end();
    case '/form': { const f = await new Request('http://x/', {method: 'POST', headers: q.headers, body}).formData(), file = f.get('file'); return r.end(JSON.stringify({name: f.get('name'), file: {name: file.name, type: file.type, bytes: [...await file.bytes()]}})); }
    case '/turn': return turn(302, '/echo?turned'); case '/away': return turn(307, q.headers['x-to'] + '/echo'); case '/keep': return turn(307, '/echo'); case '/round': return turn(302, '/round'); case '/packed': r.setHeader('content-encoding', 'gzip'); return r.end(zlib.gzipSync('packed '.repeat(1000))); case '/half': return r.write('a'); case '/broken': r.write('a'); return setTimeout(() => r.destroy(), 30);
    case '/part': r.write('a'); return setTimeout(() => r.end('b'), 100); case '/large': return r.end(large); case '/text': return r.end('鹿肉あ'.repeat(100000) + '終');
    case '/once': r.writeHead(200, {'content-type': 'text/event-stream'}); r.write('retry: 50\nid: 7\ndata: ' + (q.headers['last-event-id'] ?? 'new') + '\r\n\r'); return setTimeout(() => r.end('\n'), 40);
  } r.end(q.method);
});
plain.on('upgrade', (q, s) => {
  const url = q.url.split('?')[0]; if (url === '/refused') return s.end('HTTP/1.1 403 Forbidden\r\nconnection: close\r\ncontent-length: 0\r\n\r\n'); if (url !== '/echo') { const w = webSocket(q, s); if (url === '/bye') w.close(4002, 'go'); else setTimeout(() => s.destroy(), 50); return; }
  raw(q, s);
});
/** A server that sends back what comes, byte for byte: text as text, bytes as bytes, the goodbye's code and words. */
async function raw(q, s) {
  const {createHash} = await import('node:crypto'), key = createHash('sha1').update(q.headers['sec-websocket-key'] + '258EAFA5-E914-47DA-95CA-C5AB0DC85B11').digest('base64'), asked = q.headers['sec-websocket-protocol']?.split(/, */).at(-1); s.on('error', () => { }); s.write(`HTTP/1.1 101 Switching Protocols\r\nupgrade: websocket\r\nconnection: Upgrade\r\nsec-websocket-accept: ${key}\r\n${asked ? `sec-websocket-protocol: ${asked}\r\n` : ''}\r\n`);
  let b = [], have = 0, need = 2; s.on('data', d => { b.push(d); have += d.length; while (have >= need) { const all = b.length > 1 ? Buffer.concat(b) : b[0]; b = [all]; let n = all[1] & 127, o = 2; if (n === 126) { if (have < 4) { need = 4; return; } n = all.readUInt16BE(2); o = 4; } else if (n === 127) { if (have < 10) { need = 10; return; } n = Number(all.readBigUInt64BE(2)); o = 10; }
    need = o + 4 + n; if (have < need) return; const mask = all.subarray(o, o + 4), data = Buffer.from(all.subarray(o + 4, need)); for (let i = 0; i < n; i++) data[i] ^= mask[i & 3]; if ((all[0] & 15) === 8) { seen.code = n >= 2 ? data.readUInt16BE(0) : 1005; }
    s.write(Buffer.concat([Buffer.from([all[0]]), n < 126 ? Buffer.from([n]) : n < 65536 ? Buffer.from([126, n >> 8, n & 255]) : (() => { const h = Buffer.alloc(9); h[0] = 127; h.writeBigUInt64BE(BigInt(n), 1); return h; })(), data])); const over = (all[0] & 15) === 8, rest = all.subarray(need); b = rest.length ? [rest] : []; have = rest.length; need = 2; if (over) return s.end(); } });
}
const second = http.createServer((q, r) => r.end(JSON.stringify(q.headers))), Q = await listen(second); // another server, for a redirect that leaves the first one
const P = await listen(plain), game = gameServer(), G = await listen(game), lobby = http.createServer(), rooms = openRooms(lobby), R = (await listen(lobby)).replace('http', 'ws');
// The player on Node.
fs.copyFileSync(at('src/Engine.Js.Game/js/room.js'), path.join(app, 'room.mjs')); const {Room} = await import(pathToFileURL(path.join(app, 'room.mjs')).href), thing = () => ({position: {isVector3: true, x: 0, y: 0, z: 0, set(x, y, z) { Object.assign(this, {x, y, z}); }}, quaternion: {isQuaternion: true, x: 0, y: 0, z: 0, w: 1, set(x, y, z, w) { Object.assign(this, {x, y, z, w}); }}});
const other = await Room.join(R, 'x', {name: 'node'}), mine = thing(); other.onJoin = p => { p.object = thing(); }; other.onAsk = (q, p) => [q, 'node', p.info.name]; other.hosted('wolf', mine); other.onMessage = m => { if (m === 'leave') { clearInterval(frame); return other.close(); } other.send(m); other.set('answer', {鹿: 1}); }; other.share(mine); const frame = setInterval(() => { mine.position.x += .05; other.update(); const p = [...other.people.values()].find(p => p.info.name === 'apple'); if (p?.object?.position.x > 1 && !other.get('seen')) other.set('seen', p.object.position.x); }, 16);

const exe = path.join(out, process.platform === 'win32' ? 'JsAppleNetwork.exe' : 'JsAppleNetwork'), start = (...more) => new Promise(g => spawn(exe, [app, 'src/index.js', 'P=' + P, 'G=' + G, 'Q=' + Q, 'R=' + R, 'S=' + path.join(app, 'saved'), ...more], {env, stdio: 'inherit'}).on('close', g)), code = await start() || await start('only=localStorage'); // the second start reads what the first one saved
clearInterval(frame); other.close(); for (const s of [plain, second, game, lobby]) { s.closeAllConnections(); s.close(); } rooms.close(); fs.rmSync(app, {recursive: true, force: true}); console.log(code === 0 ? 'JS_NETWORK_APPLE PASS' : `JS_NETWORK_APPLE FAIL (${code})`); process.exit(code === 0 ? 0 : 1);
