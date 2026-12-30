'use strict';
const {spawn} = require('node:child_process');
const path = require('node:path');
const [pwsh, ...args] = process.argv.slice(2);
function run() {
  return new Promise((resolve, reject) => {
    const job = spawn(pwsh, ['-NoProfile', '-File', path.join(__dirname, 'cook.ps1'), ...args],
      {stdio: 'inherit', windowsHide: true});
    job.once('error', reject);
    job.once('exit', code => { process.exitCode = code ?? 1; resolve(); });
  });
}
async function main() {
  const moduleFile = process.env.ENGINE_GPU_LOCK_MODULE;
  if (!moduleFile) return run();
  if (!path.isAbsolute(moduleFile)) throw new Error('ANDROID_COOK_GPU: expected absolute ENGINE_GPU_LOCK_MODULE');
  await require(moduleFile).withGpuLock('engine-android-cook', run);
}
main().catch(e => {console.error(e.message); process.exitCode = 1;});
