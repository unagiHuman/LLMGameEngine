// node server.mjs [port] [address]   (Node 22 or later, nothing to install). Only this computer can reach it; the address 0.0.0.0 opens it to the others.
// A small game server: who is there and where (WebSocket /play), the best scores (GET and POST /scores), news (/news, EventSource).
// It is meant to be read and changed: a server on the internet also needs https, limits for each address, and scores it has checked itself.
import http from 'node:http';
import crypto from 'node:crypto';
import {pathToFileURL} from 'node:url';

/** A WebSocket on Node's own http server: text and binary messages, ping, close. */
export function webSocket(request, socket, protocol = '') {
  const key = request.headers['sec-websocket-key'], ws = {onmessage: null, onclose: null, open: true}; if (!key) { socket.end('HTTP/1.1 400 Bad Request\r\n\r\n'); return null; }
  socket.write('HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: ' + crypto.createHash('sha1').update(key + '258EAFA5-E914-47DA-95CA-C5AB0DC85B11').digest('base64') + (protocol ? '\r\nSec-WebSocket-Protocol: ' + protocol : '') + '\r\n\r\n'); socket.setNoDelay(true);
  const frame = (code, body) => { const n = body.length, head = n < 126 ? Buffer.from([128 | code, n]) : n < 65536 ? Buffer.from([128 | code, 126, n >> 8, n & 255]) : Buffer.alloc(10); if (n >= 65536) { head[0] = 128 | code; head[1] = 127; head.writeBigUInt64BE(BigInt(n), 2); } if (!socket.destroyed) socket.write(Buffer.concat([head, body])); };
  const end = (code, reason) => { if (!ws.open) return; ws.open = false; ws.onclose?.(code, reason); };
  ws.send = data => frame(typeof data === 'string' ? 1 : 2, Buffer.from(data)); ws.close = (code = 1000, reason = '') => { const b = Buffer.from('..' + reason); b.writeUInt16BE(code, 0); frame(8, b); socket.end(); end(code, reason); };
  let left = Buffer.alloc(0), parts = [], kind = 0; const LIMIT = 1 << 24;
  socket.on('data', d => {
    left = Buffer.concat([left, d]);
    while (left.length >= 2) {
      let n = left[1] & 127, at = 2; if (n === 126) { if (left.length < 4) return; n = left.readUInt16BE(2); at = 4; } else if (n === 127) { if (left.length < 10) return; n = Number(left.readBigUInt64BE(2)); at = 10; }
      if (n > LIMIT || !(left[1] & 128)) { ws.close(n > LIMIT ? 1009 : 1002); return; } if (left.length < at + 4 + n) return;
      const mask = left.subarray(at, at + 4), body = Buffer.from(left.subarray(at + 4, at + 4 + n)), code = left[0] & 15, last = left[0] & 128; for (let i = 0; i < n; i++) body[i] ^= mask[i & 3]; left = left.subarray(at + 4 + n);
      if (code === 8) { const c = n >= 2 ? body.readUInt16BE(0) : 1005; frame(8, body.subarray(0, 2)); socket.end(); end(c, body.subarray(2).toString()); return; } if (code === 9) { frame(10, body); continue; } if (code === 10) continue;
      if (code) kind = code; parts.push(body); if (last) { const all = Buffer.concat(parts); parts = []; ws.onmessage?.(kind === 1 ? all.toString() : all); }
    }
  });
  socket.on('error', () => { }); socket.on('close', () => end(1006, '')); return ws;
}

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
