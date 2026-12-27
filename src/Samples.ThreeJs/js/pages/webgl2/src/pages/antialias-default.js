// A page that says nothing of antialias has it, as in a browser.
const c = document.getElementById('c'), g = c.getContext('webgl2'), have = g.getContextAttributes().antialias; console.log('antialias-default attributes ' + (have === true ? 'OK' : 'DIFF') + ' expected true got ' + have);
globalThis.__done = true;
