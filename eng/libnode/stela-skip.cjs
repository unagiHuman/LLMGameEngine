// J27: replaces v8-jsi's `stela gen embed` step (src/libnode.gyp, target libnode_stela_gen) in the engine's libnode build.
// stela-extract needs libclang 22 or newer; Visual Studio 2022's ClangCL is clang 19. The manifest it would embed
// (resource STELA 1, read back by `stela show/verify/check`) describes the embedding API and is not used at run time,
// so this writes an empty .rc and the stamp. Usage: node stela-skip.cjs <libnode_stela_out>
const fs = require('fs'), path = require('path');
const out = process.argv[2];
if (!out) { console.error('usage: node stela-skip.cjs <out folder>'); process.exit(2); }
fs.mkdirSync(out, { recursive: true });
fs.writeFileSync(path.join(out, 'libnode.dll.stela.rc'), '// stela manifest left out of this build (engine eng/libnode/stela-skip.cjs)\n');
fs.writeFileSync(path.join(out, 'libnode.dll.stela.stamp'), 'skipped\n');
