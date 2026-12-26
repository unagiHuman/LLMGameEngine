// The rooms of room.js (js/engine/room.js) on Node's own http server; nothing to install. server.mjs starts it.
//   const rooms = openRooms(http.createServer(...), {most: 16, allow(name, info, request) { return true; }});
// It passes on what the players say about themselves and keeps the values of a room while somebody is in it. It does not check whether a move is possible.
// One player is the referee (host) as long as they are connected; what is asked of them and not answered goes to the next one.
import crypto from 'node:crypto';

/** A WebSocket on Node's own http server: text and binary messages, ping, close. */
export function webSocket(request, socket, protocol = '', largest = 1 << 24) {
  const key = request.headers['sec-websocket-key'], ws = {onmessage: null, onclose: null, open: true, seen: Date.now(), get waiting() { return socket.writableLength; }}; if (!key) { socket.end('HTTP/1.1 400 Bad Request\r\n\r\n'); return null; }
  socket.write('HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: ' + crypto.createHash('sha1').update(key + '258EAFA5-E914-47DA-95CA-C5AB0DC85B11').digest('base64') + (protocol ? '\r\nSec-WebSocket-Protocol: ' + protocol : '') + '\r\n\r\n'); socket.setNoDelay(true);
  const frame = (code, body) => { const n = body.length, head = n < 126 ? Buffer.from([128 | code, n]) : n < 65536 ? Buffer.from([128 | code, 126, n >> 8, n & 255]) : Buffer.alloc(10); if (n >= 65536) { head[0] = 128 | code; head[1] = 127; head.writeBigUInt64BE(BigInt(n), 2); } if (!socket.destroyed && socket.writable) socket.write(Buffer.concat([head, body])); };
  const end = (code, reason) => { if (!ws.open) return; ws.open = false; ws.onclose?.(code, reason); };
  ws.send = data => frame(typeof data === 'string' ? 1 : 2, Buffer.from(data)); ws.ping = () => frame(9, Buffer.alloc(0)); ws.cut = () => { socket.destroy(); end(1006, ''); }; ws.close = (code = 1000, reason = '') => { const b = Buffer.from('..' + reason); b.writeUInt16BE(code, 0); frame(8, b); socket.end(); end(code, reason); };
  let left = Buffer.alloc(0), parts = [], size = 0, kind = 0;
  socket.on('data', d => {
    ws.seen = Date.now(); left = left.length ? Buffer.concat([left, d]) : d;
    while (ws.open && left.length >= 2) {
      let n = left[1] & 127, at = 2; if (n === 126) { if (left.length < 4) return; n = left.readUInt16BE(2); at = 4; } else if (n === 127) { if (left.length < 10) return; n = Number(left.readBigUInt64BE(2)); at = 10; }
      if (size + n > largest || !(left[1] & 128)) { ws.close(size + n > largest ? 1009 : 1002); return; } if (left.length < at + 4 + n) return;
      const mask = left.subarray(at, at + 4), body = Buffer.from(left.subarray(at + 4, at + 4 + n)), code = left[0] & 15, last = left[0] & 128; for (let i = 0; i < n; i++) body[i] ^= mask[i & 3]; left = left.subarray(at + 4 + n);
      if (code === 8) { const c = n >= 2 ? body.readUInt16BE(0) : 1005; frame(8, body.subarray(0, 2)); socket.end(); end(c, body.subarray(2).toString()); return; } if (code === 9) { frame(10, body); continue; } if (code === 10) continue;
      if (code) kind = code; parts.push(body); size += n; if (last) { const all = Buffer.concat(parts); parts = []; size = 0; ws.onmessage?.(kind === 1 ? all.toString() : all); }
    }
  });
  socket.on('error', () => { }); socket.on('end', () => { socket.end(); end(1006, ''); }); socket.on('close', () => end(1006, '')); return ws; // end: they closed the line without a word
}

