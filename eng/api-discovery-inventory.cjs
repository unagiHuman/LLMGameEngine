// Static literal inventory. No source, SDK, or external process is modified.
const fs = require('fs');
const path = require('path');
const crypto = require('crypto');
const root = path.resolve(__dirname, '..');
const norm = p => p.split(path.sep).join('/');
const codePattern = '[A-Z][A-Z0-9]+(?:_[A-Z0-9]+)+';
const sdkProjects = new Set(JSON.parse(fs.readFileSync(path.join(root,'eng/api-discovery-sdk-projects.json'),'utf8')));
const sdkJsSources = new Set(JSON.parse(fs.readFileSync(path.join(root,'eng/api-discovery-sdk-js.json'),'utf8')).map(x=>x.source));
const literal = new RegExp(`new\\s+[\\w.]*(?:Exception|Diagnostic)\\s*\\(\\s*(["'])(${codePattern})\\1`, 'g');
const severityLiteral = new RegExp(`new\\s*\\(\\s*(["'])(${codePattern})\\1\\s*,\\s*["'](?:error|warning)["']`, 'g');
const contextualException = new RegExp(`\\bnew\\s*\\(\\s*(["'])(${codePattern})\\1`, 'g');
const jsEmission = new RegExp(`\\bnew\\s+(?:Error|TypeError|RangeError)\\s*\\(\\s*(["'])(${codePattern})(?=[:\\s"'])`, 'g');
const scriptEmission = new RegExp(`(?:\\bthrow\\s+|\\b(?:Write-Error|Write-Warning|Write-Output|Write-Host)\\s+|\\bFail(?:-[\\w]+)?\\s+)\\(?\\s*(["'])(${codePattern})(?=[:\\s"'])`, 'gi');
// Include literal rejection helpers and development-result fallbacks in the inventory.
// GLSL parser helpers construct source-positioned diagnostics, including informational choices.
const glslEmission = /\b(?:Error|Diagnostic)\s*\(\s*(["'])(SHADER_GLSL_[A-Z0-9_]+)\1/g;
const glslInfo = /\bnew\s*\(\s*(["'])(SHADER_GLSL_[A-Z0-9_]+)\1\s*,\s*["']info["']/g;
const rejectionEmission = new RegExp(`\\b(?:Reject|Unsupported)\\s*\\(\\s*(["'])(${codePattern})\\1`, 'g');
const developmentResultEmission = new RegExp(`(?:return\\s+new\\s*\\(id,\\s*file,\\s*false,\\s*|\\?\\?\\s*)(["'])(SHADER_DEV_[A-Z0-9_]+)\\1`, 'g');
function files(dir) {
  if (!fs.existsSync(dir)) return [];
  const result=[];
  for (const entry of fs.readdirSync(dir,{withFileTypes:true})) {
    if (entry.isSymbolicLink() || ['bin','obj','.git','.cache','.tools'].includes(entry.name)) continue;
    const p=path.join(dir,entry.name);
    if(entry.isDirectory()) result.push(...files(p));
    else if(/\.(cs|ps1|template|js|mjs|cjs)$/.test(entry.name)) result.push(p);
  }
  return result;
}
function guideCodes() {
  const text=fs.readFileSync(path.join(root,'src/Engine.Gameplay.SdkGenerator/ApiIndex.cs'),'utf8');
  const region=text.slice(text.indexOf('private static readonly Guide[] Guides'),text.indexOf('using (var stream = File.Create'));
  const result=new Set();
  for(const m of region.matchAll(/new\s*\(\s*\[[\s\S]*?\]\s*,\s*\[([\s\S]*?)\]\s*,/g))
    for(const c of m[1].matchAll(/"([A-Z][A-Z0-9]+(?:_[A-Z0-9]+)+)"/g))result.add(c[1]);
  const diagnostics=fs.readFileSync(path.join(root,'eng/binary-sdk/docs/render-diagnostics.md'),'utf8');
  for(const code of diagnostics.matchAll(new RegExp(`^## (${codePattern})\\r?$`,'gm')))result.add(code[1]);
  return result;
}
function classify(p) {
  if(p.startsWith('eng/binary-sdk/') || p.startsWith('assets/templates/'))
    return ['author','SDK wrapper, template, or shipped example; potentially reachable by its user'];
  if(sdkJsSources.has(p))return ['author','source JavaScript has an exact SHA-256 match in the exported SDK payload'];
  const project=p.match(/^src\/([^/]+)\//)?.[1];
  if(project && sdkProjects.has(project))return ['author','module/tool present in SDK payload; conservatively treat its failures as potentially author-reachable'];
  return ['internal','source project is absent from the SDK payload inventory and is not a shipped SDK wrapper/template'];
}
function inventory() {
  const found=new Map(), dynamic=[]; const indexed=guideCodes();
  for(const base of ['src','eng/binary-sdk','assets/templates']) for(const file of files(path.join(root,base))) {
    const rel=norm(path.relative(root,file));if(rel==='src/Engine.Gameplay.SdkGenerator/ApiIndex.cs')continue;
    const lines=fs.readFileSync(file,'utf8').split(/\r?\n/);
    for(let i=0;i<lines.length;i++){
      const line=lines[i];if(/^\s*(?:\/\/|#)/.test(line))continue;
      const matchers=rel.endsWith('.ps1')?[scriptEmission]:/\.(?:js|mjs|cjs)$/.test(rel)?[jsEmission]:[literal,severityLiteral];
      if(/^src\/Engine\.Rendering\/ShaderGlsl.*\.cs$/.test(rel)) matchers.push(glslEmission,glslInfo);
      if(rel==='src/Engine.Rendering.Vulkan/ColorShaderReplacement.cs') matchers.push(rejectionEmission);
      if(rel==='src/Engine.Rendering.Live/ShaderDevelopmentReload.cs') matchers.push(developmentResultEmission);
      if(!rel.endsWith('.ps1') && /(?:\bthrow\s+new\s*\(|\b\w*Exception\s+\w+\s*\([^\n]*\)\s*=>)/.test(lines.slice(Math.max(0,i-1),i+1).join(' ')))matchers.push(contextualException);
      for(const matcher of matchers) for(const m of line.matchAll(matcher)){
        const code=m[2];if(!new RegExp(`^${codePattern}$`).test(code))continue;
        const [category,reason]=classify(rel);if(!found.has(code))found.set(code,[]);
        found.get(code).push({path:rel,line:i+1,category,reason});
      }
      if(/new\s+[\w.]*Exception\s*\(\s*(?!["'])/.test(line))dynamic.push({path:rel,line:i+1});
    }
  }
  const codes=[...found].sort(([a],[b])=>a.localeCompare(b)).map(([code,occurrences])=>({code,category:occurrences.some(o=>o.category==='author')?'author':'internal',indexed:indexed.has(code),occurrences}));
  return {schemaVersion:1,rules:{roots:['src','eng/binary-sdk','assets/templates'],selection:'Literal first argument of C# exception/diagnostic constructors, GLSL parser diagnostic helpers and informational choices, target-typed diagnostics with explicit severity or nearby exception declarations, direct SDK script throw/write, or JavaScript Error/TypeError/RangeError with a literal leading code; dynamic expressions and nonliteral flows are not exhaustive.',classification:'A shipped SDK wrapper/template, a source JS file with an exact SDK byte match, or a module/tool in eng/api-discovery-sdk-projects.json is conservatively author-reachable; projects absent from those payload lists are internal for this SDK scope. A code in both is author. Verify both lists against the exported SDK.',indexed:'Exact code arrays in ApiIndex.Guides or headings in render-diagnostics.md; mentions in notes do not register codes.'},codes,dynamicConstructorSites:dynamic};
}
function sdkJsMapping(sdk) {
  const hash=p=>crypto.createHash('sha256').update(fs.readFileSync(p)).digest('hex');
  const javascript=p=>/\.(?:js|mjs|cjs)$/.test(p);
  const hashes=new Map();for(const p of files(sdk).filter(javascript)){const h=hash(p);if(!hashes.has(h))hashes.set(h,[]);hashes.get(h).push(norm(path.relative(sdk,p)));}
  const result=[];for(const p of files(path.join(root,'src')).filter(javascript)){const sha256=hash(p),paths=hashes.get(sha256);if(paths)result.push({source:norm(path.relative(root,p)),sdkPaths:paths.sort(),sha256});}
  return result.sort((a,b)=>a.source.localeCompare(b.source));
}
function verify(inv,allowPath){
 const allowed=JSON.parse(fs.readFileSync(allowPath,'utf8'));if(!Array.isArray(allowed)||new Set(allowed).size!==allowed.length)throw Error('Invalid diagnostic baseline');
 const present=new Set(inv.codes.filter(c=>c.category==='author'&&!c.indexed).map(c=>c.code));
 const extra=[...present].filter(c=>!allowed.includes(c));
 const obsolete=allowed.filter(c=>!present.has(c));
 const unresolvedAllowance=JSON.parse(fs.readFileSync(path.join(root,'eng/api-discovery-existing-unresolved-guides.json'),'utf8'));
 const found=new Set(inv.codes.map(c=>c.code));const unresolved=[...guideCodes()].filter(c=>!found.has(c));
 const newUnresolved=unresolved.filter(c=>!unresolvedAllowance.includes(c));const staleUnresolved=unresolvedAllowance.filter(c=>!unresolved.includes(c));
 if(extra.length||obsolete.length||newUnresolved.length||staleUnresolved.length){console.error(JSON.stringify({newUnindexed:extra,staleAllowance:obsolete,newUnresolvedGuides:newUnresolved,staleUnresolvedGuides:staleUnresolved},null,2));process.exitCode=1;return;}
 console.log(`PASS: ${present.size} explicitly allowed existing unindexed author candidates; no new unindexed candidates`);
}
const inv=inventory();
if(process.argv[2]==='sdk-check'){
 const expected=JSON.parse(fs.readFileSync(path.join(root,'eng/api-discovery-sdk-js.json'),'utf8'));const actual=sdkJsMapping(path.resolve(process.argv[3]));
 if(JSON.stringify(expected)!==JSON.stringify(actual)){console.error('SDK JS byte-to-source mapping changed; inspect and update the inventory');process.exitCode=1;}else console.log(`PASS ${actual.length} SDK JavaScript source mappings`);
}
else if(process.argv[2]==='verify')verify(inv,process.argv[3]||path.join(root,'eng/api-discovery-existing-unindexed.json'));
else if(process.argv[2]==='allowlist')console.log(JSON.stringify(inv.codes.filter(c=>c.category==='author'&&!c.indexed).map(c=>c.code),null,2));
else if(process.argv[2]==='unresolved'){const found=new Set(inv.codes.map(c=>c.code));console.log(JSON.stringify([...guideCodes()].filter(c=>!found.has(c)).sort(),null,2));}
else console.log(JSON.stringify(inv,null,2));
