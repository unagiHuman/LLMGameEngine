'use strict';

// Android has a fixed native launcher. Check the author's project before MSBuild,
// then validate the exact data tree of the verified CoreCLR product before copying.
// Only Node built-ins. No package installation, require() of a game's files or eval.
const fs = require('node:fs');
const path = require('node:path');
const {isBuiltin} = require('node:module');
const {createHash} = require('node:crypto');
const {crc32, inflateSync} = require('node:zlib');

const fail = (file, why) => { throw new Error(file + ': ' + why); };
const hash = data => createHash('sha256').update(data).digest('hex');
const text = data => new TextDecoder('utf-8', {fatal: true}).decode(data);
const json = (data, file) => {
  try { return JSON.parse(text(data)); }
  catch { fail(file, 'invalid UTF-8 or JSON'); }
};
const fileAt = (root, file) => path.join(root, ...file.split('/'));
const read = (root, file) => fs.readFileSync(fileAt(root, file));
const split = list => new Set(list.split(' '));

// Only selected, supported helpers may extend the core list.
const addonHelpers = {
  room: ['room.js'],
  character: ['character.js', 'follow.js'],
  animation: ['human.js', 'animator.js'],
  pose: ['legs.js', 'limbs.js', 'body.js', 'animal.js', 'pose-solve.js'],
};
function selectedHelpers(game) {
  const lock = 'engine.modules.lock.json';
  const resolved = game.files.has(lock) && json(game.get(lock), lock).resolved;
  const files = new Map();
  if (resolved?.pose && !(resolved.character && resolved.animation))
    fail(lock, 'restore pose and its dependencies');
  for (const [id, names] of Object.entries(addonHelpers)) {
    if (!resolved?.[id]) continue;
    for (const name of names) {
      const digest = resolved[id].files?.['js/engine/' + name];
      if (!/^[a-f0-9]{64}$/.test(digest)) fail(lock, 'restore ' + id + ' for ' + name);
      files.set(name, digest);
    }
  }
  return files;
}
const helpers = split('prepare lamps lamp-shadows light');
const core = split('game page dom events elements scripts resources sheets fonts canvas2d canvaspaint gl ops media network worker xml mutations observers ui edit linebreak grid scroll table clip animate svg audio storage gamepad png collect');
const simulationFiles = ['simulation.js', 'simulation.mjs'];
const engineFiles = ['import.cjs', 'glconst.json', ...[...core, ...helpers].map(name => name + '.js')];
const allowedBuiltin = split('assert assert/strict buffer crypto events path path/posix perf_hooks querystring stream stream/promises stream/web string_decoder timers timers/promises url util util/types zlib');
const asset = /\.(?:png|jpe?g|webp|gif|avif|svg|ktx2|basis|hdr|exr|glb|gltf|obj|mtl|drc|fbx|stl|ply|dae|bin|data|wasm|wav|ogg|txt|csv|json|atlas|xml|css|glsl|frag|vert)$/i;
const js = /\.[cm]?js$/;
const notice = /^(?:licen[cs]e|notice|copying|credits|attribution|copyright)s?(?:[-_ ][\w -]+)?(?:\.md|\.txt)?$/i;

