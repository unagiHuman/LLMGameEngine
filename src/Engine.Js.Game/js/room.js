// Several players in one place: who is there, where they are (smooth), messages, values all of them see. A lost connection comes back by itself.
//
//   import {Room} from '../js/engine/room.js';
//   const room = await Room.join('ws://localhost:8787', 'lawn', {name: 'Mika'});   // server, room, what the others may know about you
//   room.share(player, () => ({running}));                                       // your Object3D; the second one (optional) is anything small that goes with it
//   room.onJoin = p => { p.object = makePerson(p.info.name); scene.add(p.object); };  // also for those who are there already
//   room.onLeave = p => scene.remove(p.object);
//   each frame, after your own movement:  room.update();                         // moves every p.object; p.data is what they gave with it
//
// room.send(message, person?)  -> room.onMessage = (message, person) => ...      a moment: a shot, a word of chat. Not kept
// room.set('door', true)       -> room.onChange = (key, value) => ...            a state: kept by the room, also for those who come later; room.get('door')
// await room.claim('nut7')     -> true for one player only: who picks a thing up
// room.isHost: true for one player, the referee, who moves the enemies and decides. When they leave, or their page is hidden and calls no update(), another one goes on:
//   room.hosted('wolf', wolf, () => ({angry}));      everybody, with their own Object3D. if (room.isHost) moveWolf(dt); for the others room.update() moves it
//   room.onAsk = (question, person) => answer;       everybody sets it, it runs at the referee only: checks, room.set(...), answers
//   const hit = await room.ask({shot: 'wolf'});      the referee's answer; undefined when there is none (the connection was lost)
// room.time: seconds, the same for all: platforms, countdowns.
// Each player decides where they are: good for playing together, not proof against cheating. Every on... is called inside update().
// The server: examples/js-online/server.mjs (Node, nothing to install). Plain JavaScript, no three.js in it. Docs: spec/js-room-v1.md.
const VERSION = 1, LIMIT = 16000, WARP = 100, AHEAD = 100, LETTERS = 64000, PARTS = 6, PATIENCE = 8000, ASLEEP = 3000, now = () => performance.now();
const fail = (code, text) => { throw Object.assign(Error(`${code}: ${text}`), {code}); };
const round = (v, n) => Math.round(v * n) / n, median = l => [...l].sort((a, b) => a - b)[l.length >> 1];
const pack = (v, what) => { const s = JSON.stringify(v); if (s !== undefined && s.length > LIMIT) fail('ROOM_TOO_LARGE', `${what} is ${s.length} letters as JSON; ${LIMIT} are the most. Send what changed, not everything`); return s; };

