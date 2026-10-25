// Local-only preview and bounded evidence sink for this example. No external publication.
const http=require('node:http'),fs=require('node:fs'),path=require('node:path');
const [rootArg,evidenceArg,portArg='8787']=process.argv.slice(2),root=path.resolve(rootArg),evidence=path.resolve(evidenceArg),port=Number(portArg);
if(!fs.statSync(root).isDirectory()||fs.existsSync(evidence))throw new Error('Existing site / NEW evidence directory required');
if(!Number.isInteger(port)||port<1024||port>65535)throw new Error('Port');fs.mkdirSync(evidence,{recursive:true});
const mime={'.html':'text/html; charset=utf-8','.mjs':'text/javascript','.js':'text/javascript','.wasm':'application/wasm','.json':'application/json','.png':'image/png'};
let sequence=0;
http.createServer(async(req,res)=>{
  try{
    const url=new URL(req.url,'http://127.0.0.1:'+port);
    if(req.method==='POST'&&url.pathname==='/evidence'){
      if(req.headers.origin!=='http://127.0.0.1:'+port)throw new Error('Origin');
      const chunks=[];let size=0;for await(const chunk of req){size+=chunk.length;if(size>12*1024*1024)throw new Error('Body limit');chunks.push(chunk);}
      const data=JSON.parse(Buffer.concat(chunks).toString('utf8'));
      if(!['capture','report'].includes(data.kind)||!['offscreen-near-off','offscreen-near-on','offscreen-far-off','offscreen-far-on','offscreen-mouse-off','offscreen-mouse-on','importance-near-reference','importance-near-adaptive','importance-mouse-reference','importance-mouse-adaptive','near','no-additive','opaque-only','restored','rejected','reverse','middle','far','far-detail','cf-high','cf-0','cf-25','cf-50','cf-75','cf-100','cf-restored','cf-rejected','cf-reversed','cf-return','cf-jitter','lod-near-history','lod-far-history','lod-restored','lod-rejected','lod-middle-restored','lights-off','lights-on','lights-rejected','mouse-move','shadow-on','no-shadow','cascade-near','cascade-middle','cascade-far','cascade-boundary-a','cascade-boundary-b','matte','browser-selftest','browser-failure','browser-disposed','reload-before','reload-after','reload-rejected','reload-gpu-rejected','browser-reload','browser-restart'].includes(data.label))throw new Error('Evidence shape');
      const stem=String(++sequence).padStart(3,'0')+'-'+data.label;
      if(data.kind==='capture'){
        if(typeof data.png!=='string'||!data.png.startsWith('data:image/png;base64,'))throw new Error('PNG');
        const png=Buffer.from(data.png.slice(22),'base64');if(png.length<24||!png.subarray(0,8).equals(Buffer.from([137,80,78,71,13,10,26,10]))||png.readUInt32BE(16)>8192||png.readUInt32BE(20)>8192)throw new Error('PNG shape');
        fs.writeFileSync(path.join(evidence,stem+'.png'),png,{flag:'wx'});delete data.png;
      }
      fs.writeFileSync(path.join(evidence,stem+'.json'),JSON.stringify({observedUtc:new Date().toISOString(),...data},null,2),{flag:'wx'});
      res.writeHead(200,{'Content-Type':'application/json'});res.end('{"saved":true}');return;
    }
    if(req.method!=='GET')throw new Error('Method');
    const local=path.resolve(root,'.'+decodeURIComponent(url.pathname==='/'?'/index.html':url.pathname));
    if(!local.startsWith(root+path.sep))throw new Error('Path');
    const bytes=fs.readFileSync(local);res.writeHead(200,{'Content-Type':mime[path.extname(local)]??'application/octet-stream','Cache-Control':'no-store'});res.end(bytes);
  }catch(e){res.writeHead(400,{'Content-Type':'text/plain'});res.end(String(e.message));}
}).listen(port,'127.0.0.1',()=>console.log(JSON.stringify({url:'http://127.0.0.1:'+port,root,evidence,pid:process.pid})));
