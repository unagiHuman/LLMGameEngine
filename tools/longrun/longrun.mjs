#!/usr/bin/env node
// Lets an agent work on one game for hours without anybody watching. This program, not the agent, decides what is kept:
// it starts one short round after another, checks the game itself, commits what passes and puts aside what does not.
//   node longrun.mjs init <game> [--codex]  writes longrun/ (GOAL.md is yours to fill in); --codex: for Codex instead of Claude Code
//   node longrun.mjs plan <game>            shows the commands and the prompts, starts nothing
//   node longrun.mjs start <game> --hours 3 [--deadline 12]
//   node longrun.mjs status|stop <game>     stop: after the round that runs now; start again goes on from there
import { spawn, spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const [verb, folder, ...rest] = process.argv.slice(2);
const minute = 60000;
const stopWith = (code, text) => { console.error(`${code}: ${text}`); process.exit(1); };
if (!['init', 'plan', 'start', 'status', 'stop'].includes(verb) || !folder) {
  console.log('node longrun.mjs init|plan|start|status|stop <game> [--hours N] [--deadline N]'); process.exit(verb ? 1 : 0);
}
if (!fs.existsSync(folder)) stopWith('LONGRUN_GAME', `${folder} does not exist`);
const game = fs.realpathSync(folder);
const at = (...names) => path.join(game, ...names);
const option = name => {
  const i = rest.indexOf('--' + name); if (i < 0) return undefined;
  const n = Number(rest[i + 1]); if (!(n > 0)) stopWith('LONGRUN_OPTION', `--${name} needs a number above 0`);
  return n;
};
function git(...args) {
  const r = spawnSync('git', ['--literal-pathspecs', '-c', 'core.hooksPath=/dev/null', ...args], { cwd: game, encoding: 'utf8', maxBuffer: 1 << 28 });
  if (r.status !== 0) throw Error(`git ${args[0]}: ${(r.stderr || r.error?.message || '').trim()}`);
  return r.stdout.trimEnd();
}
const gitTry = (...args) => { try { return git(...args); } catch { return null; } };
const write = (file, text) => { // whole or not at all: the PC may go off in the middle
  fs.mkdirSync(path.dirname(file), { recursive: true });
  fs.writeFileSync(file + '.new', text); fs.renameSync(file + '.new', file);
};
const read = file => { try { return fs.readFileSync(file, 'utf8'); } catch { return ''; } };

// ---------------------------------------------------------------- init
if (verb === 'init') {
  if (fs.existsSync(at('longrun'))) stopWith('LONGRUN_INIT', 'longrun/ is there already');
  const top = gitTry('rev-parse', '--show-toplevel');
  if (top !== null && fs.realpathSync(top) !== game) stopWith('LONGRUN_REPOSITORY', `the game lies inside another repository (${top}). Give it a folder of its own`);
  if (top === null) git('init', '-q', '-b', 'main');
  fs.cpSync(path.join(here, 'template'), at('longrun'), { recursive: true });
  if (rest.includes('--codex')) {
    const file = at('longrun', 'config.json'), c = JSON.parse(read(file));
    // None of the person's own settings: no connectors, no control of the desktop. The sandbox has no GPU, so the maker cannot
    // run the check itself: shorter rounds, and it sees its work in the pictures of the round before.
    const codex = (sandbox, effort) => ['{codex}', 'exec', '--json', '--ephemeral', '--ignore-user-config', '--no-subagents', '--web-search', 'disabled',
      '--sandbox', sandbox, '--model', 'gpt-6.3-astra', '--effort', effort, '-'];
    c.maker = codex('workspace-write', 'high'); c.reviewer = codex('read-only', 'high'); c.roundMinutes = 20; delete c.tryWith;
    fs.writeFileSync(file, JSON.stringify(c, null, 2) + '\n');
  }
  const ignored = read(at('.gitignore')).split(/\r?\n/);
  const missing = ['.cache/', 'bin/', 'obj/', 'deliverables/'].filter(x => !ignored.includes(x));
  if (missing.length) fs.appendFileSync(at('.gitignore'), (ignored.at(-1) ? '\n' : '') + missing.join('\n') + '\n');
  console.log(`Now: fill in longrun/GOAL.md, look through longrun/config.json, commit, then: node longrun.mjs plan ${folder}`);
  process.exit(0);
}

// ---------------------------------------------------------------- what the run is made of
const gitDir = gitTry('rev-parse', '--absolute-git-dir');
const top = gitTry('rev-parse', '--show-toplevel');
if (!gitDir || fs.realpathSync(top) !== game) stopWith('LONGRUN_REPOSITORY', 'the game needs a git repository of its own: longrun init');
const own = path.join(gitDir, 'longrun');      // out of the tree the agent works in
const out = at('.cache', 'longrun');           // logs and pictures; the reviewer reads them
const files = { state: path.join(own, 'state.json'), lock: path.join(own, 'lock'), stop: path.join(own, 'stop') };
const alive = pid => { try { process.kill(pid, 0); return true; } catch (e) { return e.code === 'EPERM'; } };
const holder = () => { const pid = Number(read(files.lock)); return pid && alive(pid) ? pid : 0; };

if (verb === 'stop') {
  if (!holder()) { console.log('nothing runs'); process.exit(0); }
  write(files.stop, ''); console.log('stops after the round that runs now'); process.exit(0);
}
// Room on the disk, in GB. A test puts its own number into a file.
const free = () => { if (process.env.LONGRUN_TEST_FREE) return Number(read(process.env.LONGRUN_TEST_FREE)); const d = fs.statfsSync(game); return d.bavail * d.bsize / 1e9; };
const loadState = () => { const t = read(files.state); return t ? JSON.parse(t) : null; };
if (verb === 'status') {
  const s = loadState(); if (!s) { console.log('not started'); process.exit(0); }
  console.log(`${holder() ? 'runs: ' + s.doing : 'stands still: ' + (s.ended ?? 'broken off, start goes on')}\n\n${report(s)}`); process.exit(0);
}

let config;
try { config = JSON.parse(read(at('longrun', 'config.json'))); } catch (e) { stopWith('LONGRUN_CONFIG', `longrun/config.json: ${e.message}`); }
const list = (v, name) => Array.isArray(v) && v.length && v.every(x => typeof x === 'string') ? v : stopWith('LONGRUN_CONFIG', `${name} has to be a list of texts`);
const number = (v, name) => v > 0 ? v : stopWith('LONGRUN_CONFIG', `${name} has to be above 0`);
list(config.maker, 'maker'); list(config.reviewer, 'reviewer'); list(config.check, 'check'); list(config.makerMayWrite, 'makerMayWrite');
for (const name of ['roundMinutes', 'checkMinutes', 'reviewMinutes', 'reviewEveryMinutes', 'triesPerTask', 'stopAfterFlatReviews', 'freeGigabytes', 'gameGigabytes', 'roundMegabytes', 'limitWaitMinutes']) number(config[name], name);
// The ChatGPT app for the Mac brings its own codex along.
const inApp = '/Applications/ChatGPT.app/Contents/Resources/codex-cli/CodexCLI.app/Contents/MacOS/codex';
const onPath = name => (process.env.PATH ?? '').split(path.delimiter).some(d => d && fs.existsSync(path.join(d, name)));
const codex = !onPath('codex') && fs.existsSync(inApp) ? inApp : 'codex';
config.watchSeconds ??= 5;
const fill = words => words.map(w => w.replaceAll('{codex}', codex).replaceAll('{tools}', here).replaceAll('{game}', game).replaceAll('{out}', path.join(out, 'check')));
const mayWrite = name => config.makerMayWrite.some(p => p.endsWith('/') ? name.startsWith(p) : name === p);

const gameSize = () => new Promise(done => { // GB: the folder of the game with its .git and .cache, and the temporary folder of the round
  if (process.platform === 'win32') return done(0);
  const du = spawn('du', ['-sk', game, ...(state.temp ? [state.temp] : [])], { stdio: ['ignore', 'pipe', 'ignore'] }); let t = '';
  du.stdout.on('data', d => { t += d; }); du.on('error', () => done(0)); du.on('close', () => done(t.split('\n').reduce((s, l) => s + (parseInt(l) || 0), 0) * 1024 / 1e9));
});

const goal = () => read(at('longrun', 'GOAL.md')).trim();
function makerPrompt(s) {
  const last = s.trouble ? `\nYOUR LAST ROUND DID NOT PASS (try ${s.tries} of ${config.triesPerTask}). Your changes are still in the folder. Repair this first:\n${s.trouble}\n` : '';
  const aside = s.aside ? `\nThe work before this round was put aside because it failed ${config.triesPerTask} times (longrun/BLOCKED.md). Do not do the same again: take another way or another task.\n` : '';
  return `You are building the game in this folder, one round of many. You remember nothing of earlier rounds: the files tell you everything.
${last}${aside}
Read first: AGENTS.md of the game if there is one (its rules hold: TypeScript and three.js, fast from the start, C# only as the last resort), longrun/GOAL.md (what the person wants; it decides), longrun/REVIEW.md (what the reviewer found in the pictures and plays; the worst comes first),
longrun/BLOCKED.md, longrun/TASKS.md, longrun/NOTES.md, and the README.md of the game for the engine's own help.

Then do ONE task that brings the game closest to the goal, small enough for ${Math.floor(config.roundMinutes * .7)} minutes. Finish it: a small thing that works beats a large one half done.
- You may write only: ${config.makerMayWrite.join(', ')}. Everything else is put back and the round fails.
- longrun/scenes.json names what the check plays and photographs. Add a scene when there is something new to see. Keep one scene that plays the whole game to its end.
- The disk is shared: at most ${config.roundMegabytes} MB of new or changed files in one round, no copies of the game, temporary files only in $TMPDIR (emptied after the round).
- After you stop, a program checks the game and keeps your work only if it passes. Do not commit. Nobody answers questions: decide yourself and note the decision.
${config.tryWith ? `- To see your work before you stop: ${fill([config.tryWith])[0]}\n` : ''}- Latest pictures of the game: .cache/longrun/pictures. Look at them. What the last check said, with the times for a frame: .cache/longrun/check.log.
- Say what you did not verify. Never make a check easier to pass it.

Last: bring longrun/TASKS.md up to date (open tasks, most valuable first) and keep longrun/NOTES.md short (under 150 lines: decisions, traps, what the next round has to know).
End with one line: what the player gets from this round.`;
}
function reviewerPrompt(s) {
  const moved = s.reviewed ? gitTry('diff', '--stat', s.reviewed, s.good, '--', 'longrun/scenes.json', 'longrun/play') : '';
  return `You judge a game that another agent is building. You did not build it and you owe it nothing. Do not change any file.

What the person asked for:
----
${goal()}
----
Look at every picture in .cache/longrun/pictures (now; a folder <name>-film holds twelve moments of a movement, in order) and, for the same names, .cache/longrun/reviewed (at the last review${s.reviewed ? '' : '; none yet'}). Read .cache/longrun/check.log and the code in src/ where a picture leaves a question.
${moved ? `The maker changed what is played and photographed since then. Say so if the checks became easier:\n${moved}\n` : ''}
Judge what a player sees and can do, not effort or plans. What you could not see or verify counts as missing. 10 is a game you would show to strangers; most first versions are 2 to 4.
"better" is true only if a player would notice the improvement since the last review${s.reviewed ? '' : ' (true this time)'}. "done" is true only if every condition of the goal is met and you saw the proof.

Answer with JSON only:
{"score": 0-10, "better": true|false, "done": true|false, "problems": ["worst first, each with the picture or file it is seen in and what would be right", "..."]}`;
}

if (verb === 'plan') {
  const s = loadState() ?? { tries: 0 };
  console.log(`maker     ${fill(config.maker).join(' ')}\nreviewer  ${fill(config.reviewer).join(' ')}\ncheck     ${fill(config.check).join(' ')}\n\n--- to the maker\n${makerPrompt(s)}\n\n--- to the reviewer\n${reviewerPrompt(s)}`);
  process.exit(0);
}

// ---------------------------------------------------------------- start
const hours = option('hours') ?? stopWith('LONGRUN_HOURS', 'say how long: start <game> --hours 3');
const deadline = Date.now() + (option('deadline') ?? hours * 2) * 60 * minute;  // on the clock, with the time spent waiting for a usage limit
if (!goal() || goal().includes('<!-- fill in -->')) stopWith('LONGRUN_GOAL', 'longrun/GOAL.md is not filled in');

fs.mkdirSync(own, { recursive: true });
if (holder()) stopWith('LONGRUN_RUNNING', `process ${holder()} works on this game already`);
fs.rmSync(files.lock, { force: true });
try { fs.writeFileSync(files.lock, String(process.pid), { flag: 'wx' }); } catch { stopWith('LONGRUN_RUNNING', 'another start was faster'); }
fs.rmSync(files.stop, { force: true });
process.on('exit', () => { if (read(files.lock) === String(process.pid)) fs.rmSync(files.lock, { force: true }); });

let state = loadState();
if (!state) {
  if (git('status', '--porcelain')) stopWith('LONGRUN_DIRTY', 'commit your own changes first, so that they cannot be mixed up with those of the run');
  if (!gitTry('rev-parse', 'HEAD')) stopWith('LONGRUN_DIRTY', 'commit the game first');
  const stamp = new Date().toISOString().replace(/\D/g, '').slice(0, 12);
  const branch = `longrun/${stamp}`;
  git('switch', '-q', '-c', branch);
  state = { branch, good: git('rev-parse', 'HEAD'), first: git('rev-parse', 'HEAD'), round: 0, kept: 0, putAside: 0, tries: 0, workedMs: 0, waitedMs: 0, sinceReviewMs: 0, tokens: 0, cached: 0, reviews: [], flat: 0, errors: 0 };
}
delete state.ended;
const save = doing => { if (doing) state.doing = doing; write(files.state, JSON.stringify(state, null, 1)); };
const note = (kind, data = {}) => {
  fs.mkdirSync(out, { recursive: true });
  fs.appendFileSync(path.join(out, 'log.jsonl'), JSON.stringify({ time: new Date().toISOString(), round: state.round, kind, ...data }) + '\n');
  console.log(`${new Date().toTimeString().slice(0, 5)} [${state.round}] ${kind} ${data.text ?? ''}`.trimEnd());
};
if (process.platform === 'darwin') spawn('caffeinate', ['-i', '-w', String(process.pid)], { stdio: 'ignore' }).on('error', () => {}).unref();

// Everything the agents and checks put into the temporary folder goes with the round.
const emptyTemp = () => { if (state.temp && path.basename(state.temp).startsWith('longrun-')) fs.rmSync(state.temp, { recursive: true, force: true }); delete state.temp; };

let running = null;
const killGroup = (child, signal) => { try { process.kill(process.platform === 'win32' ? child.pid : -child.pid, signal); } catch {} };
for (const signal of ['SIGINT', 'SIGTERM', 'SIGHUP']) process.on(signal, () => {
  if (running) killGroup(running, 'SIGKILL');
  emptyTemp();
  state.ended = `stopped by ${signal}; start goes on`; save(); process.exit(130);
});
// Killed hard, this program leaves its agent behind, and two would write at once. The time it began tells it from a stranger with the same number.
const born = pid => process.platform === 'win32' ? '' : spawnSync('ps', ['-o', 'lstart=', '-p', String(pid)], { encoding: 'utf8', env: { ...process.env, LC_ALL: 'C' } }).stdout.trim();
if (state.child?.born && born(state.child.pid) === state.child.born) {
  try { process.kill(-state.child.pid, 'SIGKILL'); } catch {}
  note('ended', { text: 'the agent an earlier start had left behind' });
}
delete state.child;
emptyTemp();
// The agents use the sign-in of the person. A key in the environment would be billed for every token instead.
const env = { ...process.env, LONGRUN: '1' };
delete env.LONGRUN_TEST_FREE;
if (!config.useApiKeys) for (const name of ['ANTHROPIC_API_KEY', 'ANTHROPIC_AUTH_TOKEN', 'OPENAI_API_KEY', 'CODEX_API_KEY']) delete env[name];
for (const name of Object.keys(env)) if (/^CLAUDE(?!_CONFIG_DIR$|_CODE_OAUTH_TOKEN$|_CODE_USE_)/.test(name)) delete env[name]; // started from inside an agent: not its child

function run(words, minutes, input, log) {
  return new Promise(done => {
    const [file, ...args] = fill(words);
    const started = Date.now();
    if (!state.temp || !fs.existsSync(state.temp)) state.temp = fs.mkdtempSync(path.join(fs.realpathSync(process.platform === 'win32' ? os.tmpdir() : '/tmp'), 'longrun-')); // short: sockets in it may have 104 letters;
    env.TMPDIR = env.TMP = env.TEMP = state.temp;
    const child = running = spawn(file, args, { cwd: game, env, detached: process.platform !== 'win32', stdio: ['pipe', 'pipe', 'pipe'] });
    if (child.pid) { state.child = { pid: child.pid, born: born(child.pid) }; save(); }
    let text = '', errors = '', late = false, end = null;
    const keep = (a, b) => (a + b).slice(-(8 << 20));
    // A full disk would stop every program on this PC: look while it works, not only between the rounds.
    let full = '', looks = 0, sizing = false;
    const watch = setInterval(async () => {
      if (running !== child) return;
      const room = free(); state.leastFree = Math.min(state.leastFree ?? room, room);
      if (room < config.freeGigabytes) full ||= 'disk';
      else if (looks++ % 6 === 0 && !sizing) { sizing = true; if (await gameSize() > config.gameGigabytes) full ||= 'game'; sizing = false; }
      if (full && running === child) { killGroup(child, 'SIGKILL'); clearInterval(watch); }
    }, config.watchSeconds * 1000);
    child.stdout.setEncoding('utf8').on('data', d => { text = keep(text, d); });
    child.stderr.setEncoding('utf8').on('data', d => { errors = keep(errors, d); });
    child.stdin.on('error', () => {}).end(input ?? '');
    const timer = setTimeout(() => { late = true; killGroup(child, 'SIGTERM'); end = setTimeout(() => killGroup(child, 'SIGKILL'), 10000); }, minutes * minute);
    const finish = (code, problem) => {
      if (!running) return; running = null; delete state.child;
      clearTimeout(timer); clearTimeout(end); clearInterval(watch); killGroup(child, 'SIGKILL'); // a window or server it left behind
      if (problem) errors += problem;
      fs.mkdirSync(out, { recursive: true });
      fs.writeFileSync(path.join(out, log), `${text.slice(-400000)}\n--- stderr\n${errors.slice(-100000)}`);
      done({ code, text, errors, late, full, ms: Date.now() - started });
    };
    child.on('error', e => finish(-1, `${file}: ${e.message}`));
    child.on('exit', code => setTimeout(() => finish(code ?? -1), 200)); // the pipes may stay open in something it left behind
  });
}

// What an agent said, from `claude -p --output-format json`, `codex exec --json` or plain text.
function answer(r) {
  const events = [];
  for (const line of [r.text.trim(), ...r.text.split('\n')]) { try { const e = JSON.parse(line); if (e && typeof e === 'object') events.push(e); } catch {} if (events.length && line === r.text.trim()) break; }
  let text = '', fresh = 0, cached = 0, bad = false;
  for (const e of events.flat()) {
    if (e.type === 'result') { text = e.result ?? text; if (e.structured_output) text = JSON.stringify(e.structured_output); bad ||= !!e.is_error; }
    if (e.item?.type === 'agent_message') text = e.item.text;
    if (e.type === 'turn.failed' || e.type === 'error') { bad = true; text += ' ' + (e.error?.message ?? e.message ?? ''); }
    const u = e.type === 'result' || e.type === 'turn.completed' ? e.usage : null;
    if (u) {
      const c = u.cache_read_input_tokens ?? u.cached_input_tokens ?? 0;
      cached += c; fresh += (u.input_tokens ?? 0) - (u.cached_input_tokens ?? 0) + (u.cache_creation_input_tokens ?? 0) + (u.output_tokens ?? 0);
    }
  }
  if (!text) text = r.text; // plain text, or JSON of the agent's own
  const failed = !r.late && !r.full && (r.code !== 0 || bad);
  const why = failed ? `${text}\n${r.errors}`.trim().slice(-2000) : '';
  return { text: String(text).trim(), fresh, cached, failed, why,
    limit: failed && /usage limit|hit your .*limit|limit reached|rate.?limit|too many requests|overloaded|\b(429|529)\b/i.test(why),
    login: failed && /not logged in|\/login|log ?in again|unauthorized|authentication|invalid api key|\b401\b/i.test(why) };
}
const count = a => { state.tokens += a.fresh; state.cached += a.cached; };

// What is committed stays on the disk for good, so too much never gets that far: the largest files go until the rest fits.
let tooBig = [];
function trim() {
  const names = [...new Set(git('ls-files', '-m', '-o', '--exclude-standard', '-z').split('\0').filter(Boolean))];
  const sized = names.map(n => { try { return [n, fs.lstatSync(at(n)).size]; } catch { return [n, 0]; } }).sort((a, b) => b[1] - a[1]);
  let sum = sized.reduce((s, x) => s + x[1], 0); const gone = [];
  for (const [n, size] of sized) {
    if (sum <= config.roundMegabytes * 1e6) break;
    if (gitTry('cat-file', '-e', `${state.good}:${n}`) === null) fs.rmSync(at(n), { recursive: true, force: true }); else git('checkout', '-q', state.good, '--', n);
    sum -= size; gone.push(`${n} (${(size / 1e6).toFixed(1)} MB)`);
  }
  return gone;
}
// Products of builds that were broken off, temporary files, old logs. Only what came during this run and nobody uses.
const builds = () => { try { return fs.readdirSync(at('.cache', 'runs')); } catch { return []; } };
function tidy() {
  emptyTemp();
  const old = new Set(state.builds ?? []), left = builds().filter(n => !old.has(n));
  const busy = left.length && process.platform !== 'win32' ? spawnSync('ps', ['-axo', 'command'], { encoding: 'utf8', maxBuffer: 1 << 26 }).stdout : '';
  for (const n of left) if (process.platform !== 'win32' && !busy.includes(`runs/${n}`)) fs.rmSync(at('.cache', 'runs', n), { recursive: true, force: true });
  let logs = []; try { logs = fs.readdirSync(out).filter(n => /^(round|review)-\d+\.log$/.test(n)).map(n => path.join(out, n)).sort((a, b) => fs.statSync(b).mtimeMs - fs.statSync(a).mtimeMs); } catch {}
  for (const f of logs.slice(60)) fs.rmSync(f, { force: true });
  if (state.round % 10 === 0) gitTry('gc', '--auto', '-q');
}
// Waits while the disk is too full; somebody may make room. Work goes on with 5 GB more than the limit, so that it does not stop and go.
async function room() {
  tidy();
  const size = await gameSize(); state.size = size;
  if (size > config.gameGigabytes) { state.ended = `LONGRUN_SIZE: the folder of the game has ${size.toFixed(1)} GB, ${config.gameGigabytes} are allowed. Look at .cache and .git`; return; }
  let now = free(); state.leastFree = Math.min(state.leastFree ?? now, now);
  if (now >= config.freeGigabytes) return;
  const from = Date.now(), enough = config.freeGigabytes + Math.min(5, config.freeGigabytes / 4);
  note('waits', { text: `only ${now.toFixed(1)} GB free on the disk, goes on at ${enough.toFixed(0)}` });
  while (now < enough && Date.now() < deadline && !fs.existsSync(files.stop)) {
    save(`waits for room on the disk: ${now.toFixed(1)} GB free, goes on at ${enough.toFixed(0)}`);
    await new Promise(r => setTimeout(r, Math.min(30, config.watchSeconds * 3) * 1000)); now = free();
  }
  state.waitedMs += Date.now() - from; if (now >= enough) note('goes on', { text: `${now.toFixed(1)} GB free` });
}

// The work as it lies in the folder, whatever the agent did with git.
function changes() {
  const branch = gitTry('symbolic-ref', '--short', 'HEAD');
  if (branch !== state.branch) throw Error(`LONGRUN_BRANCH: the folder is on ${branch}, the run belongs to ${state.branch}. Nothing was touched`);
  git('reset', '-q', '--mixed', state.good); tooBig = trim(); git('add', '-A');
  return git('diff', '--cached', '--name-only', '--no-renames', '-z', state.good).split('\0').filter(Boolean);
}
function commitTree(message) { return git('commit-tree', git('write-tree'), '-p', state.good, '-m', message); }
function back() { git('reset', '-q', '--hard', state.good); git('clean', '-fdq'); }
function putAside(reason) { // kept under refs/longrun/aside/N, then the last good state again
  changes(); state.putAside++;
  git('update-ref', `refs/longrun/aside/${state.putAside}`, commitTree(`put aside: ${reason.split('\n')[0].slice(0, 100)}`));
  back();
}
function keep(title, names = changes()) {
  if (!names.length) return false;
  const made = commitTree(title); git('reset', '-q', '--hard', made); state.good = made; return true;
}
// Files of this program: written and committed at once, so they never look like work of the agent.
function tell(name, text) { write(at('longrun', name), text); keep(`longrun: ${name}`); }

async function pause(minutes, why) {
  const until = Math.min(Date.now() + minutes * minute, deadline), from = Date.now();
  note('waits', { text: why }); save(`waits: ${why.slice(0, 120)}`);
  while (Date.now() < until && !fs.existsSync(files.stop)) await new Promise(r => setTimeout(r, Math.min(5000, until - Date.now())));
  state.waitedMs += Date.now() - from;
}
let limitWait = config.limitWaitMinutes;
// true: the answer can be used. Otherwise it waited or ended the run.
async function usable(a) {
  if (!a.failed) { limitWait = config.limitWaitMinutes; return true; }
  const line = a.why.split('\n').filter(Boolean).at(-1)?.slice(0, 200) ?? 'no message';
  if (a.limit) { await pause(limitWait, `usage limit (${line})`); limitWait = Math.min(limitWait * 2, 60); return false; }
  if (a.login) { state.ended = `LONGRUN_LOGIN: the agent is not signed in (${line})`; return false; }
  note('agent failed', { text: line });
  if (++state.errors >= 5) { state.ended = `LONGRUN_AGENT: the agent failed 5 times in a row (${line})`; return false; }
  await pause(Math.min(state.errors, limitWait), 'the agent failed, another try'); return false;
}

async function check(log = 'check.log') {
  fs.rmSync(path.join(out, 'check'), { recursive: true, force: true }); fs.mkdirSync(path.join(out, 'check'), { recursive: true });
  const r = await run(config.check, config.checkMinutes, '', log);
  const text = (r.text + '\n' + r.errors).trim();
  return { full: r.full, pass: r.code === 0 && !r.late, text: r.late ? `LONGRUN_CHECK_TIME: the check did not end within ${config.checkMinutes} minutes\n${text.slice(-3000)}` : text.slice(-4000) };
}
function keepPictures() {
  const from = path.join(out, 'check', 'pictures'); if (!fs.existsSync(from)) return;
  fs.rmSync(path.join(out, 'pictures'), { recursive: true, force: true }); fs.cpSync(from, path.join(out, 'pictures'), { recursive: true });
}

// A round that was ended because the disk filled. Returns what the maker did wrong, or nothing if somebody else filled the disk:
// then the work stays in the folder, no try is counted, and the run waits for room.
async function broken(why) {
  const grown = await gameSize() - (state.size ?? 0); changes();
  note('broken off', { text: why === 'disk' ? `the disk was nearly full; the game itself grew by ${grown.toFixed(1)} GB` : `the folder of the game grew over ${config.gameGigabytes} GB` });
  for (const name of ['try', 'check']) fs.rmSync(path.join(out, name), { recursive: true, force: true });
  if (why === 'disk' && grown < 1 && !tooBig.length) return '';
  return `LONGRUN_BIG: the round was ended because it wrote ${grown.toFixed(1)} GB in the folder of the game and $TMPDIR. Write far less.${tooBig.length ? ` Taken away: ${tooBig.slice(0, 8).join(', ')}` : ''}`;
}

async function make() {
  state.round++; save(`round ${state.round}: the maker works`);
  const log = `round-${String(state.round).padStart(4, '0')}.log`;
  const r = await run(config.maker, config.roundMinutes, makerPrompt(state), log);
  const a = answer(r); count(a); state.workedMs += r.ms; state.sinceReviewMs += r.ms;
  if (!await usable(a)) return;
  state.errors = 0;
  let trouble = '';
  if (r.full) { trouble = await broken(r.full); if (!trouble) return save(); }
  const names = changes(), strange = names.filter(n => !mayWrite(n));
  if (trouble) {} // nothing more to look at
  else if (tooBig.length) trouble = `LONGRUN_BIG: more than ${config.roundMegabytes} MB in one round. These files were taken away: ${tooBig.slice(0, 8).join(', ')}`;
  else if (strange.length) {
    for (const n of strange) {
      if (gitTry('cat-file', '-e', `${state.good}:${n}`) === null) { git('rm', '-q', '--cached', '--', n); fs.rmSync(at(n), { force: true }); }
      else git('checkout', '-q', state.good, '--', n);
    }
    trouble = `LONGRUN_OUTSIDE: you changed files that are not yours. They are as before: ${strange.slice(0, 12).join(', ')}`;
  } else if (!names.length) trouble = 'LONGRUN_NOTHING: the round changed no file' + (r.late ? ' before its time was over. Take a smaller task' : '');
  else if (!names.some(n => n.startsWith('src/'))) trouble = 'LONGRUN_NOTHING: the round changed only notes, nothing in src/';
  else {
    save(`round ${state.round}: the check plays the game`);
    const c = await check();
    if (c.full) { trouble = await broken(c.full); if (!trouble) return save(); }
    else if (!c.pass) trouble = c.text;
  }
  if (!trouble) {
    const title = a.text.split('\n').filter(x => x.trim()).at(-1)?.replace(/^[\s*#>-]+|\*+$/g, '').slice(0, 100) || 'no summary';
    keep(`round ${state.round}: ${r.late ? '(time over) ' : ''}${title}`); keepPictures();
    Object.assign(state, { tries: 0, trouble: null, aside: false, dropped: 0 }); state.kept++; note('kept', { text: title, tokens: a.fresh });
  } else {
    state.tries++; state.trouble = trouble; note('not kept', { text: trouble.split('\n')[0].slice(0, 200), tokens: a.fresh });
    if (state.tries >= config.triesPerTask) {
      const reason = trouble.slice(-1500); putAside(reason);
      Object.assign(state, { tries: 0, trouble: null, aside: true, dropped: (state.dropped ?? 0) + 1 });
      tell('BLOCKED.md', `${read(at('longrun', 'BLOCKED.md')).trimEnd()}\n\n## Round ${state.round}, work in refs/longrun/aside/${state.putAside}\n\nWhat the maker said: ${a.text.slice(-600)}\n\n\`\`\`text\n${reason.replaceAll('```', "'''")}\n\`\`\`\n`.slice(-20000));
      note('put aside', { text: `refs/longrun/aside/${state.putAside}` });
      if (state.dropped >= 3) state.ended = 'LONGRUN_STUCK: three pieces of work in a row had to be put aside. A person has to look at longrun/BLOCKED.md';
    }
  }
  save();
}

async function review() {
  save('the reviewer looks');
  const r = await run(config.reviewer, config.reviewMinutes, reviewerPrompt(state), `review-${String(state.reviews.length + 1).padStart(3, '0')}.log`);
  const a = answer(r); count(a); state.workedMs += r.ms;
  const touched = changes(); if (touched.length) { putAside('the reviewer changed files'); note('reviewer changed files', { text: touched.slice(0, 5).join(', ') }); }
  if (!await usable(a) || r.full) return;
  let j; try { j = JSON.parse(a.text.slice(a.text.indexOf('{'), a.text.lastIndexOf('}') + 1)); } catch {}
  if (!j || !(j.score >= 0 && j.score <= 10) || typeof j.better !== 'boolean' || typeof j.done !== 'boolean' || !Array.isArray(j.problems)) {
    await usable({ failed: true, why: 'the reviewer gave no usable answer' }); return;
  }
  state.errors = 0;
  if (!state.reviewed) j.better = true;
  state.reviews.push({ round: state.round, hours: +(state.workedMs / 60 / minute).toFixed(2), score: j.score, better: j.better, done: j.done, tokens: state.tokens });
  state.flat = j.better ? 0 : state.flat + 1; state.sinceReviewMs = 0;
  tell('REVIEW.md', `# Review ${state.reviews.length}, after round ${state.round}: ${j.score} of 10${j.better ? '' : ', no better than before'}\n\n${j.problems.slice(0, 12).map(p => '- ' + String(p).replace(/\s+/g, ' ').slice(0, 600)).join('\n')}\n`);
  state.reviewed = state.good; state.reviewedKept = state.kept;
  fs.rmSync(path.join(out, 'reviewed'), { recursive: true, force: true });
  if (fs.existsSync(path.join(out, 'pictures'))) fs.cpSync(path.join(out, 'pictures'), path.join(out, 'reviewed'), { recursive: true });
  note('review', { text: `${j.score} of 10${j.better ? '' : ', no better'}${j.done ? ', done' : ''}`, problems: j.problems });
  if (j.done) state.ended = 'done: the reviewer saw every condition of the goal met';
  else if (state.flat >= config.stopAfterFlatReviews) state.ended = `flat: ${state.flat} reviews in a row saw no improvement. More hours would be wasted`;
  save();
}

function report(s) {
  const h = ms => (ms / 60 / minute).toFixed(1), k = n => `${Math.round(n / 1000)}k`;
  const rows = s.reviews.map((r, i) => `| ${i + 1} | ${r.hours} | ${r.round} | ${r.score} | ${r.better ? 'yes' : 'no'} | ${k(r.tokens)} |`).join('\n');
  return `rounds ${s.round}: kept ${s.kept}, put aside ${s.putAside}. Worked ${h(s.workedMs)} h, waited ${h(s.waitedMs)} h. Tokens ${k(s.tokens)} new, ${k(s.cached)} cached.
disk: ${free().toFixed(0)} GB free now, ${(s.leastFree ?? free()).toFixed(0)} at the least; the game has ${(s.size ?? 0).toFixed(1)} GB
branch ${s.branch}, last good ${s.good.slice(0, 8)}, started from ${s.first.slice(0, 8)}

| Review | Hours | Round | Score | Better | Tokens so far |
|---|---|---|---|---|---|
${rows}\n`;
}

try {
  state.builds ??= builds();
  save('the first check'); note('start', { text: `${hours} h of work, branch ${state.branch}` });
  await room();
  if (!state.round && !state.ended && free() >= config.freeGigabytes) {
    let c; do { await room(); c = state.ended ? { pass: false, text: state.ended } : await check(); } while (c.full && Date.now() < deadline && !fs.existsSync(files.stop));
    if (!c.pass) { console.error(c.text); state.ended ??= 'LONGRUN_START: the game does not pass its check before the first round'; } else keepPictures();
  }
  const budget = state.workedMs + hours * 60 * minute; // these hours, on top of what an earlier start has used
  while (!state.ended) {
    if (fs.existsSync(files.stop)) { state.ended = 'stopped as asked; start goes on'; break; }
    if (Date.now() >= deadline) { state.ended = 'the time on the clock is over'; break; }
    if (config.maxTokens && state.tokens >= config.maxTokens) { state.ended = `LONGRUN_TOKENS: ${state.tokens} of ${config.maxTokens} used`; break; }
    await room(); if (state.ended) break;
    if (free() < config.freeGigabytes) { if (fs.existsSync(files.stop)) continue; state.ended = `LONGRUN_DISK: still only ${free().toFixed(1)} GB free when the time was over`; break; }
    const over = state.workedMs >= budget, due = state.kept > (state.reviewedKept ?? 0) && !state.trouble && !changes().length;
    if (due && (over || !state.reviews.length || state.sinceReviewMs >= config.reviewEveryMinutes * minute)) { await review(); if (over && state.sinceReviewMs === 0) state.ended ??= 'the hours are used up'; continue; }
    if (over) { state.ended = 'the hours are used up'; break; }
    await make();
  }
} catch (e) { state.ended = /^LONGRUN_/.test(e.message) ? e.message : `LONGRUN_BROKEN: ${e.stack}`; }
tidy(); save('nothing'); write(path.join(out, 'report.md'), `# ${state.ended}\n\n${report(state)}`);
note('end', { text: state.ended }); console.log('\n' + report(state));
process.exit(/^LONGRUN_/.test(state.ended) ? 1 : 0);