/** Something that moves on another player's computer. `object`: an Object3D, room.update() moves it. `data`: what they gave with it. */
class Track {
  object = null; data = null; #samples = []; #late = []; #gaps = []; #clock = null; #last = 0; #off = [0, 0, 0]; #ahead = null; #least = 0; #delay = 100;
  // A sample is [their time in ms, x, y, z, qx, qy, qz, qw, data].
  _take(list, at, old) {
    for (const s of list) { const l = this.#samples.at(-1); if (l && s[0] <= l[0]) continue; if (l && s[0] - l[0] < 500) { this.#gaps.push(s[0] - l[0]); if (this.#gaps.length > 20) this.#gaps.shift(); } this.#samples.push(s); }
    if (this.#samples.length > 200) this.#samples.splice(0, 100); if (!old) { this.#late.push(at - list.at(-1)[0]); if (this.#late.length > 40) this.#late.shift(); }
    if (this.#late.length) { const sorted = [...this.#late].sort((a, b) => a - b); this.#least = sorted[0]; this.#delay = Math.min(500, Math.max(50, sorted[Math.floor((sorted.length - 1) * .95)] - sorted[0] + (this.#gaps.length ? median(this.#gaps) : 50) + 10)); }
  }
  /** soft: somebody else moves it from now on; it goes from where it is seen to where they have it. */
  _restart(soft = false) { this.#samples = []; this.#delay = 100; this.#late = []; this.#gaps = []; this.#clock = null; this.#ahead = soft && this.object ? [0, 0, 0] : null; }
  get _newest() { return this.#samples.at(-1) ?? null; }
  /** How far behind their own screen they are shown here, in ms, without the way through the network. */
  get delay() { return this.#delay; }
  _show(at) {
    const l = this.#samples; if (!l.length) return; const target = this.#late.length ? at - this.#least - this.#delay : l.at(-1)[0], dt = at - this.#last; this.#last = at;
    // Their clock here runs a little faster or slower to where it should be, and jumps only when it is far off.
    const off = this.#clock === null ? Infinity : target - (this.#clock + dt); this.#clock = Math.abs(off) > 500 ? target : this.#clock + dt + Math.max(-.1 * dt, Math.min(.1 * dt, off)); const t = this.#clock;
    while (l.length > 2 && l[1][0] <= t) l.shift(); const a = l[0], b = l[1] ?? a, gap = b[0] - a[0]; this.data = (t >= b[0] ? b : a)[8] ?? null; const o = this.object; if (!o) return;
    // Nothing newer came in time: they go on as they went, for a moment (AHEAD ms). What that was wrong by goes away softly.
    let k = gap && t > a[0] ? (t - a[0]) / gap : 0; const put = Math.hypot(b[1] - a[1], b[2] - a[2], b[3] - a[3]) > WARP * gap / 1000, ahead = k > 1; if (put) k = k >= 1 ? 1 : 0; else if (ahead) k = gap < 500 ? Math.min(k, 1 + AHEAD / gap) : 1; // put: too fast to have walked, not drawn on the way
    const p = o.position, e = this.#off, x = a[1] + (b[1] - a[1]) * k, y = a[2] + (b[2] - a[2]) * k, z = a[3] + (b[3] - a[3]) * k; if (put) e.fill(0); else if (this.#ahead && !ahead) { const v = this.#ahead; e[0] = p.x + v[0] * dt - x; e[1] = p.y + v[1] * dt - y; e[2] = p.z + v[2] * dt - z; if (Math.hypot(...e) > 2) e.fill(0); } else { const f = Math.exp(-dt / 60); for (let i = 0; i < 3; i++) e[i] = Math.abs(e[i]) < 1e-3 ? 0 : e[i] * f; } this.#ahead = !ahead || put || k <= 1 ? null : k < 1 + AHEAD / gap ? [1, 2, 3].map(i => (b[i] - a[i]) / gap) : [0, 0, 0];
    p.set(x + e[0], y + e[1], z + e[2]);
    const s = a[4] * b[4] + a[5] * b[5] + a[6] * b[6] + a[7] * b[7] < 0 ? -k : k, q = [4, 5, 6, 7].map(i => a[i] * (1 - k) + b[i] * s), n = Math.hypot(...q) || 1; o.quaternion.set(q[0] / n, q[1] / n, q[2] / n, q[3] / n);
  }
}
/** Somebody else in the room. */
class Person extends Track { away = false; constructor(id, info) { super(); this.id = id; this.info = info; } }

/** One object's way to the others: what to say of it now, or null. */
class Sender {
  #sent = null; #at = -Infinity; #still = false; #moved = false; #nan = false;
  constructor(object, more, rate) {
    if (object !== null && !(object?.position?.isVector3 && object.quaternion?.isQuaternion)) fail('ROOM_SHARE_OBJECT', 'an Object3D is shared (its position and quaternion are sent), or null'); if (more !== null && typeof more !== 'function') fail('ROOM_SHARE_DATA', 'what goes with the object is a function: () => ({running})');
    if (!(rate >= 1 && rate <= 60)) fail('ROOM_RATE', 'rate is 1 to 60 a second'); this.object = object; this.more = more; this.rate = rate;
  }
  again() { this.#sent = null; }
  next(at) {
    const o = this.object; if (!o || at - this.#at < 1000 / this.rate - 4) return null;
    const p = o.position, q = o.quaternion, s = [Math.round(at), round(p.x, 1000), round(p.y, 1000), round(p.z, 1000), round(q.x, 1e4), round(q.y, 1e4), round(q.z, 1e4), round(q.w, 1e4)]; if (!s.every(Number.isFinite)) { if (!this.#nan) console.error('ROOM_SHARE_NAN: the shared object is not at a place (NaN); nothing is sent until it is'); this.#nan = true; return null; } this.#nan = false;
    if (this.more) { const d = this.more(); pack(d, 'what goes with the object'); if (d !== undefined && d !== null) s.push(d); }
    const text = JSON.stringify(s.slice(1)), list = [s]; if (text === this.#sent?.text) { if (this.#still || !this.#moved) { this.#still = true; return null; } this.#still = true; this.#moved = false; } // stopped: said once, then nothing is sent
    else { this.#moved = !!this.#sent; if (this.#still && this.#sent) { const before = [...this.#sent.s]; before[0] = Math.max(before[0] + 1, Math.round(this.#at), Math.round(at - 1000 / this.rate)); if (before[0] < s[0]) list.unshift(before); } this.#still = false; } // it stood there until just now
    this.#sent = {text, s}; this.#at = at; return list;
  }
}
/** Something the referee moves for everybody. */
class Hosted extends Track { _send = null; }

export class Room {
  /** Resolves when the player is in the room; rejects with error.code ROOM_NO_SERVER, ROOM_FULL or ROOM_REFUSED. `info`: anything small, the others read it as person.info. */
  static async join(address, name = 'room', info = {}, {timeout = 8} = {}) {
    if (typeof WebSocket !== 'function') fail('ROOM_NO_NETWORK', 'this platform has no WebSocket'); const url = new URL(address); url.protocol = {'http:': 'ws:', 'https:': 'wss:'}[url.protocol] ?? url.protocol;
    if (typeof name !== 'string' || !name || name.length > 64) fail('ROOM_NAME', 'the name of a room is a text of 1 to 64 letters'); pack(info, 'info'); const room = new Room(url.href, name, info);
    await new Promise((ok, no) => { const end = f => v => { clearTimeout(timer); room.#first = null; f(v); }, timer = setTimeout(() => room.#first?.no(Object.assign(Error(`ROOM_NO_SERVER: ${url.origin} did not answer in ${timeout} s`), {code: 'ROOM_NO_SERVER'})), timeout * 1000); room.#first = {ok: end(ok), no: end(e => { room.close(); no(e); })}; room.#connect(); }); return room;
  }
  onJoin = null; onLeave = null; onMessage = null; onChange = null; onHost = null;
  /** (question, person) => answer, or a promise of it. Runs at the referee only; the referee's own questions come as room.me. */
  onAsk = null;
  /** (state): 'open', 'lost' (it is trying to come back), 'closed'. */
  onState = null;
  /** The others: id -> person. */
  people = new Map(); id = 0; hostId = 0; state = 'joining'; ping = 0; closedBy = null;
  #url; #name; #info; #key = null; #run = null; #ws = null; #first = null; #tries = 0; #again = 0; #beat = 0; #silent = 0; #mine = null; #things = new Map(); #asks = new Map(); #ask = 0; #old = false;
  #values = new Map(); #own = new Map(); #unsent = new Set(); #claims = new Map(); #claim = 0; #judged = new Set(); #turn = 0; #parts = PARTS; #sentAt = 0; #patience = 0; #updated = now(); #asleep = false; #events = []; #trips = []; #offset = null; #time = 0;
  constructor(url, name, info) { this.#url = url; this.#name = name; this.#info = info; }
  get name() { return this.#name; } get isHost() { return this.hostId === this.id && this.state === 'open'; }
  /** You, as onAsk sees the others. */
  get me() { return {id: this.id, info: this.#info, object: this.#mine?.object ?? null, data: this.#mine?.more?.() ?? null, away: false}; }
  /** Seconds, the same number for everyone in the room; never goes back, but starts again with a server that was started again. */
  get time() { return this.#time = Math.max(this.#time, this.#offset === null ? 0 : (now() + this.#offset) / 1000); }

  #connect() {
    const ws = this.#ws = new WebSocket(this.#url); let why = null; ws.onopen = () => ws.send(JSON.stringify({v: VERSION, join: this.#name, info: this.#info, id: this.id, key: this.#key})); ws.onmessage = e => { if (this.#ws === ws) { this.#silent = 0; const m = JSON.parse(e.data); if (m.no) why = m; else this.#hear(m, now()); } };
    ws.onclose = () => { if (this.#ws === ws) this.#lost(why); }; clearTimeout(this.#patience); if (!this.#first) this.#patience = setTimeout(() => { if (this.#ws === ws && this.state === 'lost') { this.#lost(null); ws.close(); } }, PATIENCE); // a server that takes the line and says nothing
  }
  #lost(why) {
    this.#ws = null; clearInterval(this.#beat); clearTimeout(this.#patience); this.#unanswered(); if (this.state === 'closed') return;
    const e = why ? Object.assign(Error(`${why.no}: ${why.text}`), {code: why.no}) : Object.assign(Error(`ROOM_NO_SERVER: no room server answers at ${this.#url} (start one: node server.mjs)`), {code: 'ROOM_NO_SERVER'}); if (this.#first) return this.#first.no(e);
    if (why && why.no !== 'ROOM_FULL') { console.error(e.message); this.closedBy = why.no; this.#state('closed'); return; } this.#state('lost'); const wait = Math.min(8000, 500 * 2 ** this.#tries++) * (.75 + Math.random() / 2); this.#again = setTimeout(() => this.#connect(), wait);
  }
  #unanswered() { for (const f of this.#claims.values()) f(false); this.#claims.clear(); for (const f of [...this.#asks.values()]) f(undefined); }
  #state(s) { if (this.state === s) return; this.state = s; this.#tell(() => this.onState?.(s)); }
  #tell(f) { this.#events.push(f); if (this.#events.length > 20000) { this.#events.splice(0, 10000); console.warn('ROOM_NOT_UPDATED: 20000 events wait for room.update(); the older half is gone. Call it each frame'); } }
  #hear(m, at) {
    if (m.you) {
      clearTimeout(this.#patience); this.#asleep = false; if (m.run !== this.#run) this.#time = 0; const again = m.run === this.#run && m.you === this.id; if (!again) for (const p of [...this.people.values()]) this.#leave(p); this.#run = m.run; this.id = m.you; this.#key = m.key; this.#tries = 0; this.#mine?.again(); for (const t of this.#things.values()) t._send?.again(); this.#old = !m.things; this.#offset = null; this.#trips = []; this.#clockFrom(m.time, at, at);
      const here = new Set(m.people.map(p => p.id)); for (const p of [...this.people.values()]) if (!here.has(p.id)) this.#leave(p); for (const p of m.people) { this.#come(p, at); }
      const kept = new Map(Object.entries(m.values)); for (const k of this.#values.keys()) if (!kept.has(k) && !this.#unsent.has(k)) this.#value(k, undefined, null); this.#own.clear(); for (const [k, v] of kept) if (!this.#unsent.has(k) && JSON.stringify(v) !== JSON.stringify(this.#values.get(k))) this.#value(k, v, null);
      this.#host(m.host); if (m.host !== this.id) for (const [n, last] of m.things ?? []) { const t = this.#thing(n); t._restart(true); t._take([last], at, true); } this.#state('open'); for (const k of [...this.#unsent]) { this.#unsent.delete(k); this.#give(k); } clearInterval(this.#beat); this.#silent = 0; const beat = () => { if (++this.#silent > 3) { const w = this.#ws; this.#lost(null); w?.close(4000); } else { const asleep = now() - this.#updated > ASLEEP; if (asleep !== this.#asleep) this.#write({asleep: this.#asleep = asleep}); this.#write({p: now()}); } }; this.#beat = setInterval(beat, 2000); beat(); this.#first?.ok(); return;
    }
    if (m.at) for (const [id, list] of m.at) this.people.get(id)?._take(list, at, false);
    if (m.hat && !this.isHost) for (const [n, list] of m.hat) this.#thing(n)._take(list, at, false); if (m.gone) this.#things.get(m.gone)?._restart();
    if (m.ask) this.#judge(m.ask, m.from, true); if (m.drop) this.#judged.delete(m.drop.join()); if (m.answer) this.#asks.get(m.answer[0])?.(m.answer[1]);
    if (m.come) this.#come(m.come, at); if (m.left) { const p = this.people.get(m.left); if (p) this.#leave(p); } if (m.away) { const p = this.people.get(m.away[0]); if (p) { p.away = m.away[1]; if (!p.away) p._restart(); } } if (m.host) this.#host(m.host);
    if ('say' in m) { const p = this.people.get(m.from); if (p) this.#tell(() => this.onMessage?.(m.say, p)); }
    if (m.set) { const [k, v] = m.set, own = this.#own.get(k) ?? 0; if (m.from === this.id) own > 1 ? this.#own.set(k, own - 1) : this.#own.delete(k); else if (!own) this.#value(k, v, this.people.get(m.from) ?? null); } // while an own one is on its way, that one is the later
    if (m.claim) { const [n, ok] = m.claim, f = this.#claims.get(n); this.#claims.delete(n); f?.(ok); }
    if ('p' in m) { this.ping = Math.round(at - m.p); this.#clockFrom(m.t, m.p, at); }
  }
  #clockFrom(server, from, to) { this.#trips.push([to - from, server - (from + to) / 2]); if (this.#trips.length > 10) this.#trips.shift(); const l = this.#trips.length > 1 ? this.#trips.filter(t => t[0] > 0) : this.#trips; this.#offset = (l.length ? l : this.#trips).reduce((a, b) => b[0] < a[0] ? b : a)[1]; }
  #come({id, info, last, away}, at) { let p = this.people.get(id); if (!p) { p = new Person(id, info); this.people.set(id, p); this.#tell(() => this.onJoin?.(p)); } else p._restart(); p.away = !!away; if (last) p._take([last], at, true); }
  #leave(p) { this.people.delete(p.id); this.#tell(() => this.onLeave?.(p)); }
  #thing(n) { let t = this.#things.get(n); if (!t) this.#things.set(n, t = new Hosted()); return t; }
  // A question waits here for update(). Who asked may have given up by then (`timeout`): it is not judged any more. asked: it came from the server, which keeps it until it is answered.
  #judge([n, question], from, asked) {
    const key = from + ',' + n; this.#judged.add(key);
    this.#tell(() => {
      const own = from === this.id; if (!this.#judged.delete(key) || own && !this.#asks.has(n)) return; const person = own ? this.me : this.people.get(from), answer = v => { if (v !== undefined) pack(v, 'the answer'); if (own) this.#asks.get(n)?.(v); if (asked) this.#write({answer: v === undefined ? [from, n] : [from, n, v]}); }; if (!person) return; if (!this.isHost) { if (own) answer(undefined); return; } // the next referee gets it from the server
      const wrong = e => { answer(undefined); globalThis.reportError ? globalThis.reportError(e) : console.error(e); }; if (!this.onAsk) { console.error('ROOM_NO_ONASK: a player asks and room.onAsk is not set; set it for everybody, anyone can become the referee'); return answer(undefined); }
      try { const v = this.onAsk(question, person); typeof v?.then === 'function' ? v.then(answer).catch(wrong) : answer(v); } catch (e) { wrong(e); }
    });
  }
  // The new referee has the things where the last one said, a little further than they were seen here. The others go on from where they see them.
  #host(id) {
    if (id === this.hostId) return; this.hostId = id; for (const t of this.#things.values()) { const s = id === this.id ? t._newest : null; t._restart(true); t._send?.again(); if (s) this.#tell(() => { const o = t.object; if (s[8] !== undefined) t.data = s[8]; if (o) { o.position.set(s[1], s[2], s[3]); o.quaternion.set(s[4], s[5], s[6], s[7]); } }); }
    this.#tell(() => this.onHost?.(this.people.get(id) ?? null, this.isHost));
  }
  #value(k, v, p) { v === undefined || v === null ? this.#values.delete(k) : this.#values.set(k, v); this.#tell(() => this.onChange?.(k, v ?? undefined, p)); }
  #write(m) { if (this.#ws?.readyState !== 1 || this.state !== 'open') return false; this.#ws.send(JSON.stringify(m)); return true; }
  #give(k) { if (this.#write({set: [k, this.#values.get(k) ?? null]})) this.#own.set(k, (this.#own.get(k) ?? 0) + 1); else this.#unsent.add(k); }

  /** Your own Object3D: its position and rotation go to the others `rate` times a second while they change. `more()`: anything small that goes with it. */
  share(object, more = null, {rate = 20} = {}) {
    this.#mine = new Sender(object, more, rate);
  }
  /** Something the referee moves: everybody calls this with the same name and their own Object3D. Returns {object, data}. null instead of the object: it is not there any more. */
  hosted(name, object, more = null, {rate = 20} = {}) {
    if (typeof name !== 'string' || !name || name.length > 64) fail('ROOM_KEY', 'a name is a text of 1 to 64 letters'); if (this.#old) fail('ROOM_SERVER_OLD', 'this room server knows no referee; take rooms.mjs of this SDK'); const send = new Sender(object, more, rate);
    if (!object) { const t = this.#things.get(name); this.#things.delete(name); if (t && this.isHost) this.#write({gone: name}); return null; }
    const t = this.#thing(name); if (!t._send && [...this.#things.values()].filter(t => t._send).length >= 100) fail('ROOM_THINGS', '100 hosted things are the most'); t.object = object; t._send = send; return t;
  }
  /** Asks the referee (room.onAsk there). Another referee is asked when this one leaves. undefined: no answer (connection lost, no onAsk, an error there, `timeout` seconds). */
  ask(question, {timeout = 20} = {}) {
    if (question === undefined) fail('ROOM_MESSAGE', 'undefined cannot be asked'); if (this.#old) fail('ROOM_SERVER_OLD', 'this room server knows no referee; take rooms.mjs of this SDK'); const text = pack(question, 'the question'), n = ++this.#ask; if (this.state !== 'open') return Promise.resolve(undefined);
    return new Promise(go => { const timer = setTimeout(() => { this.#asks.get(n)?.(undefined); this.#write({drop: n}); }, timeout * 1000); this.#asks.set(n, v => { clearTimeout(timer); this.#asks.delete(n); go(v); }); if (this.isHost) this.#judge([n, JSON.parse(text)], this.id, false); else if (!this.#write({ask: [n, question]})) this.#asks.get(n)(undefined); });
  }
  /** To everyone else, or to one person. false: the connection is lost at the moment, it was not sent. */
  send(message, person = null) { if (message === undefined) fail('ROOM_MESSAGE', 'undefined cannot be sent'); pack(message, 'the message'); return this.#write({say: message, to: person ? person.id ?? person : 0}); }
  /** A value the room keeps. undefined takes it away. The last one wins; sent later if the connection is lost. */
  set(key, value) { if (typeof key !== 'string' || !key || key.length > 64) fail('ROOM_KEY', 'a key is a text of 1 to 64 letters'); const s = pack(value ?? null, `the value of ${key}`); this.#value(key, JSON.parse(s) ?? undefined, null); this.#give(key); }
  get(key) { return this.#values.get(key); }
  /** Every key and value. */
  get values() { return Object.fromEntries(this.#values); }
  /** true for the first player who asks for this key (it then has that player's id as its value); false for all others, and without a connection. */
  claim(key) { if (typeof key !== 'string' || !key || key.length > 64) fail('ROOM_KEY', 'a key is a text of 1 to 64 letters'); const n = ++this.#claim; return this.#write({claim: [n, key]}) ? new Promise(go => this.#claims.set(n, go)) : Promise.resolve(false); }
  /** Each frame. Calls the on... functions, moves the others, sends your own place. */
  update() {
    this.#updated = now(); if (this.#asleep) this.#write({asleep: this.#asleep = false});
    const events = this.#events; this.#events = []; for (const f of events) try { f(); } catch (e) { globalThis.reportError ? globalThis.reportError(e) : console.error(e); }
    const at = now(); for (const p of this.people.values()) p._show(at); if (!this.isHost) for (const t of this.#things.values()) t._show(at);
    if (this.state !== 'open') return; const list = this.#mine?.next(at); if (list) this.#write({at: list}); if (!this.isHost) return;
    // The server takes 256 KB in one message and 200 messages a second: much data goes in parts, and what finds no place waits for a next update.
    this.#parts = Math.min(PARTS, this.#parts + (at - this.#sentAt) * .1); this.#sentAt = at; const all = [...this.#things], send = l => { this.#write({hat: l}); this.#parts = Math.max(0, this.#parts - 1); }; let things = [], size = 0, i = 0;
    for (; i < all.length; i++) { const [n, t] = all[(this.#turn + i) % all.length], l = size > LETTERS / 2 && this.#parts < 1 ? null : t._send?.next(at); if (size > LETTERS / 2 && this.#parts < 1) break; if (!l) continue; t.data = l.at(-1)[8] ?? null; const s = l.length > 1 || l[0].length > 8 ? JSON.stringify(l).length : 100; if (things.length && size + s > LETTERS) { send(things); things = []; size = 0; } things.push([n, l]); size += s; }
    if (all.length) this.#turn = (this.#turn + i) % all.length; if (things.length) send(things);
  }
  /** Leaves the room; the others see it at once. */
  close() { const ws = this.#ws; clearTimeout(this.#patience); this.#ws = null; clearTimeout(this.#again); clearInterval(this.#beat); this.state = 'closed'; this.#unanswered(); if (ws) { ws.onmessage = ws.onclose = null; ws.close(1000); } }
}

// save.js: made by the game's code, not by a saved game.
Room.prototype[Symbol.for('engine.part')] = true;
