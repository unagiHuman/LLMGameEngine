const fs=require('node:fs'),path=require('node:path'),crypto=require('node:crypto'),assert=require('node:assert/strict');
const [before,after,site]=process.argv.slice(2),sha=x=>crypto.createHash('sha256').update(x).digest('hex');
const target=path.join(site,'reloads');fs.mkdirSync(target,{recursive:true});
for(const [name,source] of [['candidate',after],['invalid',after],['gpu-invalid',after]]){const dest=path.join(target,name);assert(!fs.existsSync(dest),'Fixture output exists');fs.cpSync(source,dest,{recursive:true});}
fs.appendFileSync(path.join(target,'invalid','packet.json'),' ');
const root=path.join(target,'gpu-invalid'),manifestPath=path.join(root,'web/plan/authoring.manifest.json'),manifest=JSON.parse(fs.readFileSync(manifestPath,'utf8'));
const artifact=manifest.materialPrograms[0].artifact,source=Buffer.from('this is deliberately invalid WGSL;\n');
fs.writeFileSync(path.join(root,'web/plan',artifact.wgsl),source);artifact.wgslSha256=sha(source);
const metadata={geometryPrepassIds:manifest.geometryPrepassIds,passes:manifest.passes};for(const key of ['materialPrograms','gbuffer','layers','lightingBindings','textures','cubes','shadows','shadowBindings','cubeBindings'])if(manifest[key])metadata[key]=manifest[key];
manifest.executionMetadataJson=JSON.stringify(metadata);manifest.executionMetadataSha256=sha(manifest.executionMetadataJson);fs.writeFileSync(manifestPath,JSON.stringify(manifest));
const receiptPath=path.join(root,'reload.json'),receipt=JSON.parse(fs.readFileSync(receiptPath,'utf8'));
for(const file of receipt.files){const bytes=fs.readFileSync(path.join(root,file.path));file.bytes=bytes.length;file.sha256=sha(bytes);}
receipt.generation=sha(receipt.files.map(f=>`${f.path}|${f.bytes}|${f.sha256}`).join('\n'));fs.writeFileSync(receiptPath,JSON.stringify(receipt));
assert.notEqual(JSON.parse(fs.readFileSync(path.join(before,'reload.json'))).generation,JSON.parse(fs.readFileSync(path.join(after,'reload.json'))).generation);
fs.writeFileSync(path.join(site,'reload-fixtures.json'),JSON.stringify({status:'prepared',scope:'Owned v1 / v2 generations, corrupt file with unchanged receipt, and valid-hash invalid-WGSL candidate for real GPU rollback.'},null,2));
