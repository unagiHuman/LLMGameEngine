// CommonJS on purpose: import() in a module loaded through require() uses Node's default ES module loader
// (node_modules lookup, package "exports"). JsWebGl2Host.Run imports the page's entry module with it.
module.exports = (url) => import(url);
