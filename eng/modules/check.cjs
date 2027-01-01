// Source preflight and final inventory. Parse the JS without executing any of it.
const fs = require('node:fs');
const path = require('node:path');
const ts = require('../../third_party/typescript-5.7.3/typescript.js');
const root = path.resolve(__dirname, '../..');
const js = require('./js.json');
js.core.push(...js['core/web']);
delete js['core/web'];
const owners = require('./owners.json');
const rules = [];
for (const [catalog, prefix] of [[js, 'js/engine/'], [owners, '']]) {
    for (const [owner, entries] of Object.entries(catalog)) {
        if (!/^(core|(addons|platforms|authoring)\/[a-z0-9-]+)$/.test(owner)) throw Error('Invalid owner: ' + owner);
        for (const entry of entries) {
            if (prefix && entry.includes('*')) throw Error('List each js/engine file explicitly: ' + entry);
            const pattern = (prefix + entry).split('/').map(part => part === '**' ? '.+' :
                part.replace(/[.+?^$(){}|[\]\\]/g, '\\$&').replaceAll('*', '[^/]*')).join('/');
            rules.push({owner, pattern: new RegExp('^' + pattern + '$')});
        }
    }
}

function ownerOf(file) {
    const hits = rules.filter(rule => rule.pattern.test(file));
    if (hits.length !== 1) {
        const why = hits.length ? 'SDK_MODULE_OVERLAP ' + hits.map(r => r.owner).join(', ') : 'SDK_MODULE_UNOWNED';
        throw Error(why + ': ' + file + ' — assign exactly one owner in eng/modules/' +
            (file.startsWith('js/engine/') ? 'js.json' : 'owners.json'));
    }
    return hits[0].owner;
}

function* files(dir, prefix = '') {
    for (const item of fs.readdirSync(dir, {withFileTypes:true})) {
        if (item.isSymbolicLink()) throw Error('SDK_MODULE_LINK: ' + path.join(dir, item.name));
        if (item.isDirectory()) yield* files(path.join(dir, item.name), prefix + item.name + '/');
        else yield prefix + item.name;
    }
}

function checkImports(file, text, modules, edge) {
    const tree = ts.createSourceFile(file, text, ts.ScriptTarget.Latest, false, ts.ScriptKind.JS);
    function visit(node) {
        let spec;
        if (ts.isImportDeclaration(node) || ts.isExportDeclaration(node)) spec = node.moduleSpecifier;
        if (ts.isCallExpression(node) && (node.expression.kind === ts.SyntaxKind.ImportKeyword ||
            (ts.isIdentifier(node.expression) && node.expression.text === 'require'))) spec = node.arguments[0];
        if (spec && ts.isStringLiteralLike(spec)) {
            const name = spec.text;
            let target;
            if (name.startsWith('.') || name.startsWith('/')) {
                target = decodeURIComponent(new URL(name, 'file:///' + file).pathname.slice(1));
            } else if (name.startsWith('engine/') || name === 'cannon-es') {
                const id = name === 'cannon-es' ? 'physics' : name.slice(7);
                target = 'js/engine/' + id.replace(/\.js$/, '') + '.js';
            }
            if (target && target.startsWith('js/engine/') && modules.get(target) !== 'core') {
                if (edge) edge(modules.get(file), modules.get(target), target);
                else {
                    const line = tree.getLineAndCharacterOfPosition(spec.getStart(tree)).line + 1;
                    throw Error('SDK_MODULE_CORE_DEPENDENCY: ' + file + ':' + line + ' -> ' + name +
                        ' (' + (modules.get(target) || 'outside core') + '). Move the import to an addon or extract a shared core API.');
                }
            }
        }
        ts.forEachChild(node, visit);
    }
    visit(tree);
}

function checkJs(inputs) {
    const modules = new Map();
    for (const [file, source] of inputs) {
        if (modules.has(file)) throw Error('SDK_MODULE_COLLISION: ' + file + ' from ' + source);
        modules.set(file, ownerOf(file));
    }
    for (const [file, source] of inputs) {
        if (modules.get(file) === 'core' && /\.[cm]?js$/.test(file)) checkImports(file, fs.readFileSync(source, 'utf8'), modules);
    }
    return modules.size;
}

function checkSources() {
    const inputs = [];
    for (const project of ['Engine.Js', 'Engine.Js.Game', 'Engine.Js.Ecs']) {
        const dir = path.join(root, 'src', project, 'js');
        for (const name of files(dir)) inputs.push(['js/engine/' + name, path.join(dir, name)]);
    }
    // Check the wrapper inputs before the expensive compiler and cache lookup.
    for (const name of files(path.join(root, 'tools/model-viewer'))) ownerOf('tools/model-viewer/' + name);
    for (const name of files(path.join(root, 'eng/binary-sdk'))) {
        if (name.startsWith('android/')) ownerOf('platforms/android-arm64/' + name.slice('android/'.length));
        else if (name.endsWith('.props') || name === 'framework-downloads.json') ownerOf('build/' + name);
        else if (name.startsWith('dev-skeleton-')) ownerOf('tools/skeleton-development/' + name);
        else if (/^verify-browser-(game|scene|surface)\.cjs$/.test(name)) {
            const target = name.slice('verify-browser-'.length, -4);
            ownerOf('tools/browser-' + (target === 'game' ? 'host' : target) + '/verify-game.cjs');
        }
        else ownerOf(name);
    }
    console.log('SDK modules: ' + checkJs(inputs) + ' js/engine sources, wrappers and core imports checked.');
}

