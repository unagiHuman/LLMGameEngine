using System.Buffers.Binary;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static class DevelopmentPipelinePackageChecks
{
    public static int VerifyGpu(byte[] payload)
    {
        int count=0;
        void Check(bool value){if(!value)throw new RenderContractException("DEV_PIPELINE_GPU_VERIFY_"+count);count++;}
        var package=DevelopmentPipelinePackage.Load(payload);var input=PipelineDemoScene.Create(new string('a',64),.4f);
        var renderer=package.CreateRenderer();
        try
        {
            var full=renderer.CapturePipelineDevelopment(input);int pixels=package.Settings.OutputWidth*package.Settings.OutputHeight;
            Check(full.ColorRgba.Length==pixels*4&&full.Depth.Length==pixels&&full.ObjectIds.Length==pixels);
            Check(full.Depth.Any(d=>d<1)&&full.Depth.All(d=>float.IsFinite(d)&&d is >=0 and <=1));
            Check(full.ObjectIds.Any(id=>id>0)&&full.ObjectIds.All(id=>id==0||full.Objects.Any(o=>o.ObjectId==id)));
            Check(full.ShadowDepth.Any(d=>d<1)&&full.ShadowDepth.All(d=>float.IsFinite(d)&&d is >=0 and <=1));
            Check(full.Graph.Passes.Any(p=>p.Id=="diagnostic-copy-pass")&&full.ExecutedBarriers.Any(b=>b.Plan.ResourceId=="depth"&&b.Plan.NextAccess=="transfer-read"));
            Check(full.NativeBindings.Length==input.Scene.Meshes.Length+input.Scene.Materials.Length);
            var independent=renderer.CapturePipeline(input);Check(independent.ColorRgba.AsSpan().SequenceEqual(full.ColorRgba));
            var preview=renderer.CapturePipelineDevelopmentPreview(input);Check(preview.ColorRgba.AsSpan().SequenceEqual(full.ColorRgba));
            Check(preview.Readback.Copies.Length==1&&preview.Readback.Copies[0].ResourceId=="output"&&preview.Readback.HostMappedBytes==(ulong)pixels*4);
            var resumed=renderer.CapturePipelineDevelopment(input);Check(resumed.ColorRgba.AsSpan().SequenceEqual(full.ColorRgba)&&resumed.Depth.AsSpan().SequenceEqual(full.Depth)&&resumed.ObjectIds.AsSpan().SequenceEqual(full.ObjectIds)&&resumed.ShadowDepth.AsSpan().SequenceEqual(full.ShadowDepth));
            Check(renderer.LastReadbackObservation()!.Copies.Select(c=>c.ResourceId).SequenceEqual(new[]{"output","depth","objectId","shadow"}));
            Check(resumed.Binding==input.Binding&&resumed.Resources.SubmittedSerial==resumed.Resources.CompletedSerial);
        }
        finally{renderer.Dispose();}
        Check(renderer.Resources().Live==0&&renderer.Resources().AllocationBytes==0&&!renderer.Resources().Poisoned);return count;
    }
    public static int Verify(byte[] payload)
    {
        int count=0;
        void Check(bool value){if(!value)throw new RenderContractException("DEV_PIPELINE_PACKAGE_VERIFY");count++;}
        void Reject(byte[] bytes){try{_ =DevelopmentPipelinePackage.Load(bytes);}catch(RenderContractException){count++;return;}throw new RenderContractException("DEV_PIPELINE_PACKAGE_ACCEPTED_INVALID");}
        var package=DevelopmentPipelinePackage.Load(payload);Check(package.PayloadSha256==PostShaderPackage.Hash(payload));Check(RenderMath.Hash(package.MaterialCacheKey));Check(package.PostCacheKey is null||RenderMath.Hash(package.PostCacheKey));
        Check(package.Settings.RenderWidth==package.Settings.OutputWidth&&package.Settings.RenderHeight==package.Settings.OutputHeight);
        byte[] source=payload.ToArray();var owned=DevelopmentPipelinePackage.Load(source);Array.Fill(source,(byte)0);Check(owned.PayloadSha256==package.PayloadSha256&&owned.MaterialCacheKey==package.MaterialCacheKey&&owned.Settings==package.Settings);
        Reject([]);Reject(new byte[DevelopmentPipelinePackage.MaximumBytes+1]);Reject(payload[..^1]);Reject(payload.Concat(new byte[]{0}).ToArray());
        byte[] invalid=payload.ToArray();invalid[0]^=1;Reject(invalid);
        invalid=payload.ToArray();BinaryPrimitives.WriteInt32LittleEndian(invalid.AsSpan(4),int.MaxValue);Reject(invalid);
        int settingBytes=BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(4));int countAt=8+settingBytes;
        invalid=payload.ToArray();BinaryPrimitives.WriteInt32LittleEndian(invalid.AsSpan(countAt),int.MaxValue);Reject(invalid);
        int nameAt=countAt+4;int firstNameLength=BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(nameAt));
        invalid=payload.ToArray();invalid[nameAt+2]=(byte)'.';Reject(invalid);
        invalid=payload.ToArray();BinaryPrimitives.WriteInt32LittleEndian(invalid.AsSpan(nameAt+2+firstNameLength),int.MaxValue);Reject(invalid);
        // Corrupt an IR while retaining framing: the existing package hash/source checks must still execute.
        int at=nameAt;
        while(at<payload.Length)
        {
            int length=BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(at));string name=Encoding.UTF8.GetString(payload,at+2,length);at+=2+length;
            int bytes=BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(at));at+=4;
            if(name=="material/fragment.ir.json"){invalid=payload.ToArray();invalid[at+bytes/2]^=1;Reject(invalid);break;}
            at+=bytes;
        }
        Check(at<payload.Length);return count;
    }
}
