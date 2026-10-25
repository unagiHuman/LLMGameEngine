using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
var root=args[0];var demo=new Generated.SurfaceGame.SceneDemo();var input=demo.Input(demo.Frame(new(16,10,24),-.55f,-.3f,16f/9,0));
var measures=new List<(string Mode,int Width,int Height,int Pixels,double Mse,double Variance,double Rows,double Energy)>();float[]? previousRaw=null;
foreach(var mode in new[]{"reference","candidate"}){
 var package=DevelopmentPipelinePackage.Load(File.ReadAllBytes(Path.Combine(root,mode,"cooked/native/surface.dpv")));var r=args.Length>1?package.CreateGpuPresentationRenderer():package.CreateRenderer();
 try{
  r.SetColorUniforms("user-gi-offscreen",new Dictionary<string,float[]>{{"ssgiOffscreenSampling",[1]},{"ssgiOffscreenStrength",[0]},{"ssgiOffscreenOcclusion",[1]},{"ssgiOffscreenTint",[1,1,1]},{"ssgiPhase",[0]}});
  var cold=Enumerable.Range(0,32).ToDictionary(i=>"ssgiR"+i,i=>new[]{0f});cold.Add("ssgiReuse",[0]);r.SetColorUniforms("user-gi-temporal",cold);r.ResetTemporalHistory("plane-quality");
  float[]? first=null,guide=null;double[]? sum=null,sumFiltered=null,squares=null;int width=0,height=0;
  for(int phase=0;phase<32;phase++){
   r.SetColorUniforms("user-gi-trace",new Dictionary<string,float[]>{{"ssgiPhase",[(float)phase]},{"ssgiTraversal",[1]},{"ssgiDepthSkip",[2]}});
   var image=r.CapturePipelineDevelopment(input);width=(image.Width+1)/2;height=(image.Height+1)/2;
   var raw=r.ReadPipelineTensor("user-buffer-gi-raw");var filtered=r.ReadPipelineTensor("user-buffer-gi-filtered");
   if(phase==0){first=filtered;guide=r.ReadPipelineTensor("user-buffer-gi-surface");sum=new double[raw.Length];sumFiltered=new double[raw.Length];squares=new double[raw.Length];
    if(previousRaw is not null&&!previousRaw.SequenceEqual(raw))throw new Exception("Native raw trace changed");previousRaw=raw;
   }
   for(int i=0;i<raw.Length;i++){sum![i]+=raw[i];sumFiltered![i]+=filtered[i];squares![i]+=(double)filtered[i]*filtered[i];}
  }
  int count=0;double mse=0,variance=0,energy=0;var rows=new List<double>();
  for(int y=3;y<height-3;y++){double rowError=0;int rowCount=0;for(int x=3;x<width-3;x++){
   bool floor=true;for(int dy=-3;dy<=3&&floor;dy++)for(int dx=-3;dx<=3;dx++){int k=((y+dy)*width+x+dx)*4;if(guide![k+2]!=4||guide[k+3]!=0){floor=false;break;}}
   if(!floor)continue;int index=(y*width+x)*4;
   for(int c=0;c<3;c++){int i=index+c;double error=first![i]-sum![i]/32;mse+=error*error;variance+=Math.Max(0,squares![i]/32-Math.Pow(sumFiltered![i]/32,2));energy+=sumFiltered![i]/32;rowError+=error;}
   count++;rowCount++;
  }if(rowCount>8)rows.Add(rowError/(rowCount*3));}
  measures.Add((mode,width*2,height*2,count,mse/(count*3),variance/(count*3),rows.Average(v=>v*v),energy/(count*3)));
 }finally{r.Dispose();}if(r.Resources().Live!=0)throw new Exception("Native GPU resources leaked");
}
var old=measures[0];var now=measures[1];if(!(now.Mse<old.Mse&&now.Variance<old.Variance&&now.Rows<old.Rows))throw new Exception("Native plane filter quality failed");
using var stream=File.Create(Path.Combine(root,args.Length>1?"native-quality-1080.json":"native-quality.json"));using var w=new Utf8JsonWriter(stream,new(){Indented=true});w.WriteStartObject();w.WriteString("status","passed");w.WriteString("runtime","CoreCLR Vulkan focused fixture");w.WriteStartArray("modes");foreach(var m in measures){w.WriteStartObject();w.WriteString("mode",m.Mode);w.WriteNumber("width",m.Width);w.WriteNumber("height",m.Height);w.WriteNumber("pixels",m.Pixels);w.WriteNumber("coldMse",m.Mse);w.WriteNumber("phaseVariance",m.Variance);w.WriteNumber("rowResidualPower",m.Rows);w.WriteNumber("meanEnergy",m.Energy);w.WriteEndObject();}w.WriteEndArray();w.WriteStartObject("farRatios");w.WriteNumber("mse",now.Mse/old.Mse);w.WriteNumber("variance",now.Variance/old.Variance);w.WriteNumber("rows",now.Rows/old.Rows);w.WriteNumber("energy",now.Energy/old.Energy);w.WriteEndObject();w.WriteNumber("liveGpuResources",0);w.WriteEndObject();