/** most: players in a room. rate: how often a second the places go out. grace: seconds a lost player's place is kept. allow(name, info, request): true, or a text why not. letters: of all values of a room together, as JSON. */
export function openRooms(server, {most = 16, rate = 20, grace = 15, rooms: mostRooms = 1000, letters = 1 << 23, allow = () => true} = {}) {
  const rooms = new Map(), run = crypto.randomUUID(), start = performance.now(), time = () => performance.now() - start, sample = s => Array.isArray(s) && (s.length === 8 || s.length === 9) && s.slice(0, 8).every(Number.isFinite), isKey = k => typeof k === 'string' && k.length > 0 && k.length <= 64, large = v => JSON.stringify(v ?? null).length > 16000; /* as room.js */ let next = 1; const links = new Set();
  const all = (room, m, not = null) => { const text = JSON.stringify(m); for (const p of room.people.values()) if (p !== not && p.ws) p.ws.send(text); };
  const asks = room => { const h = room.people.get(room.host); for (const p of room.people.values()) for (const text of p.asks.values()) h.ws.send(text); };
  // Who is there but draws nothing (a hidden page) moves no enemies: somebody awake goes on, if there is one.
  const host = room => { const now = room.people.get(room.host); if (now?.ws && !now.asleep) return; let h = 0; for (const p of room.people.values()) if (p.ws && !p.asleep && (!h || p.id < h)) h = p.id; if (!h && now?.ws) return; if (!h) for (const p of room.people.values()) if (p.ws && (!h || p.id < h)) h = p.id; if (h && h !== room.host) { room.host = h; for (const t of room.things.values()) t.list = []; all(room, {host: h}); asks(room); } };
  const leave = (room, p) => { clearTimeout(p.timer); if (!room.people.delete(p.id)) return; all(room, {left: p.id}); if (room.people.size) host(room); else rooms.delete(room.name); };
  const size = (room, k, n) => { room.letters += n - (room.sizes.get(k) ?? 0); n ? room.sizes.set(k, n) : room.sizes.delete(k); };
  const upgrade = (request, socket) => {
    const ws = webSocket(request, socket, '', 1 << 18); if (!ws) return; links.add(ws); let room = null, me = null, budget = 400, at = Date.now(); const hurry = setTimeout(() => me || ws.close(1008, 'no join'), 5000), no = (code, text) => { ws.send(JSON.stringify({no: code, text})); ws.close(1008, code); };
    ws.onclose = code => { links.delete(ws); clearTimeout(hurry); if (!me || me.ws !== ws) return; me.ws = null; me.asks.clear(); if (code === 1000 || code === 1001 || code === 1005) return leave(room, me); me.timer = setTimeout(() => leave(room, me), grace * 1000); all(room, {away: [me.id, true]}); host(room); }; // 1001: the page was closed. Else the line was cut: wait for them
    ws.onmessage = text => {
      const t = Date.now(); budget = Math.min(400, budget + (t - at) * .2); at = t; if (--budget < 0) return no('ROOM_TOO_MANY', 'more than 200 messages a second'); let m; try { m = JSON.parse(text); } catch { return no('ROOM_BROKEN', 'not JSON'); } if (!m || typeof m !== 'object') return no('ROOM_BROKEN', 'not an object');
      if (!me) {
        if (m.v !== 1) return no('ROOM_VERSION', `the server speaks version 1, the game ${m.v}`); if (!isKey(m.join)) return no('ROOM_NAME', 'no room is named'); room = rooms.get(m.join); const old = room?.people.get(m.id);
        if (old && old.key === m.key && old.key) { me = old; clearTimeout(me.timer); const before = me.ws; me.ws = ws; me.asleep = false; before?.cut(); all(room, {away: [me.id, false]}, me); }
        else {
          if (!m.info || typeof m.info !== 'object') m.info = {}; if (large(m.info)) return no('ROOM_TOO_LARGE', 'info: 16000 letters are the most'); let ok; try { ok = allow(m.join, m.info, request); } catch (e) { console.error(e); ok = 'the server could not answer'; } if (ok !== true) return no('ROOM_REFUSED', String(ok || 'not allowed')); if (room ? room.people.size >= most : rooms.size >= mostRooms) return no('ROOM_FULL', room ? `${most} players are in "${m.join}"` : 'no more rooms'); if (!room) rooms.set(m.join, room = {name: m.join, people: new Map(), values: new Map(), things: new Map(), host: 0, letters: 0, sizes: new Map()});
          me = {id: next++, key: crypto.randomUUID(), info: m.info, ws, last: null, list: [], asks: new Map(), timer: 0, asleep: false}; room.people.set(me.id, me); all(room, {come: {id: me.id, info: me.info}}, me);
        }
        clearTimeout(hurry); host(room); ws.send(JSON.stringify({you: me.id, key: me.key, run, time: time(), host: room.host, values: Object.fromEntries(room.values), things: [...room.things].map(([n, t]) => [n, t.last]), people: [...room.people.values()].filter(p => p !== me).map(p => ({id: p.id, info: p.info, last: p.last, away: !p.ws}))})); if (room.host === me.id) asks(room); return;
      }
      if (me.ws !== ws) return;
      if (Array.isArray(m.at)) for (const s of m.at.slice(0, 4)) if (sample(s)) { me.last = s; me.list.push(s); if (me.list.length > 8) me.list.shift(); }
      if (room.host === me.id) {
        // 100 for the players (room.js). More here: those of an earlier referee stay until the next one says they are gone.
        if (Array.isArray(m.hat)) for (const [n, list] of m.hat.slice(0, 100).filter(Array.isArray)) if (isKey(n) && Array.isArray(list)) for (const s of list.slice(0, 4)) if (sample(s)) { let t = room.things.get(n); if (!t) { if (room.things.size >= 200) return no('ROOM_THINGS', '200 things are the most'); room.things.set(n, t = {last: null, list: []}); } t.last = s; t.list.push(s); if (t.list.length > 8) t.list.shift(); }
        if (isKey(m.gone) && room.things.delete(m.gone)) all(room, {gone: m.gone}, me);
        if (Array.isArray(m.answer)) { const [id, n, v] = m.answer, p = room.people.get(id); if (p?.asks.delete(n)) p.ws?.send(JSON.stringify({answer: v === undefined ? [n] : [n, v]})); }
      }
      if (Array.isArray(m.ask) && Number.isFinite(m.ask[0]) && !me.asks.has(m.ask[0])) { if (me.asks.size >= 200) return no('ROOM_TOO_MANY', '200 questions wait for an answer'); const text = JSON.stringify({ask: m.ask.slice(0, 2), from: me.id}); me.asks.set(m.ask[0], text); room.people.get(room.host)?.ws?.send(text); }
      if (typeof m.asleep === 'boolean') { me.asleep = m.asleep; host(room); }
      if (Number.isFinite(m.drop) && me.asks.delete(m.drop)) room.people.get(room.host)?.ws?.send(JSON.stringify({drop: [me.id, m.drop]})); // nobody waits for this answer any more
      if ('say' in m) { const text = JSON.stringify({say: m.say, from: me.id}); if (m.to) room.people.get(m.to)?.ws?.send(text); else for (const p of room.people.values()) if (p !== me) p.ws?.send(text); }
      if (Array.isArray(m.set) && isKey(m.set[0])) { const [k, v] = m.set; if (large(v)) return no('ROOM_TOO_LARGE', 'a value: 16000 letters are the most'); if (v === null || v === undefined) { room.values.delete(k); size(room, k, 0); } else { if (room.values.size >= 5000 && !room.values.has(k)) return no('ROOM_VALUES', '5000 values are the most'); size(room, k, JSON.stringify(v).length); if (room.letters > letters) { size(room, k, JSON.stringify(room.values.get(k) ?? '').length); return no('ROOM_VALUES', `the values of a room are ${letters} letters at the most`); } room.values.set(k, v); } all(room, {set: [k, v ?? null], from: me.id}); }
      if (Array.isArray(m.claim) && isKey(m.claim[1])) { const [n, k] = m.claim, ok = !room.values.has(k) && room.values.size < 5000; if (ok) { room.values.set(k, me.id); all(room, {set: [k, me.id], from: 0}); } ws.send(JSON.stringify({claim: [n, ok]})); }
      if (Number.isFinite(m.p)) ws.send(JSON.stringify({p: m.p, t: time()}));
    };
  };
  const clock = setInterval(() => { for (const room of rooms.values()) { const moved = [...room.people.values()].filter(p => p.list.length), things = [...room.things].filter(([, t]) => t.list.length), hat = things.length ? things.map(([n, t]) => [n, t.list]) : undefined; if (!moved.length && !hat) continue; for (const p of room.people.values()) { if (!p.ws || p.ws.waiting > 1 << 18) continue; const list = moved.filter(o => o !== p).map(o => [o.id, o.list]); if (list.length || hat && p.id !== room.host) p.ws.send(JSON.stringify({at: list.length ? list : undefined, hat: p.id !== room.host ? hat : undefined})); } for (const p of moved) p.list = []; for (const [, t] of things) t.list = []; } }, 1000 / rate);
  const watch = setInterval(() => { const t = Date.now(); for (const ws of links) if (t - ws.seen > 12000 || ws.waiting > 1 << 22) ws.cut(); else if (t - ws.seen > 4000) ws.ping(); }, 2000);
  server.on('upgrade', upgrade); const close = () => { server.off('upgrade', upgrade); server.off('close', close); clearInterval(clock); clearInterval(watch); for (const r of rooms.values()) for (const p of r.people.values()) clearTimeout(p.timer); for (const ws of [...links]) { ws.onclose = null; ws.cut(); } links.clear(); rooms.clear(); }; server.on('close', close); return {rooms, close};
}
