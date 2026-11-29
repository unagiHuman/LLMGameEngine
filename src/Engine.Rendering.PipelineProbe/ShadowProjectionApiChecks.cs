using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;

namespace Engine.Rendering.PipelineProbe;

/// <summary>Bounded CPU checks for immutable Shadow values and frame bindings. No Cook or GPU.</summary>
internal static class ShadowProjectionApiChecks
{
    internal static PipelineCheck[] Run()
    {
        var checks=new List<PipelineCheck>();
        void Check(string name,bool passed,string detail)
        {checks.Add(new("shadow-projection-api-"+name,passed,detail));if(!passed)throw new RenderContractException("SHADOW_PROJECTION_API_VERIFY_"+name);}
        void Reject(string name,string code,Action action)
        {try{action();}catch(RenderContractException error){Check(name,error.Code==code,error.Message);return;}Check(name,false,"Invalid values were accepted.");}
        var sun=RenderLight.Directional("sun",Vector3.UnitZ,Vector3.One,2,true);
        var vp=Matrix4x4.CreateScale(.5f,.5f,-.25f)*Matrix4x4.CreateTranslation(0,0,.5f);
        var single=new RenderDirectionalShadow("sunMaps","world",sun,vp,64,.001f,0);
        var next=single.WithProjection(vp*Matrix4x4.CreateTranslation(.125f,0,0),.004f,1);
        Check("single-values",single.HasSameLayout(next)&&next.ViewProjection.M41==.125f&&next.DepthBias==.004f&&next.PcfRadius==1&&single.ViewProjection==vp&&single.PcfRadius==0,"New VP/Bias/PCF retain layout and leave the original declaration immutable.");
        Check("single-owned-roundtrip",RenderDirectionalShadow.ParseJson(next.ToJson()).ContentSha256==next.ContentSha256&&next.ContentSha256!=single.ContentSha256,"Updated values use the existing schema1 and full content identity.");
        Check("single-noop-hash",single.WithProjection(vp).ContentSha256==single.ContentSha256,"An unchanged projection preserves the original canonical declaration/hash.");
        Check("null-layout",!single.HasSameLayout(null),"A null declaration cannot reuse the producer layout.");
        Check("owner-layout",!single.HasSameLayout(new("other","world",sun,vp,64))&&!single.HasSameLayout(new("sunMaps","other",sun,vp,64)),"Producer and Scene IDs are fixed.");
        var secondLight=RenderLight.Directional("otherSun",Vector3.UnitZ,Vector3.One,2,true);
        var turned=RenderLight.Directional("sun",Vector3.UnitX,Vector3.One,2,true);
        var turnedVp=Matrix4x4.CreateLookAt(new(4,0,0),Vector3.Zero,Vector3.UnitY)*Matrix4x4.CreateOrthographic(8,8,.1f,20);
        Check("light-layout",!single.HasSameLayout(new("sunMaps","world",secondLight,vp,64))&&!single.HasSameLayout(new("sunMaps","world",turned,turnedVp,64)),"Light ID and exact light direction are fixed independently of projection values.");
        Check("size-layout",!single.HasSameLayout(new("sunMaps","world",sun,vp,80)),"Image size changes require a candidate.");
        Reject("single-bias-range","RENDER_SHADOW_SAMPLING",()=>single.WithProjection(vp,-.01f));
        Reject("single-bias-nan","RENDER_SHADOW_SAMPLING",()=>single.WithProjection(vp,float.NaN));
        Reject("single-pcf-range","RENDER_SHADOW_SAMPLING",()=>single.WithProjection(vp,pcfRadius:2));
        Reject("single-invalid-projection","RENDER_SHADOW_PROJECTION",()=>single.WithProjection(default));
        Reject("single-cascade-helper","RENDER_SHADOW_VALUES_MODE",()=>single.WithCascades(ForwardCamera.Patch,[new("map",vp,64,.1f,20)]));
        Reject("single-refit-helper","RENDER_SHADOW_VALUES_MODE",()=>single.Refit(ForwardCamera.Game));

        var camera=ForwardCamera.Create(new(4,3,6),Vector3.Zero,new(5,9,4),Vector3.Zero);
        var fit=RenderShadowCascadeFitting.Fit("sunMaps","world",sun,camera,.1f,[4,12,30],[64,80,128],7,.2f);
        var authored=fit.Cascades.Select((m,i)=>m with{Id="authored"+i,DepthBias=.002f+i*.001f,PcfRadius=i%2}).ToArray();
        var cascaded=new RenderDirectionalShadow("sunMaps","world",sun,camera,authored,.2f);
        var maps=cascaded.Cascades;
        maps[0]=maps[0] with{FarDepth=5,DepthBias=.004f,PcfRadius=1};maps[1]=maps[1] with{NearDepth=5,FarDepth=15};maps[2]=maps[2] with{NearDepth=15};
        var changed=cascaded.WithCascades(camera,maps,.3f);
        Check("cascade-values",cascaded.HasSameLayout(changed)&&changed.Cascades[0].FarDepth==5&&changed.Cascades[1].FarDepth==15&&changed.BlendFraction==.3f&&cascaded.Cascades[0].FarDepth==4,"Intervals/Bias/PCF/blend are values; old intervals remain unchanged.");
        Check("cascade-owned-roundtrip",RenderDirectionalShadow.ParseJson(changed.ToJson()).ContentSha256==changed.ContentSha256&&changed.ContentSha256!=cascaded.ContentSha256,"Updated cascades retain the existing schema2 and exact owned values.");
        Check("cascade-noop-hash",cascaded.WithCascades(cascaded.SelectionView,cascaded.Cascades).ContentSha256==cascaded.ContentSha256,"No-update canonical bytes/hash remain identical.");
        Check("mode-layout",!single.HasSameLayout(new("sunMaps","world",sun,ForwardCamera.Patch,[new("sunMaps",vp,64,.1f,20)],0)),"Single-map legacy and one-map Cascade modes use different ABIs.");
        Reject("cascade-single-helper","RENDER_SHADOW_VALUES_MODE",()=>cascaded.WithProjection(vp));
        var wide=cascaded.WithCascades(camera,cascaded.Cascades.Select((m,i)=>m with{PcfRadius=i==0?2:RenderDirectionalShadow.MaximumCascadePcfRadius}).ToArray());
        Check("cascade-wide-pcf",wide.Cascades[0].PcfRadius==2&&wide.Cascades[2].PcfRadius==RenderDirectionalShadow.MaximumCascadePcfRadius&&RenderDirectionalShadow.ParseJson(wide.ToJson()).ContentSha256==wide.ContentSha256,"Cascaded maps accept and round-trip radius 2 to the maximum.");
        Reject("cascade-pcf-range","RENDER_SHADOW_SAMPLING",()=>cascaded.WithCascades(camera,cascaded.Cascades.Select(m=>m with{PcfRadius=RenderDirectionalShadow.MaximumCascadePcfRadius+1}).ToArray()));
        Check("forward-cascade-wide-pcf",ForwardLightShadow.DirectionalCascades([6f,16f,42f],2048,pcfRadius:2).MapSize==2048,"DirectionalCascades accepts the Three.js PCFSoft-style radius 2.");
        Reject("forward-cascade-pcf-range","FORWARD_DIRECTIONAL_CASCADE_SETTINGS",()=>ForwardLightShadow.DirectionalCascades([6f,16f,42f],2048,pcfRadius:RenderDirectionalShadow.MaximumCascadePcfRadius+1));
        Reject("cascade-count","RENDER_SHADOW_VALUES_LAYOUT",()=>cascaded.WithCascades(camera,cascaded.Cascades[..2]));
        var renamed=cascaded.Cascades;renamed[1]=renamed[1] with{Id="renamed"};
        Reject("cascade-map-id","RENDER_SHADOW_VALUES_LAYOUT",()=>cascaded.WithCascades(camera,renamed));
        var resized=cascaded.Cascades;resized[1]=resized[1] with{Size=96};
        Reject("cascade-size","RENDER_SHADOW_VALUES_LAYOUT",()=>cascaded.WithCascades(camera,resized));
        var swapped=cascaded.Cascades;swapped[0]=swapped[0] with{Id="authored1"};swapped[1]=swapped[1] with{Id="authored0"};
        Reject("cascade-order","RENDER_SHADOW_VALUES_LAYOUT",()=>cascaded.WithCascades(camera,swapped));
        var gap=cascaded.Cascades;gap[1]=gap[1] with{NearDepth=4.1f};
        Reject("cascade-gap","RENDER_SHADOW_CASCADE_SPLITS",()=>cascaded.WithCascades(camera,gap));
        Reject("cascade-nonrigid-selection","RENDER_SHADOW_CASCADE_VIEW",()=>cascaded.WithCascades(Matrix4x4.CreateScale(2),cascaded.Cascades));
        Reject("cascade-blend-range","RENDER_SHADOW_CASCADE_BLEND",()=>cascaded.WithCascades(camera,cascaded.Cascades,.6f));
        var movedCamera=ForwardCamera.Create(new(4.5f,3.25f,6),new(.25f,0,.5f),new(5,9,4),Vector3.Zero);
        var refitted=cascaded.Refit(movedCamera,7);
        Check("refit-camera",refitted.MatchesSelectionView(movedCamera)&&!refitted.MatchesSelectionView(camera)&&refitted.HasSameLayout(cascaded)&&refitted.ContentSha256!=cascaded.ContentSha256,"Translation and rotation explicitly replace captured selection and projections while reusing the map layout.");
        Check("refit-authored-values",refitted.Cascades.Select(m=>(m.Id,m.Size,m.NearDepth,m.FarDepth,m.DepthBias,m.PcfRadius)).SequenceEqual(cascaded.Cascades.Select(m=>(m.Id,m.Size,m.NearDepth,m.FarDepth,m.DepthBias,m.PcfRadius)))&&refitted.BlendFraction==cascaded.BlendFraction&&refitted.DirectionToLight==cascaded.DirectionToLight,"Refit preserves custom IDs, NPOT sizes, individual sampling values, intervals, blend and exact light direction.");
        Reject("refit-coverage-budget","RENDER_SHADOW_CASCADE_FIT_ARGUMENT",()=>cascaded.Refit(movedCamera,0));
        var callerCopy=changed.Cascades;callerCopy[0]=callerCopy[0] with{DepthBias=.9f};
        Check("cascade-owner-copy",changed.Cascades[0].DepthBias==.004f,"Returned arrays cannot mutate updated immutable values.");

        var binding=new MaterialProgramBinding("shadowMaterial",new Dictionary<string,float[]>{{"amount",[.75f]}},lighting:new RenderLighting([sun]),
            shadows:new Dictionary<string,RenderDirectionalShadow>{{"sunDepth",cascaded}});
        var frame=Frame(binding,camera);var updated=frame.WithDirectionalShadowValues(changed);
        var oldInput=frame.ToForwardFrameInput();var newInput=updated.ToForwardFrameInput();
        var oldBinding=oldInput.Scene.Materials[0].ProgramBinding!;var newBinding=newInput.Scene.Materials[0].ProgramBinding!;
        Check("frame-binding-values",newBinding.Shadows["sunDepth"].ContentSha256==changed.ContentSha256&&oldBinding.Shadows["sunDepth"].ContentSha256==cascaded.ContentSha256&&newBinding.ContentSha256!=oldBinding.ContentSha256,"Explicit material binding is re-owned consistently; original frame and full identity remain immutable.");
        Check("frame-other-values",oldInput.Binding==newInput.Binding&&oldInput.Scene.Camera==newInput.Scene.Camera&&oldInput.Scene.Instances.SequenceEqual(newInput.Scene.Instances)&&newBinding.Lighting?.ContentSha256==oldBinding.Lighting?.ContentSha256&&newBinding.Uniforms["amount"].SequenceEqual(oldBinding.Uniforms["amount"]),"Frame update preserves Simulation identity, Camera, instances, lighting and ordinary uniform values.");
        Check("frame-values-revision",updated.AuthoringRevision==frame.AuthoringRevision+1&&updated.ChangeImpact==RenderSceneChangeImpact.Values,"Only the authoring value revision changes.");
        Check("frame-noop",ReferenceEquals(updated,updated.WithDirectionalShadowValues(changed)),"A declaration with the exact current hash is a CPU-frame no-op.");
        Check("frame-library-default",NoExplicitBindingsUnchanged(camera,changed),"Frames without explicit Shadow bindings remain valid for library defaults.");
        Reject("frame-layout","RENDER_SHADOW_VALUES_LAYOUT",()=>frame.WithDirectionalShadowValues(next));
        var other=new RenderDirectionalShadow("otherMaps","world",sun,camera,cascaded.Cascades,.2f);
        Reject("frame-owner-id","RENDER_SHADOW_VALUES_LAYOUT",()=>frame.WithDirectionalShadowValues(other));
        var mixed=Frame(binding,camera,true,changed);
        Reject("frame-inconsistent-bindings","RENDER_SHADOW_VALUES_BINDINGS",()=>mixed.WithDirectionalShadowValues(refitted));
        return checks.ToArray();
    }

    private static bool NoExplicitBindingsUnchanged(ForwardCamera camera,RenderDirectionalShadow values)
    {var frame=Frame(null,camera);return ReferenceEquals(frame,frame.WithDirectionalShadowValues(values));}

    private static RenderSceneFrame Frame(MaterialProgramBinding? binding,ForwardCamera camera,bool mixed=false,RenderDirectionalShadow? second=null)
    {
        var builder=new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("quad")).AddOpaqueMaterial("material",Vector4.One)
            .AddInstance("quad-instance","quad","material",Matrix4x4.Identity,1).AddCamera("view",camera);
        if(binding is not null)builder.BindMaterialProgram("material",binding);
        if(mixed)
        {
            var secondBinding=binding!.WithShadows(new Dictionary<string,RenderDirectionalShadow>{{"sunDepth",second!}});
            builder.AddOpaqueMaterial("second",Vector4.One).BindMaterialProgram("second",secondBinding);
        }
        const string state="shadow-projection-values";string hash=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(state)));
        return builder.BuildFrame(new("shadow-projection",new string('0',64),state,hash,new string('0',64),0,1,1),"view",shadowEnabled:false);
    }
}
