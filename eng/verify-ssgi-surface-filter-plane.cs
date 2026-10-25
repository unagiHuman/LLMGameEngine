using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
var demo=new Generated.SurfaceGame.SceneDemo();var camera=demo.Frame(new(16,10,24),-.55f,-.3f,16f/9,0).ToForwardFrameInput().Scene.Camera;
Matrix4x4.Invert(camera.ViewProjection,out var inverse);var view=RenderViewInputs.Create(camera);
using var file=File.Create(args[0]);using var json=new Utf8JsonWriter(file,new(){Indented=true});json.WriteStartObject();json.WriteString("status","passed");json.WriteString("scope","Independent analytic unobstructed y=0 floor, perspective far camera, exact normal +Y, existing half representative 2*p+1, 3x3 footprint; excludes scene objects and normal map.");json.WriteStartArray("extents");
foreach(var extent in new[]{(640,360),(1920,1080),(65,33)}){
 int width=extent.Item1,height=extent.Item2,halfWidth=(width+1)/2,halfHeight=(height+1)/2,valid=0,oldZero=0,newZero=0;float maximumGap=0;
 (Vector3 World,float Z,bool Valid) At(int x,int y){
  var uv=new Vector2((x+.5f)/width,(y+.5f)/height);
  Vector3 World(float d){var p=Vector4.Transform(new Vector4(uv*2-Vector2.One,d,1),inverse);return new(p.X/p.W,p.Y/p.W,p.Z/p.W);}
  var a=World(0);var delta=World(1)-a;float t=-a.Y/delta.Y;var p=a+delta*t;var projected=view.Project(p);
  return(p,view.Sample(uv,projected.DeviceDepth).ViewDepth,t>0&&t<1&&projected.Valid&&Math.Abs(p.X)<12&&Math.Abs(p.Z)<12);
 }
 for(int y=3;y<height-3;y++)for(int x=3;x<width-3;x++){
  var c=At(x,y);if(!c.Valid)continue;int old=0,now=0;valid++;
  for(int yy=-1;yy<=1;yy++)for(int xx=-1;xx<=1;xx++){
   int hx=x/2+xx,hy=y/2+yy;if(hx<0||hx>=halfWidth||hy<0||hy>=halfHeight)continue;
   var n=At(Math.Min(2*hx+1,width-1),Math.Min(2*hy+1,height-1));if(!n.Valid)continue;
   float gap=Math.Abs(n.Z-c.Z);maximumGap=Math.Max(maximumGap,gap);if(gap<=.15f)old++;if(Math.Abs(n.World.Y-c.World.Y)<=.15f)now++;
  }
  if(old==0)oldZero++;if(now==0)newZero++;
 }
 if(valid==0||oldZero==0||newZero!=0)throw new Exception("Analytic receiver-plane tap oracle failed");
 json.WriteStartObject();json.WriteNumber("width",width);json.WriteNumber("height",height);json.WriteNumber("floorPixels",valid);json.WriteNumber("legacyZeroWeightPixels",oldZero);json.WriteNumber("planeZeroWeightPixels",newZero);json.WriteNumber("maximumViewDepthGap",maximumGap);json.WriteEndObject();
}
json.WriteEndArray();json.WriteEndObject();
