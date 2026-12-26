// The server of the arena: node server.mjs [port] [address]     (Node 22 or later, after npm install)
// It moves everybody from their inputs and judges every shot by what the shooter saw, so nobody can claim a place or a hit.
import http from 'node:http';
import {Room, Server} from '@colyseus/core';
import {WebSocketTransport} from '@colyseus/ws-transport';
import {Input, LIFE, Player, State, SIZE, meets, move, reach} from './src/arena.js';

class Arena extends Room {
  maxClients = 8;
  patchRate = 1000 / 30;
  state = new State();
  inputs = this.defineInput(Input, {bufferMaxSize: 64});
  rewind = this.allowRewindState({maxRewindMs: 600});
  next = new Map(); // when each player may shoot again

  onCreate() {
    this.rewind.attachAll(this.state.players, {fields: ['x', 'z']});
    this.setFixedTimestep(time => this.step(time), 60);
  }

  onJoin(client) {
    const p = new Player();
    this.place(p); p.score = 0;
    this.state.players.set(client.sessionId, p);
  }

  async onDrop(client) { try { await this.allowReconnection(client, 15); } catch { /* did not come back: onLeave */ } }

  onLeave(client) { this.state.players.delete(client.sessionId); this.next.delete(client.sessionId); }

  place(p) {
    const corner = Math.floor(Math.random() * 4), at = SIZE - 2;
    Object.assign(p, {x: corner & 1 ? at : -at, z: corner & 2 ? at : -at, vx: 0, vz: 0, aim: 0, life: LIFE});
  }

  step(time) {
    for (const [id, p] of this.state.players) for (const input of this.inputs.get(id)) {
      move(p, input, time.dt);
      p.aim = input.aim;
      if (input.fire) this.shoot(id, p, input.aim);
    }
  }

  shoot(id, p, aim) {
    const now = Date.now();
    if (now < (this.next.get(id) ?? 0)) return;
    this.next.set(id, now + 180);
    const seen = this.rewind.lastSeenBy(id); // the others as this player's screen showed them
    let far = reach(p.x, p.z, aim), hit = null;
    for (const [other, q] of this.state.players) if (other !== id) {
      const d = meets(p.x, p.z, aim, seen.value(q, 'x'), seen.value(q, 'z'));
      if (d < far) { far = d; hit = q; }
    }
    if (hit && --hit.life <= 0) { p.score++; this.place(hit); }
    this.broadcast('shot', {id, aim, far, hit: !!hit});
  }
}

const [port = 2567, address = '127.0.0.1'] = process.argv.slice(2);
const server = new Server({greet: false, transport: new WebSocketTransport({server: http.createServer()})});
server.define('arena', Arena);
await server.listen(+port, address);
console.log(`ARENA ws://${address}:${port}`);
