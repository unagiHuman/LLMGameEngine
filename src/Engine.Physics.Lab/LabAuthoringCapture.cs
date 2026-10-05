using Engine.Development;
using Engine.Rendering;

namespace Engine.Physics.Lab;

internal sealed class LabCaptureExchangeException(Exception cause,bool uncertain):Exception(cause.Message,cause)
{internal bool Uncertain=>uncertain;}
internal readonly record struct LabCapturedPixels(byte[] Rgba,byte[] Bgra);

/// <summary>Native success is the last fallible boundary before publishing a complete Lab candidate.</summary>
internal static class LabAuthoringCapture
{
    internal static LabCapturedPixels Apply(LabSession owner,Action<LabSession> action,LabView view,
        Func<ForwardFrameInput,IDevelopmentCaptureCandidate> prepare)
    {
        var candidate=owner.Fork();action(candidate);_ = candidate.Save();var frame=view.Initial(candidate);
        IDevelopmentCaptureCandidate? lease=null;bool sharedTouched=false,commitAttempted=false,teardownFailed=false;
        try
        {
            lease=prepare(frame);sharedTouched=!lease.Isolated;var captured=lease.Capture();
            if(captured.Length!=256*256*4)throw new InvalidDataException("LAB_CAPTURE_PIXEL_COUNT");var rgba=captured.ToArray();
            var bgra=new byte[rgba.Length];for(int i=0;i<rgba.Length;i+=4){bgra[i]=rgba[i+2];bgra[i+1]=rgba[i+1];bgra[i+2]=rgba[i];bgra[i+3]=rgba[i+3];}
            commitAttempted=true;lease.Commit();lease.Dispose();lease=null;
            owner.Adopt(candidate);return new(rgba,bgra);
        }
        catch(Exception error)
        {
            if(lease is not null)try{lease.Dispose();}catch{teardownFailed=true;}
            throw new LabCaptureExchangeException(error,sharedTouched||commitAttempted||teardownFailed);
        }
    }
}
