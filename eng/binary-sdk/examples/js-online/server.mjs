// node server.mjs [port] [address]   (Node 22 or later, nothing to install). Only this computer can reach it; the address 0.0.0.0 opens it to the others.
// On the internet: put it behind something that speaks https (a page on https may only use wss:), and answer allow() with who may come in.
import http from 'node:http';
import {openRooms} from './rooms.mjs';
const [port = 8787, address = '127.0.0.1'] = process.argv.slice(2), server = http.createServer((q, r) => { r.writeHead(200, {'content-type': 'text/plain'}); r.end('rooms'); });
openRooms(server, {most: 16}); server.on('error', e => { console.error(e.code === 'EADDRINUSE' ? `port ${port} is in use: node server.mjs <another port>` : e.message); process.exit(1); }); server.listen(Number(port), address, () => console.log(`rooms on ws://${address === '127.0.0.1' ? 'localhost' : address}:${port}`));