function portable(file) {
  if (typeof file !== 'string' || !file || /[\x00-\x1f\x7f-\x9f\\:*?"<>|]/.test(file) || file !== file.normalize('NFC') ||
      file.split('/').some(p => !p || p === '.' || p === '..' || /[. ]$/.test(p) || Buffer.byteLength(p) > 255 ||
        /^(con|prn|aux|nul|com\d|lpt\d)(\.|$)/i.test(p)))
    fail(String(file), 'use an unambiguous relative path with / separators');
}

function safeStat(file) {
  const s = fs.lstatSync(file);
  if (s.isSymbolicLink() || !(s.isDirectory() || s.isFile())) fail(file, 'links and special files are not supported');
  return s;
}

// Enumerate first instead of using existsSync to validate a script's references.
// NTFS will open names with the wrong case which fail after Android extraction.
function inventory(root, ignore = new Set()) {
  const files = new Set(), names = new Map();
  function visit(dir) {
    for (const entry of fs.readdirSync(fileAt(root, dir), {withFileTypes: true})) {
      if (!dir && ignore.has(entry.name)) continue;
      const file = dir ? dir + '/' + entry.name : entry.name;
      portable(file);
      const lower = file.toLowerCase();
      if (names.has(lower)) fail(file, 'case collision with ' + names.get(lower));
      names.set(lower, file);
      const st = safeStat(fileAt(root, file));
      if (st.isDirectory()) visit(file);
      else files.add(file);
    }
  }
  safeStat(root);
  visit('');
  return {root, files, names, get(file) {
    if (!files.has(file)) fail(file, 'required file is missing or has different case');
    return read(root, file);
  }};
}

function checkProject(game) {
  const manifest = json(game.get('game-sdk-manifest.json'), 'game-sdk-manifest.json');
  const {gameName: name, binarySdk: sdk} = manifest;
  if (manifest.schemaVersion !== 37 || manifest.templateId !== 'js-three-v1' || sdk?.profileId !== 'js-three-v1' ||
      manifest.factory !== 'Engine.Js.Game.JsGame.Run' || !/^[A-Za-z][A-Za-z0-9_]{0,63}$/.test(name) ||
      sdk.propsPath !== 'build/profiles/js-three-v1.props' || !/^[a-f0-9]{64}$/.test(sdk.manifestSha256))
    fail('game-sdk-manifest.json', 'create a standard js-three game with this SDK');
  const project = name + '.csproj';
  const marker = 'deliverables/delivery.json';
  const prior = game.files.has(marker) && json(game.get(marker), marker);
  const delivered = prior && prior.receiptKind === 'sdk-delivery-v1' && prior.status === 'passed' &&
    prior.kind === 'js-nativeaot' && prior.game === name;
  for (const file of game.files) {
    if (delivered && file.startsWith('deliverables/product/') && /\.(dll|exe)$/i.test(file)) continue;
    if (!['Directory.Build.props', 'Directory.Build.targets', project, 'Program.cs'].includes(file) && /\.(?:cs|csx|[cfv][sb]proj|dll|so|dylib|exe|node|targets|props)$/i.test(file))
      fail(file, 'the fixed host cannot include custom C#, build logic or native libraries');
  }
  if (game.names.has('offload')) fail('offload/', 'per-game C# cannot be linked into this host');
  const generated = file => {
    const data = game.get(file), matches = manifest.files.filter(f => f.path === file);
    if (matches.length !== 1 || matches[0].sha256 !== hash(data) || matches[0].bytes !== data.length)
      fail(file, 'the generated launcher or build inputs changed; use a fresh js-three template and move the game into src/');
    return text(data).trim();
  };
  const launch = generated('Program.cs').split(/\r?\n/).filter(l => !l.startsWith('//')).join('\n');
  if (launch !== 'return Engine.Js.Game.JsGame.Run(args, new Engine.Js.Game.JsGameOptions { Title = "' + name + '" });')
    fail('Program.cs', 'custom C# launcher');
  for (const file of ['Directory.Build.props', 'Directory.Build.targets'])
    if (generated(file) !== '<Project />') fail(file, 'custom MSBuild configuration');
  for (const file of ['global.json', 'NuGet.Config']) generated(file);
  const link = generated('sdk-path.txt');
  if (link !== sdk.sdkRoot || /[<>"$%;*?\r\n]/.test(link) || path.isAbsolute(link)) fail('sdk-path.txt', 'invalid SDK binding');
  const root = link.replaceAll('&', '&amp;') + '/';
  // Compare the complete generated XML shape too; a local edit of the game's own
  // hash list must not open another target/import or change the entry point.
  const expected = [
    '<?xml version="1.0" encoding="utf-8"?>', '<Project Sdk="Microsoft.NET.Sdk">',
    '<PropertyGroup><OutputType>Exe</OutputType><RuntimeIdentifier>win-x64</RuntimeIdentifier></PropertyGroup>',
    '<PropertyGroup><EngineBinarySdkRoot>$(MSBuildProjectDirectory)/' + root + '</EngineBinarySdkRoot>',
    '<EngineBinarySdkManifestSha256>' + sdk.manifestSha256 + '</EngineBinarySdkManifestSha256>',
    '<EngineBinarySdkProfile>js-three-v1</EngineBinarySdkProfile><TargetFramework>net10.0</TargetFramework>',
    '<LangVersion>14.0</LangVersion><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings>',
    '<TreatWarningsAsErrors>true</TreatWarningsAsErrors><Deterministic>true</Deterministic>',
    '<RestorePackagesWithLockFile>true</RestorePackagesWithLockFile><IsAotCompatible>true</IsAotCompatible>',
    '<WindowsSdkPackageVersion>10.0.26100.9169</WindowsSdkPackageVersion>',
    '<NuGetLockFilePath Condition="\'$(PublishAot)\' != \'true\'">packages.binary-coreclr.lock.json</NuGetLockFilePath>',
    '<NuGetLockFilePath Condition="\'$(PublishAot)\' == \'true\'">packages.binary-nativeaot.lock.json</NuGetLockFilePath>',
    '<DefaultItemExcludes>$(DefaultItemExcludes);' + root + '**/*</DefaultItemExcludes></PropertyGroup>',
    '<Import Project="' + root + sdk.propsPath + '" />',
    '<ItemGroup><Compile Remove="' + root + '**/*.cs" /></ItemGroup></Project>'
  ].join('');
  if (generated(project).replace(/>\s+</g, '><') !== expected) fail(project, 'nonstandard js-three project');
  return manifest;
}

// Check the payload, not just the file suffix. PNG additionally has a full
// compressed stream and per-chunk checksums that can be verified without a codec.
function png(b) {
  if (b.subarray(0, 8).toString('hex') !== '89504e470d0a1a0a') return false;
  const data = [];
  for (let p = 8; p + 12 <= b.length;) {
    const n = b.readUInt32BE(p), end = p + n + 8, type = b.toString('ascii', p + 4, p + 8);
    if (end + 4 > b.length || crc32(b.subarray(p + 4, end)) !== b.readUInt32BE(end)) return false;
    if (p === 8 && (type !== 'IHDR' || n !== 13 || !b.readUInt32BE(16) || !b.readUInt32BE(20))) return false;
    if (type === 'IDAT') data.push(b.subarray(p + 8, end));
    if (type === 'IEND') {
      if (n || end + 4 !== b.length) return false;
      const w = b.readUInt32BE(16), h = b.readUInt32BE(20), channels = [1,0,3,1,2,0,4][b[25]];
      if (!channels || w > 16384 || h > 16384 || b[26] || b[27] || b[28] > 1 ||
          ![1,2,4,8,16].includes(b[24]) || (b[24] < 8 && ![0,3].includes(b[25])) ||
          (b[24] === 16 && b[25] === 3)) return false;
      const passes = b[28] ? [[0,0,8,8],[4,0,8,8],[0,4,4,8],[2,0,4,4],[0,2,2,4],[1,0,2,2],[0,1,1,2]] : [[0,0,1,1]];
      const rows = [];
      for (const [x,y,dx,dy] of passes) {
        const width = Math.ceil((w-x)/dx);
        if (width > 0) for (let i=y; i<h; i+=dy) rows.push(1 + Math.ceil(width * channels * b[24] / 8));
      }
      const size = rows.reduce((a, n) => a + n, 0);
      const raw = inflateSync(Buffer.concat(data), {maxOutputLength: size});
      let at = 0;
      for (const length of rows) { if (raw[at] > 4) return false; at += length; }
      return raw.length === size;
    }
    p = end + 4;
  }
  return false;
}

function jpeg(b) {
  if (b.readUInt16BE(0) !== 0xffd8) return false;
  let frame = false, scan = false, p = 2;
  while (p < b.length) {
    if (b[p++] !== 255) return false;
    while (b[p] === 255) p++;
    const marker = b[p++];
    if (marker === 0xd9) return frame && scan;
    if (marker === 0xd8 || marker === 0) return false;
    const length = b.readUInt16BE(p);
    if (length < 2 || p + length > b.length) return false;
    if (marker >= 0xc0 && marker <= 0xc2)
      frame = length >= 8 && !!b.readUInt16BE(p+3) && !!b.readUInt16BE(p+5);
    p += length;
    if (marker === 0xda) {
      if (!frame || length < 6) return false;
      const start = p;
      while (p < b.length) {
        if (b[p] !== 255) p++;
        else if (b[p+1] === 0 || (b[p+1] >= 0xd0 && b[p+1] <= 0xd7)) p += 2;
        else break;
      }
      if (start === p) return false;
      scan = true;
    }
  }
  return false;
}

function checkMedia(file, b) {
  const str = (i,n) => b.toString('latin1', i, i+n);
  let ok;
  try {
    switch (path.extname(file).toLowerCase()) {
      case '.png': ok = png(b); break;
      case '.jpg': case '.jpeg': ok = jpeg(b); break;
      case '.webp': ok = str(0,4) === 'RIFF' && b.readUInt32LE(4)+8 === b.length && str(8,7) === 'WEBPVP8'; break;
      case '.avif': ok = str(4,4) === 'ftyp' && str(8,32).includes('avif') && b.length > 40; break;
      case '.gif': ok = /^GIF8[79]a/.test(str(0,6)) && b.length > 20 && b.at(-1) === 59; break;
      case '.wav': ok = str(0,4) === 'RIFF' && b.readUInt32LE(4)+8 === b.length && str(8,4) === 'WAVE' && b.includes('data'); break;
      case '.ogg': ok = str(0,4) === 'OggS' && b.subarray(0,256).includes('vorbis'); break;
      case '.wasm': ok = WebAssembly.validate(b); break;
      case '.glb': ok = str(0,4) === 'glTF' && b.readUInt32LE(4) === 2 && b.readUInt32LE(8) === b.length; break;
      default: return;
    }
  } catch { ok = false; }
  if (!ok) fail(file, 'damaged or unsupported asset; replace it before building');
}

// A small lexical pass over authored JS. Ignore comments, strings and regexps;
// dynamic import() must have one literal target. Node parses the actual page in
// the subsequent Windows collection/replay step.
function lex(source) {
  const tokens = [];
  const rx = /(?:\s+|\/\/[^\r\n]*|\/\*[\s\S]*?\*\/)|(?:"(?:\\[\s\S]|[^"\\])*"|'(?:\\[\s\S]|[^'\\])*'|`(?:\\[\s\S]|[^`\\])*`)|(?:[\p{L}\p{N}_$]+)|./gu;
  const regex = /\/(?:\\.|[^/\\\r\n[]|\[(?:\\.|[^\]\\\r\n])*\])+\/[a-z]*/y;
  let item;
  while ((item = rx.exec(source))) {
    const [raw] = item;
    if (/^(?:\s|\/\/|\/\*)/.test(raw)) continue;
    if (raw === '/' && (!tokens.length || /^(?:[=(,:!&|?{;]|=>|return)$/.test(tokens.at(-1).raw))) {
      regex.lastIndex = item.index;
      if (regex.exec(source)) { rx.lastIndex = regex.lastIndex; continue; }
    }
    const quoted = /^['"`]/.test(raw);
    const literal = quoted && !raw.includes('\\') && !/\$\{/.test(raw);
    tokens.push({raw, value:literal ? raw.slice(1,-1) : null, at:item.index});
  }
  return tokens;
}

function inspectJS(source, file, resolve, offset = 0, npm = false) {
  const tokens = lex(source);
  // tools/packages/trace.mjs emits one fallback in its CommonJS wrappers.
  // Check the actual require calls, rather than treating this helper as game code.
  const wrapper = npm && file.endsWith('.require.js') && source.includes('function $run(module, exports, require) {');
  const fallback = 'const own = globalThis.process?.getBuiltinModule?.(name);';
  const generated = wrapper ? source.indexOf(fallback) : -1;
  for (let i=0; i<tokens.length; i++) {
    const {raw,at} = tokens[i];
    const token = j => tokens[j]?.raw;
    const where = () => file + ':' + (offset + source.slice(0,at).split('\n').length);
    if (raw.startsWith('`') && raw.includes('${') && /\b(?:import|require|getBuiltinModule)\s*\(/.test(raw))
      fail(where(), 'use a literal import outside the interpolated string');
    if (['WebSocket','XMLHttpRequest','EventSource','sendBeacon'].includes(raw) && token(i+1) === '(')
      resolve('', file, where(), 'network');
    if (!['import','export','require','getBuiltinModule','dlopen','binding','fetch','URL','Worker','load','loadAsync','Temporal'].includes(raw)) continue;
    if (raw === 'Temporal' && token(i+1) === '.') fail(where(),'Temporal is not available on Android');
    if (raw === 'import' && token(i+1) === '.') continue;
    if (raw === 'export' || (raw === 'import' && token(i+1) !== '(')) {
      if (token(i-1) === '.' || token(i+1) === ':') continue;
      let j = i+1;
      if (raw === 'export' && !['*','{'].includes(token(j))) continue;
      if (tokens[j]?.value == null && !/^['"]/.test(token(j))) {
        while (j < tokens.length && token(j) !== ';' && !(token(j) === 'from' && /^['"]/.test(token(j+1)))) j++;
        if (token(j) !== 'from') continue;
        j++;
      }
      if (!tokens[j]?.value) fail(where(), 'expected a literal import with a portable path');
      resolve(tokens[j].value, file, where(), 'module');
      continue;
    }
    const call = token(i+1) === '?' && token(i+2) === '.' ? i+3 : i+1;
    if (token(call) !== '(') continue;
    if (['URL','Worker'].includes(raw) && token(i-1) !== 'new') continue;
    if (['dlopen','binding','getBuiltinModule'].includes(raw) && token(i-2) !== 'process' && token(i-3) !== 'process') continue;
    if (raw === 'dlopen' || raw === 'binding') fail(where(), 'native addons are not available');
    if (generated >= 0 && raw === 'getBuiltinModule' && at === generated + fallback.indexOf(raw)) continue;
    const s = tokens[call+1]?.value;
    if (['fetch','load','loadAsync','URL','Worker'].includes(raw)) {
      if (npm) continue;
      if (!s || ![')',','].includes(token(call+2))) {
        // A request can use a Request object or a URL from game state. The
        // package contains all supported src files regardless of this hint.
        if (raw === 'fetch') resolve('', file, where(), 'network');
        if (raw === 'Worker' && token(call+1) !== 'new') fail(where(),'unresolved dynamic ' + raw + ' path');
        continue;
      }
      if (raw !== 'Worker' && /^https?:/i.test(s)) {
        resolve('', file, where(), 'network');
        continue;
      }
      if (raw === 'URL' && token(call+3) !== 'import') continue;
      if (['load','loadAsync'].includes(raw) && !asset.test(s.split(/[?#]/)[0])) continue;
      resolve(s, raw === 'URL' ? file : 'src/index.html', where(), 'asset');
      continue;
    }
    if (raw === 'require' && !wrapper) fail(where(), 'use ES imports instead of require() in the game');
    if (!s || ![')',','].includes(token(call+2))) fail(where(), 'unresolved dynamic ' + raw + '(); use a literal module name');
    if (raw === 'require' && source.includes(JSON.stringify(s) + ': () => ')) continue;
    if (raw === 'getBuiltinModule' && !allowedBuiltin.has(s.replace(/^node:/,''))) fail(where(),'unsupported Node built-in ' + s);
    resolve(s, file, where(), 'module');
  }
}

const relative = s => /^\.\.?\//.test(s);
function local(spec, from, where) {
  if (!spec || /^(?:[a-z][\w+.-]*:|\/)/i.test(spec) || /[\\\x00-\x1f]|%2f|%5c/i.test(spec))
    fail(where, 'use a local, relative file reference');
  let target;
  try { target = decodeURIComponent(spec.split(/[?#]/)[0]); }
  catch { fail(where, 'invalid URL escape'); }
  const file = path.posix.join(path.posix.dirname(from), target);
  portable(file.endsWith('/') ? file.slice(0,-1) : file);
  return file;
}

function references(game, staged, npmImports) {
  const maps = [], page = 'src/index.html', html = text(game.get(page));
  const where = at => page + ':' + html.slice(0,at).split('\n').length;
  const norm = (s, from, loc) => relative(s) ? './' + local(s,from,loc) : s;
  function addMap(entries, scope, base, loc) {
    for (const [key, target] of Object.entries(entries ?? {})) {
      if (typeof target !== 'string' || !target) fail(loc,'invalid import map for ' + key);
      const file = local(target,base,loc);
      if (key.endsWith('/') !== file.endsWith('/')) fail(loc,'import map prefix does not match ' + key);
      maps.push({key:norm(key,base,loc), scope, file});
    }
  }
  const scripts = [];
  const markup = html.replace(/<!--[\s\S]*?-->/g, m=>m.replace(/[^\n]/g,' '));
  const attr = (tag, name) => {
    const m = tag.match(new RegExp('\\s'+name+'\\s*=\\s*(?:"([^"]*)"|\\x27([^\\x27]*)\\x27|([^\\s>]+))','i'));
    return m?.[1] ?? m?.[2] ?? m?.[3];
  };
  for (const m of markup.matchAll(/<script\b([^>]*)>([\s\S]*?)<\/script\s*>/gi)) {
    const type = (attr(m[1],'type') ?? '').trim().toLowerCase(), src = attr(m[1],'src');
    if (type === 'importmap') {
      if (src || scripts.length) fail(where(m.index), 'put an inline import map before the page scripts');
      const map = json(Buffer.from(m[2]), where(m.index));
      addMap(map.imports,'',page,where(m.index));
      for (const [scope, entries] of Object.entries(map.scopes ?? {}))
        addMap(entries,local(scope,page,where(m.index)),page,where(m.index));
    } else if (!type || type === 'module' || /javascript|ecmascript/i.test(type))
      scripts.push({src,code:m[2],loc:where(m.index),offset:html.slice(0,m.index+m[1].length+8).split('\n').length-1});
  }
  if (!scripts.length) fail(page,'no entry script');
  addMap(npmImports,'','package.json','node_modules/packages.json');
  maps.sort((a,b) => b.scope.length-a.scope.length || b.key.length-a.key.length);
  let firstNetwork;
  function resolve(s,from,loc,kind) {
    if (kind === 'network') { firstNetwork ??= loc; return; }
    if (kind === 'asset' && /^data:(?:image\/|audio\/|application\/octet-stream[;,])/i.test(s)) return;
    let file;
    if (kind === 'module') {
      const key = norm(s,from,loc);
      const map = maps.find(m => from.startsWith(m.scope) && (key===m.key || (m.key.endsWith('/') && key.startsWith(m.key))));
      if (map) file = map.file + key.slice(map.key.length);
      else if (s.startsWith('engine/')) file = 'js/' + s + (s.endsWith('.js') ? '' : '.js');
      else if (s === 'three' || s.startsWith('three/')) {
        const sub = new Map([['three','build/three.module.js'],['three/webgpu','build/three.webgpu.js'],
          ['three/tsl','build/three.tsl.js'],['three/addons','examples/jsm/Addons.js']]);
        let tail = sub.get(s) ?? s.slice(6).replace(/^addons\//,'examples/jsm/');
        if (!sub.has(s) && !/^examples\/jsm\/.+\.js$/.test(tail)) fail(loc,'unsupported three r174 import ' + s);
        file = 'node_modules/three/' + tail;
      } else if (s === 'cannon-es' || s.startsWith('cannon-es/')) fail(loc, s + ' needs the physics add-on');
      else if (s.startsWith('node:') || isBuiltin(s)) {
        if (allowedBuiltin.has(s.replace(/^node:/,''))) return;
        fail(loc, 'unsupported Node built-in ' + s);
      } else if (!relative(s)) {
        const name = s.split('/').slice(0,s.startsWith('@') ? 2 : 1).join('/');
        if (!staged && !s.includes(':') && game.files.has('node_modules/' + name + '/package.json')) return;
        fail(loc,'unresolved import ' + s + '; install a portable npm package or use a relative module');
      }
    }
    file ??= local(s,from,loc);
    portable(file);
    if (file.startsWith('js/engine/')) {
      const name = file.slice(10);
      if (simulationFiles.includes(name)) {
        if (staged && !staged.has(file)) fail(loc, 'engine/simulation needs a newer SDK');
        return;
      }
      if (name === 'room.js') firstNetwork ??= loc;
      if (!engineFiles.includes(name) && !game.helpers.has(name)) {
        const addon = Object.keys(addonHelpers).find(id => addonHelpers[id].includes(name));
        fail(loc, addon ? s + ' needs engine modules add ' + addon : s + ' needs an unsupported add-on or helper');
      }
      return;
    }
    if (file.startsWith('node_modules/three/') && !staged) return;
    if (file.startsWith('node_modules/') && !staged && game.files.has(file)) return;
    if (file.startsWith('src/') && game.files.has(file)) return;
    if (staged?.has(file)) return;
    const other = game.names.get(file.toLowerCase()) ?? [...(staged?.keys() ?? [])].find(f=>f.toLowerCase()===file.toLowerCase());
    fail(loc, other ? 'use exact filename case: ' + other : 'missing reference ' + file);
  }

  function css(source,from) {
    for (const m of source.matchAll(/\burl\(\s*["']?([^"')\s]+)["']?\s*\)/gi))
      if (!m[1].startsWith('#')) resolve(m[1],from,from+':'+source.slice(0,m.index).split('\n').length,'asset');
  }
  for (const script of scripts) {
    if (script.src != null) resolve(script.src,page,script.loc,'asset');
    else inspectJS(script.code,page,resolve,script.offset);
  }
  for (const m of markup.matchAll(/<(img|audio|video|source|link)\b([^>]*)>/gi)) {
    const key = m[1].toLowerCase() === 'link' ? 'href' : 'src', s = attr(m[2],key);
    if (s) resolve(s,page,where(m.index),'asset');
  }
  for (const m of markup.matchAll(/<style\b[^>]*>([\s\S]*?)<\/style\s*>/gi)) css(m[1],page);
  for (const file of game.files) if (file.startsWith('src/')) {
    if (js.test(file)) inspectJS(text(game.get(file)),file,resolve);
    if (file.endsWith('.css')) css(text(game.get(file)),file);
    if (/\.(gltf|glb)$/i.test(file)) {
      const b = game.get(file), gltf = json(/\.glb$/i.test(file) ? b.subarray(20,20+b.readUInt32LE(12)) : b,file);
      for (const obj of [...(gltf.buffers ?? []),...(gltf.images ?? [])])
        if (obj.uri && !obj.uri.startsWith('data:')) resolve(obj.uri,file,file,'asset');
    }
  }
  if (staged) for (const [file,b] of staged)
    if (file.startsWith('node_modules/') && !file.startsWith('node_modules/three/') && js.test(file))
      inspectJS(text(b),file,resolve,0,true);
  if (!staged && firstNetwork && !game.internet)
    console.warn('JS_FETCH_NETWORK: ' + firstNetwork + ' may use the network. This APK has no INTERNET permission. Set "internet": true in android.json and rebuild to enable it.');
}

function checkAsset(file, data) {
  const name = path.posix.basename(file);
  if (/(^|\/)\./.test(file) ||
      /^(?:secrets?|credentials?|(?:service|google-services)[-_]?account|tsconfig.*)\.json$/i.test(name) ||
      !js.test(file) && !asset.test(file) && !/\.html$/i.test(file) && !notice.test(name))
    fail(file,'unsupported or private file in game data; use portable JS, images and WAV or Ogg Vorbis');
  if (data.includes('PRIVATE KEY-----'))
    fail(file,'private key material is not a game asset');
  checkMedia(file,data);
}

function stage(game, manifest, product, dest) {
  const receipt = json(product.get('game-product.json'), 'game-product.json');
  if (receipt.receiptKind !== 'build-product' || receipt.runtime !== 'CoreCLR' || receipt.gameName !== manifest.gameName ||
      receipt.profile !== manifest.templateId || receipt.sdkManifestSha256 !== manifest.binarySdk.manifestSha256)
    fail('game-product.json','wrong Windows product for this game or SDK');
  const listed = new Map(receipt.files.map(f => [f.path,f.sha256]));
  const out = new Map();
  function take(file, check = false) {
    portable(file);
    if (out.has(file)) fail(file,'duplicate package entry');
    const data = product.get(file);
    if (check && listed.get(file) !== hash(data)) fail(file,'changed after Windows build');
    if (file.endsWith('.spv') && (data.length < 20 || data.length % 4 || data.readUInt32LE(0) !== 0x07230203))
      fail(file, 'invalid fixed shader');
    if (file.endsWith('.reflection.json')) json(data,file);
    out.set(file,data);
    return data;
  }
  for (const file of game.files) if (file.startsWith('src/')) {
    if (!take(file,true).equals(game.get(file))) fail(file,'game changed during Windows build; rebuild');
  }
  for (const file of product.files) {
    if (file.startsWith('src/') && !out.has(file)) fail(file,'unexpected product source');
    if (/\.node$/i.test(file)) fail(file,'native extensions cannot be packaged');
  }
  take('import.cjs',true);
  const selection = 'js/engine/selection.json';
  const modular = game.files.has('engine.modules.lock.json');
  const pins = modular && json(product.get(selection), selection).hashes;
  if (modular) {
    for (const name of ['engine.modules.json', 'engine.modules.lock.json'])
      if (pins?.[name] !== hash(game.get(name))) fail(name, 'module selection changed after Windows build');
  }
  // Older SDKs have no portable entry. Keep their games buildable. New
  // products must carry the implementation together with the entry point.
  const simulation = product.files.has('js/engine/simulation.js') ? simulationFiles : [];
  for (const name of [...engineFiles, ...simulation, ...game.helpers.keys()]) {
    const data = take('js/engine/' + name);
    if (game.helpers.has(name) && game.helpers.get(name) !== hash(data)) fail(name, 'add-on differs from module lock');
    if (modular && pins[name] !== hash(data)) fail(name, 'SDK helper differs from Windows build');
  }
  // The signed asset list changes with this option, including upgrades from
  // online to offline. Local reads and Windows shader collection stay unchanged.
  if (!game.internet) out.set('js/engine/android-offline.json', Buffer.from('{"internet":false}\n'));
  out.set('package.json',Buffer.from('{"type":"module"}\n'));

  // Required fixed shaders and the files read by MaterialShaderPackage.Load.
  // The Windows compiler logs, source maps and development intermediates stay on the PC.
  for (const stem of ['forward.vert','forward.frag','shadow.vert','ui.vert','ui.frag','ui-overlay.vert',
                      'ui-overlay.frag','ui-overlay.blur.frag','ui-overlay.backdrop.frag']) {
    take('shaders/'+stem+'.spv');
    take('shaders/'+stem+'.spv.reflection.json');
  }
  const base = 'shaders/material-default/';
  const material = json(take(base+'package.json'),base+'package.json');
  for (const name of ['fixed-forward.slang','fixed-hdr.slang']) take(base+name);
  for (const [name,expected] of [['material.slang',material.sourceSha256],['fragment.ir.json',material.fragmentIrSha256],
                                ['vertex.ir.json',material.vertexIrSha256]])
    if (hash(take(base+name)) !== expected) fail(base+name, 'fixed material checksum mismatch');
  for (const name of ['vertex','fragment','shadow','hdr']) {
    const expected = material.products.find(p => p.name === name);
    if (hash(take(base+name+'.spv')) !== expected?.binarySha256 ||
        hash(take(base+name+'.reflection.json')) !== expected?.reflectionSha256)
      fail(base+name, 'fixed shader package mismatch');
  }

  // Three's resolver needs package.json and its export tree. Other npm packages
  // have already been traced by tools/packages/trace.mjs, including their licences.
  const three = 'node_modules/three/';
  for (const file of product.files) if (file.startsWith(three)) {
    const rel = file.slice(three.length);
    if (['LICENSE','package.json'].includes(rel) || /^(?:build|examples\/jsm)\/.+\.(?:js|wasm)$/.test(rel) ||
        /^examples\/jsm\/libs\/(Apache-2\.0\.txt|LICENSES\.md)$/.test(rel)) take(file);
  }
  const pkg = json(out.get(three+'package.json'),three+'package.json');
  if (pkg.name !== 'three' || pkg.version !== '0.174.0' || !out.has(three+'build/three.module.js') || !out.has(three+'LICENSE'))
    fail(three, 'use the SDK copy of three r174');
  const list = 'node_modules/packages.json';
  let imports = {};
  if (product.files.has(list)) {
    const data = json(take(list),list);
    if (!Array.isArray(data.files) || !Array.isArray(data.blocked) || data.blocked.length ||
        !data.imports || typeof data.imports !== 'object') fail(list,'requires unsupported or unresolved npm modules');
    imports = data.imports;
    for (const item of data.files) {
      portable(item);
      const file = 'node_modules/' + item;
      if (file.startsWith(three)) fail(file,'package list cannot replace three');
      checkAsset(file,take(file));
    }
    for (const value of Object.values(imports)) {
      if (typeof value !== 'string' || !value.startsWith('./node_modules/') || !out.has(value.slice(2)))
        fail(list,'package import target missing or outside node_modules');
    }
  }
  references(game,out,imports);
  // dest is always a new staging directory in the caller's private working folder.
  fs.mkdirSync(dest);
  for (const [file,data] of out) {
    const target = fileAt(dest,file);
    fs.mkdirSync(path.dirname(target),{recursive:true});
    fs.writeFileSync(target,data,{flag:'wx'});
  }
  console.log('ANDROID_FILES staged ' + out.size + ' files');
}

function main(args) {
  const internet = args.at(-1) === '--internet';
  if (internet) args.pop();
  const [action,root,product,dest,...rest] = args;
  if (!root || rest.length || !(action === 'preflight' && !product || action === 'stage' && product && dest))
    fail('game-files.cjs','expected preflight <game> or stage <game> <Windows product> <new directory>');
  const game = inventory(path.resolve(root),split('.build .runs .git .cache bin obj'));
  const manifest = checkProject(game);
  game.internet = internet;
  game.helpers = selectedHelpers(game);
  for (const file of game.files) if (file.startsWith('src/')) checkAsset(file,game.get(file));
  if (action === 'stage') stage(game,manifest,inventory(path.resolve(product)),path.resolve(dest));
  else {
    references(game);
    console.log('ANDROID_FILES preflight ' + manifest.gameName);
  }
}

try { main(process.argv.slice(2)); }
catch (error) {
  console.error('ANDROID_UNSUPPORTED: ' + error.message);
  process.exitCode = 1;
}
