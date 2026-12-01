// Static literal inventory. No source, SDK, or external process is modified.
const fs = require('fs');
const path = require('path');
const crypto = require('crypto');
const root = path.resolve(__dirname, '..');
const norm = p => p.split(path.sep).join('/');
const codePattern = '[A-Z][A-Z0-9]+(?:_[A-Z0-9]+)+';
const documentedSkeletonCodes = [
  'FORWARD_TAA_SINGLE_VIEW_REQUIRED',
  'MATERIAL_TEXTURE_BINDING',
  'MATERIAL_TEXTURE_COLOR',
  'MATERIAL_FIELD_FORWARD_GPU1_REQUIRED',
  'RENDER_VIEW_INSTANCE_LAYERS',
  'RENDER_VIEW_MATERIAL_INPUT',
  'RENDER_VIEW_POST_INPUT',
  'RENDER_SHADOW_CASCADE_SPLITS',
  'MATERIAL_PREMULTIPLIED_CAST_SHADOW_UNSUPPORTED',
  'MATERIAL_TEXTURE_COLOR_SPACE',
  'RENDER_VIEW_EXTENT',
  'RENDER_VIEW_DECLARATION',
  'SHADER_SCHEMA_UNSUPPORTED',
  'MATERIAL_RASTER_FACING_PRODUCT_REQUIRED',
  'SHADER_SHADOW_POSITION',
  'SHADER_SYMBOL_DUPLICATE',
  'GAME_SHADER_AUTHOR_COOK_FAILED',
  'SHADER_IDENTIFIER',
  'FORWARD_DIRECTIONAL_CASCADE_MAP_SIZE',
  'SHADER_FRAGMENT_DERIVATIVE_TYPE',
  'SHADER_GLSL_UNSUPPORTED',
  'GAME_DEV_SESSION_STOPPED',
  'GAME_DEV_RENDER_PLAN_FORMAT',
  'GPU_PRESENT_EXTENT',
  'RELOAD_SIZE',
  'SKELETON_INSPECT_DUPLICATE',
  'API_FIND_EMPTY',
  'SHADER_GLSL_DISCARD_SHADOW',
];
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
const documentedHelperEmission = new RegExp(
  `(?:ShaderErrors\\.Fail\\(\\s*|,\\s*|new\\s+InvalidOperationException\\(\\s*)(["'])(${documentedSkeletonCodes.join('|')})(?=["':])`, 'g');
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
function apiGuideCodes() {
  const text=fs.readFileSync(path.join(root,'src/Engine.Gameplay.SdkGenerator/ApiIndex.cs'),'utf8');
  const region=text.slice(text.indexOf('private static readonly Guide[] Guides'),text.indexOf('using (var stream = File.Create'));
  const result=new Set();
  for(const m of region.matchAll(/new\s*\(\s*\[[\s\S]*?\]\s*,\s*\[([\s\S]*?)\]\s*,/g))
    for(const c of m[1].matchAll(/"([A-Z][A-Z0-9]+(?:_[A-Z0-9]+)+)"/g))result.add(c[1]);
  return result;
}
function renderDiagnosticCodes() {
  const diagnostics=fs.readFileSync(path.join(root,'eng/binary-sdk/docs/render-diagnostics.md'),'utf8');
  return new Set([...diagnostics.matchAll(new RegExp(`^## (${codePattern})\\r?$`,'gm'))].map(match => match[1]));
}
function guideCodes() {
  return new Set([...apiGuideCodes(), ...renderDiagnosticCodes()]);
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
      if(rel === 'assets/templates/game-skeleton/SceneDraw.cs.template' ||
         /^src\/Engine\.Rendering\/(?:Shader.*|MaskedMaterialAuthoring)\.cs$/.test(rel))
        matchers.push(documentedHelperEmission);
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
function verifySkeletonDiagnostics() {
  const docs=renderDiagnosticCodes(), guides=apiGuideCodes();
  return {
    missingDiagnosticDocs: documentedSkeletonCodes.filter(code=>!docs.has(code)),
    missingDiagnosticGuides: documentedSkeletonCodes.filter(code=>!guides.has(code))
  };
}
function verify(inv,allowPath){
 const allowed=JSON.parse(fs.readFileSync(allowPath,'utf8'));if(!Array.isArray(allowed)||new Set(allowed).size!==allowed.length)throw Error('Invalid diagnostic baseline');
 const present=new Set(inv.codes.filter(c=>c.category==='author'&&!c.indexed).map(c=>c.code));
 const extra=[...present].filter(c=>!allowed.includes(c));
 const obsolete=allowed.filter(c=>!present.has(c));
 const unresolvedAllowance=JSON.parse(fs.readFileSync(path.join(root,'eng/api-discovery-existing-unresolved-guides.json'),'utf8'));
 const found=new Set(inv.codes.map(c=>c.code));const unresolved=[...guideCodes()].filter(c=>!found.has(c));
 const newUnresolved=unresolved.filter(c=>!unresolvedAllowance.includes(c));const staleUnresolved=unresolvedAllowance.filter(c=>!unresolved.includes(c));
 const { missingDiagnosticDocs, missingDiagnosticGuides } = verifySkeletonDiagnostics();
 if(extra.length||obsolete.length||newUnresolved.length||staleUnresolved.length||missingDiagnosticDocs.length||missingDiagnosticGuides.length){console.error(JSON.stringify({newUnindexed:extra,staleAllowance:obsolete,newUnresolvedGuides:newUnresolved,staleUnresolvedGuides:staleUnresolved,missingDiagnosticDocs,missingDiagnosticGuides},null,2));process.exitCode=1;return;}
 console.log(`PASS: ${present.size} explicitly allowed existing unindexed author candidates; no new unindexed candidates`);
}
function skeletonDiagnostics() {
  const sourceRoots = ['src/Engine.Rendering', 'src/Engine.Rendering.Vulkan', 'src/Engine.Rendering.Live',
    'src/Engine.AuthorShaderCook', 'src/Engine.SkeletonDevelopment', 'src/Engine.Reload.CoreClr',
    'assets/templates/game-skeleton', 'eng/binary-sdk'];
  const contract = new RegExp(`\\bnew\\s+RenderContractException\\s*\\(\\s*"(${codePattern})"\\s*([,)])`, 'g');
  const game = /\b(?:new\s+\w+Exception\s*\(\s*|throw\s+|Write-(?:Host|Error|Warning|Output)\s+|Console\.(?:Error\.)?WriteLine\s*\(\s*)\(?\s*["'](GAME_[A-Z0-9_]+)([:\s"'])/g;
  const codes = new Map();
  for (const base of sourceRoots) for (const file of files(path.join(root, base))) {
    const relative = norm(path.relative(root, file));
    if (relative.startsWith('eng/binary-sdk/examples/')) continue;
    const source = fs.readFileSync(file, 'utf8');
    for (const matcher of [contract, game]) for (const match of source.matchAll(matcher)) {
      const code = match[1];
      const detail = matcher === contract ? match[2] === ',' : !/["']/.test(match[2]);
      const lineNumber = source.slice(0, match.index).split('\n').length;
      if (!codes.has(code)) codes.set(code, []);
      const sites = codes.get(code);
      if (!sites.some(site => site.path === relative && site.line === lineNumber))
        sites.push({ path: relative, line: lineNumber, detail });
    }
  }
  const docs = renderDiagnosticCodes(), guides = apiGuideCodes();
  return [...codes].sort(([a], [b]) => a.localeCompare(b)).map(([code, sites]) => ({
    code, messageSites: sites.filter(site => site.detail).length, sites, documented: docs.has(code), indexed: guides.has(code)
  }));
}
const inv=inventory();
if(process.argv[2]==='sdk-check'){
 const expected=JSON.parse(fs.readFileSync(path.join(root,'eng/api-discovery-sdk-js.json'),'utf8'));const actual=sdkJsMapping(path.resolve(process.argv[3]));
 if(JSON.stringify(expected)!==JSON.stringify(actual)){console.error('SDK JS byte-to-source mapping changed; inspect and update the inventory');process.exitCode=1;}else console.log(`PASS ${actual.length} SDK JavaScript source mappings`);
}
else if(process.argv[2]==='verify')verify(inv,process.argv[3]||path.join(root,'eng/api-discovery-existing-unindexed.json'));
else if(process.argv[2]==='allowlist')console.log(JSON.stringify(inv.codes.filter(c=>c.category==='author'&&!c.indexed).map(c=>c.code),null,2));
else if(process.argv[2]==='unresolved'){const found=new Set(inv.codes.map(c=>c.code));console.log(JSON.stringify([...guideCodes()].filter(c=>!found.has(c)).sort(),null,2));}
else if(process.argv[2]==='skeleton-diagnostics')console.log(JSON.stringify(skeletonDiagnostics(),null,2));
else if(process.argv[2]==='verify-skeleton-diagnostics'){
 const result=verifySkeletonDiagnostics();
 if(Object.values(result).some(codes=>codes.length)){console.error(JSON.stringify(result,null,2));process.exitCode=1;}
 else console.log(`PASS: ${documentedSkeletonCodes.length} skeleton diagnostic codes have both a guide and a diagnostic section`);
}
else console.log(JSON.stringify(inv,null,2));
