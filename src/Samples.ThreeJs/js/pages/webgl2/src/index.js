// One WebGL2 case per page (?p=stencil): what the engine's WebGL2 does against what WebGL2 says, by pixels read back.
const n = new URLSearchParams(location.search).get('p') ?? 'stencil';
try { await import('./pages/' + n + '.js'); console.log(n + ' loaded'); } catch (e) { console.log(n + ' THROW ' + e.message); }
