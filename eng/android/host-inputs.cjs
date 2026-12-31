// Run only for the fixed host and the Android distribution. Never require git,
// an Android toolchain or the source tree on an author's PC.
'use strict';
const fs = require('node:fs');
const path = require('node:path');
const {createHash} = require('node:crypto');
const {execFileSync} = require('node:child_process');
const root = path.resolve(__dirname, '../..');
const read = name => fs.readFileSync(path.join(root, name), 'utf8').replaceAll('\r\n', '\n');
const sha = bytes => createHash('sha256').update(bytes).digest('hex');
const stale = reason => {
    throw Error('PACKAGE_ANDROID_RUNTIME: ' + reason +
        '. Rebuild the Android host, update android-runtime.json from the same run and prepare a fresh runtime.');
};

function sources() {
    const groups = {};
    function group(name, files) {
        const hash = createHash('sha256');
        for (const file of files.sort()) hash.update(file + '\0' + sha(read(file)) + '\n');
        groups[name] = hash.digest('hex');
    }
    function collect(dir, pattern) {
        return fs.readdirSync(path.join(root, dir), {withFileTypes: true}).flatMap(entry => {
            const file = dir + '/' + entry.name;
            if (entry.isDirectory()) return ['bin', 'obj'].includes(entry.name) ? [] : collect(file, pattern);
            return pattern.test(entry.name) ? [file] : [];
        });
    }
    // The Android build seeds an independent lock for each project, including transitive references.
    const locks = collect('eng/android/locks', /\.lock\.json$/);
    for (const lock of locks) {
        const name = path.basename(lock, '.lock.json');
        const files = collect('src/' + name, /\.(cs|csproj|props|targets)$/);
        group(name, [lock, ...files.filter(file => file !== 'src/Engine.Assets/HtmlTextRasterizer.cs')]);
    }
    group('platform', ['Directory.Build.props', 'Directory.Build.targets', 'global.json',
        'eng/android/host.targets', 'eng/android/build-host.sh',
        ...collect('eng/android/platform', /\.(java|xml|c|h|sh)$/)]);
    return groups;
}

function poseMark(text) {
    const line = /^export const MARK = '([a-f0-9]{16})';$/m;
    const mark = text.match(line)?.[1];
    if (mark !== sha(text.replace(line, '')).slice(0, 16)) stale('invalid pose-solve.js MARK');
    return mark;
}

function current() {
    execFileSync(process.execPath, [path.join(root, 'eng/make-pose-cs.mjs'), '--check'], {stdio: ['ignore', 'ignore', 'inherit']});
    return {poseMark: poseMark(read('src/Engine.Js.Game/js/pose-solve.js')), sources: sources()};
}

function verify(pin, sdkPose) {
    const built = pin.hostInputs;
    if (!built?.sources) stale('missing host-inputs.json metadata');
    for (const name of ['libengine.so', 'classes.dex']) {
        if (!built[name] || built[name] !== pin.files.find(f => f.path === name)?.sha256)
            stale(name + ' differs from the recorded build');
    }
    const now = current();
    if (built.poseMark !== now.poseMark) stale('C# pose MARK differs from the checkout');
    if (sdkPose && built.poseMark !== poseMark(sdkPose.toString('utf8').replaceAll('\r\n', '\n')))
        stale('C# pose MARK differs from the exported SDK. Export a matching SDK');
    for (const key of new Set([...Object.keys(now.sources), ...Object.keys(built.sources)])) {
        if (built.sources[key] !== now.sources[key]) stale('changed host inputs in ' + key);
    }
}

module.exports = {verify};
if (require.main === module) {
    try {
        if (process.argv[2] === '--record' && process.argv.length === 4) {
            const dir = process.argv[3], data = current();
            for (const name of ['libengine.so', 'classes.dex']) data[name] = sha(fs.readFileSync(path.join(dir, name)));
            fs.writeFileSync(path.join(dir, 'host-inputs.json'), JSON.stringify(data, null, 2) + '\n');
        } else if (process.argv.length === 2 || (process.argv.length === 4 && process.argv[2] === '--check-host')) {
            const pin = require('../modules/android-runtime.json');
            verify(pin);
            if (process.argv[3]) {
                const record = JSON.parse(fs.readFileSync(path.join(process.argv[3], 'host-inputs.json'), 'utf8'));
                if (!require('node:util').isDeepStrictEqual(record, pin.hostInputs)) stale('host-inputs.json differs from pin');
            }
            console.log('Android host inputs match the pinned build.');
        } else throw Error('Usage: node eng/android/host-inputs.cjs [--record|--check-host <host directory>]');
    } catch (error) { console.error(error.message); process.exitCode = 1; }
}