function checkSdk(sdk) {
    const manifest = JSON.parse(fs.readFileSync(path.join(sdk, 'binary-sdk.json'), 'utf8'));
    const store = path.join(path.dirname(sdk), path.basename(path.dirname(path.dirname(sdk))) === 'builds' ? '../..' : '.', 'components');
    const paths = [...files(sdk)];
    const inputs = paths.filter(p => p.startsWith('js/engine/')).map(p => [p, path.join(sdk, p)]);
    for (const pin of manifest.components) {
        const dir = path.join(store, pin.name + '-' + pin.sha256.slice(0, 16));
        for (const name of files(dir)) paths.push('components/' + pin.name + '/' + name);
    }
    const counts = {};
    for (const file of paths) {
        const category = ownerOf(file).split('/')[0];
        counts[category] = (counts[category] || 0) + 1;
    }
    console.log('SDK modules: ' + paths.length + ' paths including ' + checkJs(inputs) + ' js/engine files.', counts);
}

try {
    if (process.argv[2] === '--catalog') catalog(process.argv[3], process.argv[4]);
    else if (process.argv[2] === '--mac-lock') macLock();
    else if (process.argv[2]) checkSdk(path.resolve(process.argv[2]));
    else checkSources();
} catch (error) {
    console.error(error.message);
    process.exitCode = 1;
}
// The distribution pack is a transfer unit. The finer owners remain the game's
// selection units. Shared CoreCLR/NativeAOT IL is stored just once in core.
// The Mac factory need not install Node. Bind the import graph from the same
// TypeScript parser to the exact ownership table and JS bytes it will ship.
function macLock() {
    const crypto = require('node:crypto');
    const modules = new Map(), sources = new Map(), requires = {};
    const digest = crypto.createHash('sha256');
    digest.update(fs.readFileSync(path.join(__dirname, 'js.json')));
    for (const project of ['Engine.Js', 'Engine.Js.Game', 'Engine.Js.Ecs']) {
        const dir = path.join(root, 'src', project, 'js');
        for (const name of files(dir)) {
            const file = 'js/engine/' + name;
            if (sources.has(file)) throw Error('SDK_MODULE_COLLISION: ' + file);
            sources.set(file, path.join(dir, name));
            modules.set(file, ownerOf(file));
        }
    }
    for (const file of [...modules.keys()].sort()) {
        const data = fs.readFileSync(sources.get(file)), owner = modules.get(file);
        digest.update(file + '\n').update(crypto.createHash('sha256').update(data).digest());
        if (owner === 'core' && /\.[cm]?js$/.test(file)) checkImports(file, data.toString(), modules);
        if (!owner.startsWith('addons/')) continue;
        const deps = requires[owner.slice(7)] ??= [];
        dependencies(file, data.toString(), modules, deps);
    }
    function visit(id, stack) {
        if (stack.includes(id)) throw Error('SDK_MODULE_CYCLE: ' + id);
        for (const dep of requires[id]) visit(dep, [...stack, id]);
    }
    for (const id of Object.keys(requires)) visit(id, []);
    console.log(JSON.stringify({sha256: digest.digest('hex'), requires}, null, 2));
}
function dependencies(file, text, modules, deps) {
    checkImports(file, text, modules, (owner, target, name) => {
        if (!target?.startsWith('addons/')) throw Error('SDK_MODULE_DEPENDENCY: ' + file + ' -> ' + name);
        const dep = target.slice(7);
        if (target !== owner && !deps.includes(dep)) deps.push(dep);
    });
}
// Only the split packager can introduce these files. An ordinary SDK export
// never carries device binaries or scripts for authoring an APK.
function androidInputs(sdk, manifest, runtime) {
    const platform = 'platforms/android-arm64', tools = path.join(root, 'eng/binary-sdk');
    const digest = data => require('node:crypto').createHash('sha256').update(data).digest('hex');
    const rebuild = 'PACKAGE_ANDROID_SDK: export a new SDK from this checkout before adding android-arm64';
    if (manifest.schemaVersion !== 1 || manifest.contract !== 'engine-binary-sdk-v1' ||
        !manifest.profiles.some(p => p.templateId === 'js-three-v1')) throw Error(rebuild);
    const read = name => {
        if (!manifest.files.some(f => f.path === name)) throw Error(rebuild + ' (' + name + ')');
        return fs.readFileSync(path.join(sdk, name));
    };
    for (const name of ['game-modules.ps1', 'build-game.ps1']) {
        const data = read(name);
        if (!data.includes('android-arm64') || !data.equals(fs.readFileSync(path.join(tools, name)))) throw Error(rebuild + ' (' + name + ')');
    }
    // An older core would leave a denied request with only a platform error.
    for (const name of ['network.js', 'worker.js']) {
        if (!read('js/engine/' + name).equals(fs.readFileSync(path.join(root, 'src/Engine.Js/js', name))))
            throw Error(rebuild + ' (' + name + ')');
    }
    // AssemblyMetadataAttribute serializes each short ASCII string as a
    // compressed length byte and its contents. Do not run the exported DLL.
    const marker = ['Engine.Sdk.Pack', 'android-arm64'].map(s => String.fromCharCode(s.length) + s).join('');
    if (!read('tools/generator/Engine.Gameplay.SdkGenerator.dll').includes(marker)) throw Error(rebuild + ' (generator)');

    const scripts = path.join(tools, 'android');
    for (const dir of [runtime, scripts]) {
        if (!fs.lstatSync(dir).isDirectory()) throw Error('PACKAGE_ANDROID_DIRECTORY: ' + dir);
    }
    const pinned = fs.readFileSync(path.join(__dirname, 'android-runtime.json'));
    const meta = JSON.parse(pinned);
    require('../android/host-inputs.cjs').verify(meta, read('js/engine/pose-solve.js'));
    const inventory = [...meta.files, {path: 'runtime.json', bytes: pinned.length, sha256: digest(pinned)}];
    const actual = new Set(files(runtime));
    for (const entry of inventory) {
        if (!actual.delete(entry.path) || fs.statSync(path.join(runtime, entry.path)).size !== entry.bytes)
            throw Error('PACKAGE_ANDROID_RUNTIME: missing or wrong length: ' + entry.path);
    }
    if (actual.size) throw Error('PACKAGE_ANDROID_RUNTIME: unexpected ' + [...actual][0]);
    // The package scanner hashes each source against this inventory before writing any ZIP.
    const androidFiles = inventory.map(f => ({path: platform + '/runtime/' + f.path, bytes: f.bytes, sha256: f.sha256}));
    const approved = owners[platform].filter(name => !name.endsWith('/**'));
    const available = new Set(files(scripts));
    for (const file of approved) {
        const name = file.slice(platform.length + 1);
        if (!available.delete(name)) throw Error('PACKAGE_ANDROID_SCRIPT: missing ' + name);
        const data = fs.readFileSync(path.join(scripts, name));
        androidFiles.push({path: file, bytes: data.length, sha256: digest(data)});
    }
    if (available.size) throw Error('PACKAGE_ANDROID_SCRIPT: unexpected ' + [...available][0]);
    return {android: {node: meta.node, registration: meta.registration}, androidFiles};
}

