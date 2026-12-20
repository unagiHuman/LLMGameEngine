const create = require('./out/browser-02/Calc.js');
create().then(m => {
  const ptr = m._calc_run(Number(process.argv[2] ?? 0));
  try {
    const result = JSON.parse(m.UTF8ToString(ptr));
    console.log(JSON.stringify({node: process.version, ...result}));
  } finally { m._calc_free(ptr); }
}).catch(e => { console.error(e); process.exitCode = 1; });
