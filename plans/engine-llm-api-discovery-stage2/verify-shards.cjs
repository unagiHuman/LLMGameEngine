// Compare every row, including duplicates, in its original type-local order.
const fs=require('fs'),path=require('path'),crypto=require('crypto');const sdk=path.resolve(process.argv[2]),docs=path.join(sdk,'docs');
const original=JSON.parse(fs.readFileSync(path.join(docs,'api-index.json'),'utf8')),lookup=JSON.parse(fs.readFileSync(path.join(docs,'api-search/lookup.json'),'utf8'));
function requireEqual(a,b,label){if(JSON.stringify(a)!==JSON.stringify(b))throw Error('Index mismatch: '+label)}
if(lookup.schemaVersion!==1||lookup.shardCount!==256)throw Error('Unexpected search schema');requireEqual(lookup.guides,original.guides,'guides');requireEqual(lookup.templatePaths,original.templatePaths,'template paths');
const buckets=Array.from({length:256},()=>[]),types=new Map(),members=new Map();for(const e of original.entries){const shard=crypto.createHash('sha256').update(e.type,'utf8').digest()[0];buckets[shard].push(e);if(!types.has(e.type)){types.set(e.type,{type:e.type,category:e.category,shard});members.set(e.type,new Set());}members.get(e.type).add(e.signature);}
for(let i=0;i<256;i++){const rows=JSON.parse(fs.readFileSync(path.join(docs,'api-search',`entries-${String(i).padStart(3,'0')}.json`),'utf8'));requireEqual(rows,buckets[i],`shard ${i}`)}
const sorted=[...types.keys()].sort((a,b)=>a<b?-1:a>b?1:0);requireEqual(lookup.types,sorted.map(t=>types.get(t)),'type lookup');
requireEqual(JSON.parse(fs.readFileSync(path.join(docs,'api-search/members.json'),'utf8')),sorted.map(type=>({type,signatures:[...members.get(type)]})),'member lookup');console.log(`PASS all ${original.entries.length} rows, ${types.size} types, ${original.guides.length} guides and ${original.templatePaths.length} template paths`);
