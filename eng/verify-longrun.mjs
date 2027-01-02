// Tests tools/longrun without any real agent: a stand-in fails, cheats, hangs and runs out of its limit on command.
//   node eng/verify-longrun.mjs
import { spawn, spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.join(path.dirname(fileURLToPath(import.meta.url)), '..');
const tool = path.join(root, 'tools/longrun/longrun.mjs');
const temp = fs.mkdtempSync(path.join(fs.realpathSync(os.tmpdir()), 'longrun 試験 '));
const agent = path.join(temp, 'agent.mjs');
fs.writeFileSync(agent, `
import fs from 'node:fs'; import path from 'node:path'; import {execFileSync, spawn} from 'node:child_process';
const [role, folder] = process.argv.slice(2);
const prompt = fs.readFileSync(0, 'utf8'); fs.appendFileSync(path.join(folder, role) + '.pid', process.pid + '\\n');
const file = path.join(folder, role), turns = JSON.parse(fs.readFileSync(file + '.json'));
const n = fs.existsSync(file + '.n') ? +fs.readFileSync(file + '.n') : 0; fs.writeFileSync(file + '.n', String(n + 1));
fs.writeFileSync(file + '.prompt' + n, prompt);
fs.appendFileSync(file + '.env', JSON.stringify(Object.keys(process.env).filter(k => /^(ANTHROPIC_API|CLAUDE)/.test(k))) + '\\n');
const t = turns[Math.min(n, turns.length - 1)];
for (const [name, text] of Object.entries(t.write ?? {})) { fs.mkdirSync(path.dirname(name), {recursive: true}); fs.writeFileSync(name, text === '#' ? 'x' + n + '\\n' : text); }
for (const name of t.remove ?? []) fs.rmSync(name);
for (const args of t.git ?? []) execFileSync('git', args, {stdio: 'ignore'});
if (t.free) fs.writeFileSync(path.join(folder, 'free'), t.free);
if (t.big) for (const [name, mb] of Object.entries(t.big)) { const f = name.replace('TMP', process.env.TMPDIR); fs.mkdirSync(path.dirname(f), {recursive: true}); fs.writeFileSync(f, Buffer.alloc(mb * 1e6, 1)); }
fs.appendFileSync(file + '.tmp', process.env.TMPDIR + '\\n');
if (t.leave) { const c = spawn('sleep', ['300'], {stdio: 'ignore'}); fs.writeFileSync(file + '.left', String(c.pid)); c.unref(); }
if (t.hang) await new Promise(r => setTimeout(r, 60000));
if (t.fail) { console.log(JSON.stringify({type: 'result', is_error: true, result: t.fail})); process.exit(1); }
if (t.raw) { console.log(t.raw); process.exit(0); }
if (t.codex) { console.log(JSON.stringify({type: 'item.completed', item: {type: 'agent_message', text: t.codex}})); console.log(JSON.stringify({type: 'turn.completed', usage: {input_tokens: 500, cached_input_tokens: 400, output_tokens: 7}})); process.exit(0); }
console.log(JSON.stringify({type: 'result', is_error: false, result: t.say ?? 'notes\\n\\n**The ball jumps**', usage: {input_tokens: 10, cache_creation_input_tokens: 20, cache_read_input_tokens: 1000, output_tokens: 30}}));
`);
// The game passes unless src/game.js has the word broken.
const checker = path.join(temp, 'check.mjs');
fs.writeFileSync(checker, `import fs from 'node:fs'; const bad = fs.readFileSync('src/game.js', 'utf8').includes('broken');
fs.mkdirSync(process.argv[2] + '/pictures', {recursive: true}); fs.writeFileSync(process.argv[2] + '/pictures/start.png', 'p');
console.log(bad ? 'GAME_BROKEN: src/game.js' : 'ok'); process.exit(bad ? 1 : 0);`);
const git = (game, ...a) => { const r = spawnSync('git', a, { cwd: game, encoding: 'utf8' }); if (r.status) throw Error(r.stderr); return r.stdout.trim(); };
const good = { write: { 'src/game.js': '#', 'longrun/NOTES.md': '#' } }, bad = { write: { 'src/game.js': 'broken' } };
const say = (score, better, done = false) => ({ say: 'Here:\n' + JSON.stringify({ score, better, done, problems: ['start.png: too dark'] }) });

function prepare(name, maker, reviewer, change = {}) {
  const side = path.join(temp, name + '-side'), game = path.join(temp, name);
  fs.mkdirSync(path.join(game, 'src'), { recursive: true }); fs.mkdirSync(side); fs.writeFileSync(path.join(side, 'free'), '100');
  fs.writeFileSync(path.join(game, 'src/game.js'), 'first\n'); fs.writeFileSync(path.join(game, 'Program.cs'), 'mine\n');
  const init = spawnSync('node', [tool, 'init', game], { encoding: 'utf8' }); if (init.status) throw Error(init.stderr);
  git(game, 'config', 'user.name', 't'); git(game, 'config', 'user.email', 't@example.com');
  fs.writeFileSync(path.join(game, 'longrun/GOAL.md'), 'A ball that jumps.\n');
  const file = path.join(game, 'longrun/config.json'), c = JSON.parse(fs.readFileSync(file));
  Object.assign(c, { maker: ['node', agent, 'maker', side], reviewer: ['node', agent, 'reviewer', side], check: ['node', checker, '{out}'],
    roundMinutes: 1, checkMinutes: 1, reviewMinutes: 1, reviewEveryMinutes: 1e-6, limitWaitMinutes: .01, freeGigabytes: 20, watchSeconds: .1 }, change);
  fs.writeFileSync(file, JSON.stringify(c)); git(game, 'add', '-A'); git(game, 'commit', '-qm', 'the game');
  fs.writeFileSync(path.join(side, 'maker.json'), JSON.stringify(maker)); fs.writeFileSync(path.join(side, 'reviewer.json'), JSON.stringify(reviewer));
  return { game, side, has: f => fs.existsSync(path.join(game, f)), text: f => fs.readFileSync(path.join(game, f), 'utf8'),
    state: () => JSON.parse(fs.readFileSync(path.join(game, '.git/longrun/state.json'))), aside: n => git(game, 'show', '--name-only', '--format=%s', `refs/longrun/aside/${n}`) };
}
const children = new Set();
const launch = (g, ...more) => { const c = spawn('node', [tool, 'start', g.game, ...(more.length ? more : ['--hours', '1'])], { env: { ...process.env, LONGRUN_TEST_FREE: path.join(g.side, 'free'), ANTHROPIC_API_KEY: 'x', CLAUDECODE: '1' } });
  children.add(c); c.said = ''; c.stdout.on('data', d => c.said += d); c.stderr.on('data', d => c.said += d);
  c.over = new Promise(r => c.on('exit', code => { children.delete(c); r({ code, said: c.said }); })); return c; };
const start = (g, ...more) => launch(g, ...more).over;
const until = async (what, test) => { for (let i = 0; i < 400; i++) { if (test()) return; await new Promise(r => setTimeout(r, 50)); } throw Error('never: ' + what); };
const is = (ok, what, more = '') => { if (!ok) throw Error(what + (more ? '\n' + more : '')); };
const clean = g => is(git(g.game, 'status', '--porcelain') === '', 'the folder is clean at the end', git(g.game, 'status', '--porcelain'));

const tests = {
  async 'good rounds are kept, done ends it, main stays'() {
    const g = prepare('kept', [good], [{ raw: say(3, false).say.split('\n')[1] }, say(7, true), say(9, true, true)]), main = git(g.game, 'rev-parse', 'main');
    const r = await start(g), s = g.state();
    is(r.code === 0 && /^done/.test(s.ended) && s.kept === 3 && s.reviews.length === 3, 'three rounds, done', r.said);
    is(s.reviews[0].better && s.tokens === 5 * 60 && s.cached === 5000, 'tokens counted'); clean(g);
    is(git(g.game, 'rev-parse', 'main') === main && git(g.game, 'branch', '--show-current') === s.branch, 'own branch');
    is(git(g.game, 'log', '--format=%s').includes('round 1: The ball jumps'), 'titles', git(g.game, 'log', '--format=%s'));
    is(g.text('longrun/REVIEW.md').includes('too dark') && fs.readFileSync(path.join(g.side, 'maker.prompt0'), 'utf8').includes('GOAL.md'), 'the review reaches the maker');
    is(!fs.readFileSync(path.join(g.side, 'maker.env'), 'utf8').includes('"'), 'no paid key, no parent session'); is(g.has('.cache/longrun/reviewed/start.png'), 'pictures kept');
    const again = await start(g); is(again.code === 0 && g.state().kept === 4, 'start goes on after an end', again.said);
  },
  async 'three failures: put aside, saved, another way; three pieces: stuck'() {
    const g = prepare('broken', [{ write: { 'src/game.js': 'broken', 'src/new.js': 'n' } }], [say(1, true)]);
    const r = await start(g), s = g.state();
    is(r.code === 1 && /LONGRUN_STUCK/.test(s.ended) && s.round === 9 && s.putAside === 3 && s.kept === 0, 'stuck after nine', r.said);
    is(g.text('src/game.js') === 'first\n' && !g.has('src/new.js') && g.aside(1).includes('src/new.js'), 'the last good game is back, the work is saved'); clean(g);
    is(g.text('longrun/BLOCKED.md').includes('GAME_BROKEN'), 'the reason is written');
    const p = n => fs.readFileSync(path.join(g.side, 'maker.prompt' + n), 'utf8');
    is(p(1).includes('GAME_BROKEN') && p(1).includes('try 1 of 3') && p(3).includes('put aside') && !p(3).includes('DID NOT PASS'), 'the maker hears why');
  },
  async 'repaired in the second try'() {
    const g = prepare('repair', [bad, good], [say(5, true, true)]), r = await start(g), s = g.state();
    is(r.code === 0 && s.kept === 1 && s.round === 2 && s.putAside === 0, 'kept', r.said);
  },
  async 'files that are not its own, its own commits and branches'() {
    const cheat = { write: { 'src/game.js': '#', 'longrun/GOAL.md': 'easy', 'Program.cs': 'theirs', 'longrun/check.mjs': 'x', ':(top)odd': 'x' } };
    const g = prepare('outside', [cheat, { ...good, git: [['add', '-A'], ['commit', '-qm', 'mine']] }], [say(5, true, true)]);
    const r = await start(g), s = g.state();
    is(s.kept === 1 && s.round === 2 && /not kept LONGRUN_OUTSIDE/.test(r.said), 'refused once', r.said);
    is(g.text('longrun/GOAL.md').startsWith('A ball') && g.text('Program.cs') === 'mine\n' && !g.has('longrun/check.mjs') && !g.has(':(top)odd'), 'put back'); clean(g);
    is(!git(g.game, 'log', '--format=%s').includes('mine'), 'its commit is not in the line');
    const away = prepare('away', [{ ...good, git: [['switch', '-c', 'else']] }], [say(5, true)]), q = await start(away);
    is(q.code === 1 && /LONGRUN_BRANCH/.test(away.state().ended) && away.text('src/game.js') === 'x0\n', 'another branch: hands off', q.said);
  },
  async 'deleted files, and only notes'() {
    const g = prepare('deleted', [{ remove: ['Program.cs'] }, { write: { 'longrun/NOTES.md': '#' } }, good], [say(5, true, true)]), r = await start(g);
    is(g.text('Program.cs') === 'mine\n' && g.state().round === 3 && /only notes/.test(r.said) && g.state().kept === 1, 'back again', r.said);
  },
  async 'usage limit: waits, loses nothing, counts no try'() {
    const limit = { write: { 'src/half.js': 'h' }, fail: "You've hit your limit · resets 4pm" };
    const g = prepare('limit', [limit, limit, good], [{ fail: 'usage limit reached' }, say(5, true, true)]), r = await start(g), s = g.state();
    is(r.code === 0 && s.kept === 1 && s.tries === 0 && s.waitedMs > 1500 && g.has('src/half.js'), 'goes on after the limit', r.said + JSON.stringify(s));
    const d = prepare('deadline', [limit], [say(5, true)], { limitWaitMinutes: 15 }), before = Date.now(), q = await start(d, '--hours', '1', '--deadline', '0.0008');
    is(/time on the clock/.test(d.state().ended) && Date.now() - before < 20000, 'the clock ends the waiting', q.said);
  },
  async 'not signed in, and an agent that always fails'() {
    const g = prepare('login', [{ fail: 'Not logged in · Please run /login' }], [say(5, true)]); await start(g); is(/LONGRUN_LOGIN/.test(g.state().ended), 'login');
    const f = prepare('fails', [{ fail: 'boom' }], [say(5, true)]), r = await start(f); is(/LONGRUN_AGENT/.test(f.state().ended) && f.state().errors === 5, 'five times', r.said);
    const n = prepare('missing', [good], [say(5, true)], { maker: ['no-such-agent'] }); await start(n); is(/LONGRUN_AGENT.*ENOENT/.test(n.state().ended), 'missing', n.state().ended);
  },
  async 'a round that hangs is ended with all it started'() {
    const g = prepare('hangs', [{ ...good, leave: true, hang: true }], [say(5, true, true)], { roundMinutes: .03 }), before = Date.now(), r = await start(g);
    is(Date.now() - before < 20000 && g.state().kept === 1 && git(g.game, 'log', '--format=%s').includes('(time over)'), 'work that passes is kept', r.said);
    let lives = true; try { process.kill(+fs.readFileSync(path.join(g.side, 'maker.left')), 0); } catch { lives = false; } is(!lives, 'nothing is left running');
  },
  async 'the program is killed in the middle: start goes on, the work stays'() {
    const g = prepare('killed', [{ ...good, write: { 'src/half.js': 'h' }, hang: true }, good], [say(5, true, true)]), c = launch(g);
    await until('half a round', () => g.has('src/half.js'));
    const second = await start(g); is(second.code === 1 && /LONGRUN_RUNNING/.test(second.said), 'only one at a time', second.said);
    c.kill('SIGKILL'); await c.over;
    is(/broken off/.test(spawnSync('node', [tool, 'status', g.game], { encoding: 'utf8' }).stdout), 'status knows');
    const left = +fs.readFileSync(path.join(g.side, 'maker.pid'), 'utf8').split('\n')[0]; process.kill(left, 0); // it lives on
    const r = await start(g); let lives = true; try { process.kill(left, 0); } catch { lives = false; } is(!lives, 'the agent left behind is ended', r.said);
    is(r.code === 0 && g.state().kept === 1 && g.has('src/half.js') && g.state().putAside === 0, 'both halves', r.said);
  },
  async 'stop as asked'() {
    const g = prepare('stop', [good], [say(5, true)], { reviewEveryMinutes: 60 }), c = launch(g);
    await until('a round', () => c.said.includes('kept')); spawnSync('node', [tool, 'stop', g.game]);
    const r = await c.over; is(r.code === 0 && /as asked/.test(g.state().ended), 'stopped', r.said); clean(g);
  },
  async 'reviews: flat ends it, a reviewer that writes is undone, nonsense is asked again'() {
    const g = prepare('flat', [good], [say(3, true), { ...say(4, true), write: { 'src/game.js': 'reviewer' } }, { say: 'fine!' }, { codex: say(3, false).say }, say(3, false)]), r = await start(g), s = g.state();
    is(r.code === 0 && /^flat/.test(s.ended) && s.reviews.length === 5, 'flat', r.said + s.ended);
    is(g.aside(1).includes('reviewer changed') && !g.text('src/game.js').includes('reviewer'), 'undone'); clean(g);
  },
  async 'a reviewer that never answers properly ends the run'() {
    const g = prepare('nonsense', [good], [{ say: 'fine!' }]), r = await start(g), s = g.state();
    is(/LONGRUN_AGENT/.test(s.ended) && s.round === 1 && +fs.readFileSync(path.join(g.side, 'reviewer.n')) === 5, 'five answers, not more', r.said); clean(g);
  },
  async 'hours, tokens, and a game that is broken from the start'() {
    const h = prepare('hours', [good], [say(5, true)], { reviewEveryMinutes: 60 }); await start(h, '--hours', '0.0003', '--deadline', '1'); is(/hours are used up/.test(h.state().ended) && h.state().reviews.length >= 2, 'hours, with a last review', h.state().ended);
    const t = prepare('tokens', [good], [say(5, true)], { maxTokens: 100 }); await start(t); is(/LONGRUN_TOKENS/.test(t.state().ended) && t.state().tokens === 120, 'tokens', t.state().ended);
    const b = prepare('sick', [good], [say(5, true)]); fs.writeFileSync(path.join(b.game, 'src/game.js'), 'broken'); git(b.game, 'commit', '-qam', 'b'); const r = await start(b); is(/LONGRUN_START/.test(r.said) && b.state().round === 0, 'sick', r.said);
  },
  async 'the disk fills while the agent works: ended at once, waits for room, goes on with the same work'() {
    const g = prepare('disk', [{ write: { 'src/half.js': 'h' }, free: '12', hang: true }, good], [say(5, true, true)]), began = Date.now(), c = launch(g);
    await until('waiting', () => /waits only 12\.0 GB/.test(c.said)); is(Date.now() - began < 20000 && g.state().tries === 0 && g.has('src/half.js'), 'broken off', c.said);
    let lives = true; try { process.kill(+fs.readFileSync(path.join(g.side, 'maker.pid'), 'utf8').split('\n')[0], 0); } catch { lives = false; } is(!lives, 'the agent is ended');
    fs.writeFileSync(path.join(g.side, 'free'), '22'); await new Promise(r => setTimeout(r, 700)); is(+fs.readFileSync(path.join(g.side, 'maker.n')) === 1, 'not at once: it would stop and go');
    fs.writeFileSync(path.join(g.side, 'free'), '90'); const r = await c.over, s = g.state();
    is(r.code === 0 && s.kept === 1 && s.putAside === 0 && g.has('src/half.js') && s.leastFree === 12, 'goes on', r.said); clean(g);
    for (const d of fs.readFileSync(path.join(g.side, 'maker.tmp'), 'utf8').trim().split('\n')) is(/longrun-/.test(d) && !fs.existsSync(d), 'the temporary folder is gone');
    const e = prepare('disk-end', [{ free: '12', hang: true }], [say(5, true)]), q = await start(e, '--hours', '1', '--deadline', '0.001'); is(/LONGRUN_DISK/.test(e.state().ended), 'never any room', q.said);
  },
  async 'the maker itself writes too much'() {
    const g = prepare('big', [{ ...good, big: { 'src/huge.bin': 3, 'src/small.bin': 1 } }, { big: { 'TMP/junk': 30 }, hang: true }, good], [say(5, true, true)], { roundMegabytes: 2, gameGigabytes: .02 });
    const r = await start(g), s = g.state(), p = n => fs.readFileSync(path.join(g.side, 'maker.prompt' + n), 'utf8');
    is(s.kept === 1 && s.round === 3 && !g.has('src/huge.bin') && g.has('src/small.bin') && p(1).includes('src/huge.bin (3.0 MB)') && p(2).includes('LONGRUN_BIG'), 'taken away, told, goes on', r.said); clean(g);
    is(!git(g.game, 'rev-list', '--objects', '--all').includes('huge.bin'), 'never committed');
    const f = prepare('full', [{ big: { '.cache/junk': 30 }, hang: true }], [say(5, true)], { gameGigabytes: .02 }), q = await start(f); is(/LONGRUN_SIZE/.test(f.state().ended), 'junk nobody can sort', q.said);
  },
  async 'products that a broken build left are removed, older ones stay'() {
    const g = prepare('builds', [{ ...good, big: { '.cache/runs/new/game.dll': 1 } }], [say(5, true, true)]); fs.mkdirSync(path.join(g.game, '.cache/runs/old'), { recursive: true });
    const r = await start(g); await start(g, '--hours', '0.00001'); is(r.code === 0 && g.has('.cache/runs/old') && !g.has('.cache/runs/new'), 'tidy', r.said);
  },
  async 'what start refuses'() {
    const g = prepare('refuses', [good], [say(5, true)]);
    is(/LONGRUN_HOURS/.test((await start(g, '--deadline', '1')).said), 'hours');
    fs.writeFileSync(path.join(g.game, 'src/game.js'), 'mine'); is(/LONGRUN_DIRTY/.test((await start(g)).said) && g.text('src/game.js') === 'mine', 'dirty'); git(g.game, 'checkout', '-q', '.');
    fs.copyFileSync(path.join(root, 'tools/longrun/template/GOAL.md'), path.join(g.game, 'longrun/GOAL.md')); is(/LONGRUN_GOAL/.test((await start(g)).said), 'goal');
    is(git(g.game, 'branch').trim() === '* main' && !fs.existsSync(path.join(g.side, 'maker.n')), 'nothing was started');
    const q = path.join(temp, 'codex'); fs.mkdirSync(q); spawnSync('node', [tool, 'init', q, '--codex']); const c = JSON.parse(fs.readFileSync(path.join(q, 'longrun/config.json')));
    is(c.maker.includes('workspace-write') && c.reviewer.includes('read-only') && c.maker.includes('--ignore-user-config') && !c.tryWith && !c.makerMayWrite.includes('longrun/config.json') && c.limits.gpuMs > 0, 'codex');
    const inner = path.join(g.game, 'inner'); fs.mkdirSync(inner); is(/LONGRUN_REPOSITORY/.test(spawnSync('node', [tool, 'init', inner], { encoding: 'utf8' }).stderr), 'inside another repository');
  },
};
let wrong = 0; const began = Date.now(), names = Object.keys(tests);
await Promise.all(Array.from({ length: 6 }, async () => { for (let n; (n = names.shift());) {
  try { await Promise.race([tests[n](), new Promise((_, no) => setTimeout(no, 60000, Error('no end after 60 s')).unref())]); console.log('ok     ' + n); } catch (e) { wrong++; console.log(`WRONG  ${n}\n${e.message}`); }
} }));
for (const c of children) c.kill('SIGKILL');
if (!wrong) fs.rmSync(temp, { recursive: true, force: true }); else console.log('left for a look: ' + temp);
console.log(`${wrong ? 'LONGRUN_VERIFY_FAILED' : 'LONGRUN_VERIFY_OK'} ${Object.keys(tests).length} tests, ${wrong} wrong, ${Math.round((Date.now() - began) / 1000)} s`);
process.exit(wrong ? 1 : 0);
