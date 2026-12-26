// node server.mjs [port] [address]   (Node 22 or later, nothing to install). Only this computer can reach it; the address 0.0.0.0 opens it to the others.
// A small game server: who is there and where (WebSocket /play), the best scores (GET and POST /scores), news (/news, EventSource).
// It is meant to be read and changed: a server on the internet also needs https, limits for each address, and scores it has checked itself.
import http from 'node:http';
import {pathToFileURL} from 'node:url';

import {webSocket} from '../../../../../eng/binary-sdk/examples/js-online/rooms.mjs';
export {webSocket};

export function gameServer() {
  const people = new Map(), scores = [], readers = new Set(); let next = 1;
  const json = (r, code, value) => { r.writeHead(code, {'content-type': 'application/json'}); r.end(JSON.stringify(value)); }, all = text => { for (const p of people.values()) p.ws.send(text); };
  const server = http.createServer(async (q, r) => {
    r.setHeader('access-control-allow-origin', '*'); r.setHeader('access-control-allow-headers', 'content-type'); const path = q.url.split('?')[0]; if (q.method === 'OPTIONS') { r.writeHead(204); return r.end(); } // so that the browser build may ask from another address
    if (path === '/scores' && q.method === 'GET') return json(r, 200, scores);
    if (path === '/scores' && q.method === 'POST') {
      let text = ''; for await (const c of q) if ((text += c).length > 1000) return json(r, 413, {error: 'too long'}); let v; try { v = JSON.parse(text); } catch { return json(r, 400, {error: 'not JSON'}); }
      if (typeof v?.name !== 'string' || !Number.isFinite(v.score)) return json(r, 400, {error: 'needs name and score'}); const s = {name: v.name.slice(0, 12), score: v.score}; scores.push(s); scores.sort((a, b) => b.score - a.score); scores.length = Math.min(scores.length, 10);
      for (const e of readers) e.write(`data: ${JSON.stringify(s)}\n\n`); return json(r, 201, scores);
    }
    if (path === '/news') { r.writeHead(200, {'content-type': 'text/event-stream', 'cache-control': 'no-store'}); r.write(': hello\n\n'); readers.add(r); q.on('close', () => readers.delete(r)); return; }
    json(r, 404, {error: 'not here'});
  });
  server.on('upgrade', (q, socket) => {
    if (q.url !== '/play' || people.size >= 64) return socket.end('HTTP/1.1 404 Not Found\r\n\r\n'); const ws = webSocket(q, socket); if (!ws) return; const id = next++, me = {ws, at: null}; people.set(id, me); ws.send(JSON.stringify({you: id}));
    ws.onmessage = m => { let v; try { v = JSON.parse(m); } catch { return; } if (Array.isArray(v?.at) && v.at.length === 3 && v.at.every(Number.isFinite)) me.at = v.at; }; ws.onclose = () => { people.delete(id); all(JSON.stringify({left: id})); };
  });
  const clock = setInterval(() => { const list = [...people].filter(([, p]) => p.at).map(([id, p]) => [id, ...p.at]); if (list.length) all(JSON.stringify({people: list})); }, 50); server.on('close', () => clearInterval(clock)); return server;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) { const port = Number(process.argv[2]) || 8787; gameServer().listen(port, process.argv[3] ?? '127.0.0.1', () => console.log('game server on http://localhost:' + port)); }
