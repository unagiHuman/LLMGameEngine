const create = require('./site/Herd.js');
const fs = require('node:fs');
const crypto = require('node:crypto');
const count = Number(process.argv[2]);
create().then(m => {
  const check = status => {
    if (status < 0) throw Error(m.UTF8ToString(m._herd_error()));
    return status;
  };
  try {
    check(m._herd_init(count));
    check(m._herd_tick(0));
    const firstUs = Math.round(process.uptime()*1e6);
    while (!check(m._herd_tick(0))) {}
    let fromWin;
    if (!count) {
      check(m._herd_load());
      while (!check(m._herd_tick(1))) {}
      const save = fs.readFileSync(process.argv[3]);
      fromWin = crypto.createHash('sha256').update(save).digest('hex').toUpperCase();
      const ptr = m._herd_buffer(save.length);
      if (!ptr) throw Error('保存サイズ不一致');
      m.HEAPU8.set(save,ptr);
      check(m._herd_load());
      while (!check(m._herd_tick(1))) {}
    }
    const peakBytes = process.resourceUsage().maxRSS * 1024;
    const ptr = m._herd_result();
    if (!ptr) check(-1);
    const data = JSON.parse(m.UTF8ToString(ptr));
    console.log(JSON.stringify({...data, firstUs, peakBytes, node:process.version,
      heapBytes:m.HEAPU8.byteLength, fromWin}));
  } finally { m._herd_dispose(); }
}).catch(e => {console.error(e); process.exitCode=1;});
