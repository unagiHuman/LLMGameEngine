const create = require('./site/Boids.js');
const count = Number(process.argv[2]);
create().then(m => {
  try {
    const ptr = m._boids_measure(count);
    if (!ptr) throw Error('計測に失敗');
    console.log(JSON.stringify({node: process.version, ...JSON.parse(m.UTF8ToString(ptr))}));
  } finally { m._boids_dispose(); }
}).catch(e => { console.error(e); process.exitCode = 1; });
