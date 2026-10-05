using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static float[] QualityFilterOracle(float[] signal,float[] guide,float[] identities,ForwardCamera camera,bool reflection,float tolerance,int width=QualityWidth,int height=QualityHeight)
    {
        var result=new float[signal.Length];
        bool Valid(int o)=>guide[o]>=0&&guide[o]<1&&identities[o+3]==1;
        for(int y=0;y<height;y++)for(int x=0;x<width;x++)
        {
            int o=(y*width+x)*4;
            if(!Valid(o)||signal[o+3]<=0){if(!reflection)result[o]=1;continue;}
            var c=SfxUnproject(new((x+.5f)/width,(y+.5f)/height),guide[o],camera);var cn=new Vector3(guide[o+1],guide[o+2],guide[o+3]);
            var sum=Vector3.Zero;float confidence=0,weights=0,ao=0,aoWeights=0;
            for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++)
            {
                int nx=x+dx,ny=y+dy;if(nx<0||nx>=width||ny<0||ny>=height)continue;int at=(ny*width+nx)*4;
                if(!Valid(at)||identities[o]!=identities[at]||identities[o+1]!=identities[at+1])continue;
                var n=new Vector3(guide[at+1],guide[at+2],guide[at+3]);var q=SfxUnproject(new((nx+.5f)/width,(ny+.5f)/height),guide[at],camera);
                if(MathF.Abs(c.ViewDepth-q.ViewDepth)>tolerance||Vector3.Dot(cn,n)/MathF.Sqrt(cn.LengthSquared()*n.LengthSquared())<.9f)continue;
                float w=(dx==0?2:1)*(dy==0?2:1);weights+=w;
                if(reflection){float wc=w*signal[at+3];confidence+=wc;sum+=new Vector3(signal[at],signal[at+1],signal[at+2])*wc;}
                else{ao+=w*signal[at+3]*signal[at];aoWeights+=w*signal[at+3];}
            }
            if(reflection){if(confidence<=0)continue;result[o]=sum.X/confidence;result[o+1]=sum.Y/confidence;result[o+2]=sum.Z/confidence;result[o+3]=confidence/weights;}
            else{result[o]=ao/aoWeights;result[o+3]=1;}
        }
        return result;
    }
    private static float[] QualityTraceOracle(float[] depth,uint[] ids,ForwardCamera camera)
    {
        const float maxDistance=2.4f,thickness=.02f,maxRoughness=.5f;const int steps=16,refinements=4;var output=new float[depth.Length*4];
        (Vector3 World,float ViewDepth,bool Valid,int X,int Y) Surface(Vector2 uv)
        {
            int x=Math.Clamp((int)(uv.X*QualityWidth),0,QualityWidth-1),y=Math.Clamp((int)(uv.Y*QualityHeight),0,QualityHeight-1);
            var v=SfxUnproject(new((x+.5f)/QualityWidth,(y+.5f)/QualityHeight),depth[y*QualityWidth+x],camera);return(v.World,v.ViewDepth,v.Valid,x,y);
        }
        for(int y=0;y<QualityHeight;y++)for(int x=0;x<QualityWidth;x++)
        {
            int i=y*QualityWidth+x;var center=Surface(new((x+.5f)/QualityWidth,(y+.5f)/QualityHeight));if(!center.Valid)continue;
            var normal=ids[i]==1?Vector3.Normalize(new(.835f,0,.55f)):Vector3.UnitZ;
            var incident=camera.Orthographic?-camera.ViewDirection:Vector3.Normalize(center.World-camera.Eye);var direction=Vector3.Reflect(incident,normal);var origin=center.World+normal*MathF.Min(thickness*.5f,maxDistance*.01f);
            float previousDistance=0;int px=0,py=0;bool previousFront=false;
            bool bracket=false,coarseFound=false;float lo=0,hi=0,sceneViewDepth=0,coarseDistance=0;int bx=0,by=0;Vector3 sceneWorld=default;Vector2 coarseUv=default;
            for(int step=1;step<=steps;step++)
            {
                float distance=maxDistance*((float)step/steps);var point=origin+direction*distance;var p=SfxProject(point,camera);var q=Surface(p.Uv);
                float delta=Vector3.Dot(point-camera.Eye,-camera.ViewDirection)-q.ViewDepth;bool self=Vector3.Dot(q.World-origin,direction)>2*thickness;
                if(!bracket&&!coarseFound&&previousFront&&p.Valid&&q.Valid&&px==q.X&&py==q.Y&&delta>=0&&self)
                {bracket=true;lo=previousDistance;hi=distance;sceneViewDepth=q.ViewDepth;sceneWorld=q.World;bx=q.X;by=q.Y;}
                if(!coarseFound&&p.Valid&&q.Valid&&self&&delta>=0&&delta<=thickness){coarseFound=true;coarseDistance=distance;coarseUv=p.Uv;}
                previousDistance=distance;px=q.X;py=q.Y;previousFront=p.Valid&&q.Valid&&delta<0;
            }
            bool alive=bracket;
            for(int j=0;j<refinements;j++)
            {
                float mid=(lo+hi)*.5f;var m=SfxProject(origin+direction*mid,camera);var texel=Surface(m.Uv);alive=alive&&m.Valid&&texel.X==bx&&texel.Y==by;
                bool front=Vector3.Dot(origin+direction*mid-camera.Eye,-camera.ViewDirection)<sceneViewDepth;
                if(alive){if(front)lo=mid;else hi=mid;}
            }
            var f=SfxProject(origin+direction*hi,camera);var fq=Surface(f.Uv);float fDelta=Vector3.Dot(origin+direction*hi-camera.Eye,-camera.ViewDirection)-sceneViewDepth;
            bool fine=alive&&f.Valid&&fq.X==bx&&fq.Y==by&&Vector3.Dot(sceneWorld-origin,direction)>2*thickness&&fDelta>=0&&fDelta<=thickness&&(!coarseFound||hi<coarseDistance);
            if(fine||coarseFound){var uv=fine?f.Uv:coarseUv;float d=fine?hi:coarseDistance;float edge=Math.Clamp(MathF.Min(MathF.Min(uv.X,uv.Y),MathF.Min(1-uv.X,1-uv.Y))*10,0,1);int o=i*4;output[o]=uv.X;output[o+1]=uv.Y;output[o+2]=d;output[o+3]=MathF.Pow(1-.08f/maxRoughness,2)*Math.Clamp(1-d/maxDistance,0,1)*edge;}
        }
        return output;
    }
    private static void QualityNpotGpu(RenderAuthoringJob job,PipelineDevelopmentSession session,RenderSceneFrame scene,RenderPipelineSettings settings,RenderPipelineShaderPaths effects,PipelineReport report)
    {
        var baseExtent=new ScreenDepthExtent(13,7);RenderStorageBuffer[] levels=[];
        RenderShaderDefinition branchDefinition=null!;RenderShaderParameter<ShaderFloat> enabled=null!;
        RenderColor Compose(RenderAuthoringComposer c,bool invalid=false)
        {
            c.Material("plane",SfxMaterial(true));c.Material("target",SfxMaterial(target:true));var forward=c.Forward("scene","world","view");
            var branch=new RenderShaderBuilder(RenderShaderKind.Compute);enabled=branch.Uniform("enabled",0f);var bg=branch.Graph;var buv=bg.Input<ShaderFloat2>("uv");
            var sampled=bg.SampleDepthWhen(branch.Depth("selectedDepth",forward.Depth),buv,bg.Less(bg.Constant(0f),enabled.Expression),bg.Constant(1f));branchDefinition=branch.Build("conditionalDepth",bg.Compose(bg.Broadcast(sampled),bg.Constant(1f)));
            c.Compute("branch-depth",c.Resources.StorageBuffer("branch-depth",RenderBufferExtent.Render),branchDefinition);
            levels=DepthHierarchyCompose(c,forward,baseExtent,5,synthetic:true,invalid:invalid);
            var output=c.Resources.StorageBuffer("npot-read",new(17,11));var b=new RenderShaderBuilder(RenderShaderKind.Compute);var range=ScreenDepthHierarchy.Sample(b.Graph,b.Buffer("level",levels[2],TextureFilter.Nearest),b.Graph.Input<ShaderFloat2>("uv"),baseExtent,2);c.Compute("npot-read",output,b.Build("npotRead",range.Record));
            // Make the declaration reachable from the selected output.
            var show=new RenderShaderBuilder();var g=show.Graph;var uv=g.Input<ShaderFloat2>("uv");var data=g.Sample(show.Buffer("data",output,TextureFilter.Nearest),uv,g.Constant(0f));
            g.RegisterNative(new("depthColor",ShaderValueType.Float4,ShaderSemantic.LinearColor,[new("v",ShaderValueType.Float4)],"float4(v.xxx,1)",[ShaderStage.Compute],[]));
            return c.Color("npot-color",forward.Color,show.Build("npotColor",g.Call<ShaderFloat4>("depthColor",null,ShaderValue.From(data))));
        }
        var applied=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>Compose(c),RenderTargetProfile.WindowsLight);Check("quality-npot-public-apply",applied.Applied,applied.Diagnostics.FirstOrDefault()?.Code??"Applied");if(applied.Application?.PreviousTeardown is{}old)report.Teardowns.Add(old);
        var values=DepthHierarchySyntheticDepth(baseExtent);DepthHierarchyCompare("quality-npot",values,baseExtent,levels,session.ReadPipelineTensor);Close("quality-npot-grouped-sampling",DepthHierarchySampleOracle(values,baseExtent,2,new(17,11)),session.ReadPipelineTensor("user-buffer-npot-read"));
        var product=session.ExportColorPipeline().ShaderPackage("user-branch-depth");var spirv=File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(product.PackagePath)!,"post.comp.spv"));
        var proof=InspectConditionalDepthFetch(spirv,5);Check("quality-conditional-spirv-fetch-guard",PostShaderPackage.Hash(spirv)==product.Manifest.BinarySha256&&proof.Valid,proof.Detail+"; fetch="+proof.ImageFetches+"; guarded="+proof.GuardedFetches+"; handleLoads="+proof.TextureHandleLoads);
        Check("quality-conditional-gpu-false",session.ReadPipelineTensor("user-buffer-branch-depth").All(v=>v==1f),"A disabled GPU Depth fetch returns background one.");
        job.SetParameters(session,session.Revision,"branch-depth",branchDefinition.WithParameter(enabled,1f));session.Capture(scene.ToForwardFrameInput());var depths=session.ReadPipelineTensor("user-buffer-branch-depth");
        Check("quality-conditional-gpu-true",Enumerable.Range(0,QualityWidth*QualityHeight).Count(i=>depths[i*4]<1)>8&&Enumerable.Range(0,QualityWidth*QualityHeight).All(i=>depths[i*4]==depths[i*4+1]&&depths[i*4]==depths[i*4+2]&&depths[i*4+3]==1),"Enabling the same compiled shader reads the actual visible Depth.");
        var stable=session.Capture(scene.ToForwardFrameInput()).ColorRgba;long revision=session.Revision;var bad=job.TryApply(session,revision,scene,"world",settings,effects,c=>Compose(c,true),RenderTargetProfile.WindowsLight);
        Check("quality-invalid-depth-retains",!bad.Applied&&session.Revision==revision&&session.Capture(scene.ToForwardFrameInput()).ColorRgba.SequenceEqual(stable),bad.Diagnostics.FirstOrDefault()?.Code??"Rejected");if(bad.Application?.CandidateTeardown is{}failed)report.Teardowns.Add(failed);
    }
}