function catalog(sdk, runtime) {
    const manifest = JSON.parse(fs.readFileSync(path.join(sdk, 'binary-sdk.json'), 'utf8'));
    const extra = runtime ? androidInputs(sdk, manifest, runtime) : {};
    const files = {}, modules = new Map(), addons = {};
    for (const {path: file} of manifest.files.concat(extra.androidFiles || [])) {
        const owner = ownerOf(file);
        let pack = 'core';
        // The viewer and the shared tool launcher ship on day one, outside the runtime.
        if (owner === 'authoring/model-viewer' || file === 'js-tool-product.ps1') pack = 'core';
        else if (owner === 'platforms/android-arm64') pack = 'android-arm64';
        else if (owner.startsWith('addons/') || ['authoring/js','authoring/effect-preview'].includes(owner)) pack = 'addons';
        else if (manifest.browser && (['platforms/web','platforms/web-wasm','authoring/web-check'].includes(owner) ||
            /^(templates\/browser-|build\/(profiles\/)?browser-|shaders\/browser-|publish-browser-|webgpu-)/.test(file))) pack = 'csharp-web';
        else if (owner.startsWith('authoring/') || owner === 'platforms/web-wasm') pack = 'csharp';
        files[file] = pack;
        if (file.startsWith('js/engine/')) modules.set(file, owner);
        if (owner.startsWith('addons/')) {
            const id = owner.slice(7);
            const entry = addons[id] ??= {requires: [], files: []};
            entry.files.push(file);
        }
    }
    for (const [file, owner] of modules) {
        if (!owner.startsWith('addons/')) continue;
        const entry = addons[owner.slice(7)];
        dependencies(file, fs.readFileSync(path.join(sdk, file), 'utf8'), modules, entry.requires);
    }
    addons.offload.requires.push('ecs-fast');
    addons['ecs-fast'].requires.push('ecs');
    function visit(id, stack) {
        if (stack.includes(id)) throw Error('SDK_MODULE_CYCLE: ' + [...stack,id].join(' -> '));
        for (const dep of addons[id].requires) visit(dep, [...stack,id]);
    }
    for (const id of Object.keys(addons)) visit(id, []);
    console.log(JSON.stringify({files, addons, ...extra}));
}
