using Engine.Gameplay;
using Engine.Gameplay.Development;

namespace Engine.DebugConsole;

/// <summary>Private accepted pixels never escape. Owned exports are materialized only on demand.</summary>
internal sealed class DevelopmentPreviewStore
{
    private readonly object gate=new();
    private DevPreviewReply? metadata,exported;
    private byte[] color=[];
    internal DevPreviewReply? Metadata {get{lock(gate)return metadata;}}
    internal DevPreviewReply? Export
    {
        get
        {
            lock(gate)
            {
                if(metadata is null)return null;
                return exported??=metadata with
                {
                    Frame=metadata.Frame is{} frame?frame with{Passes=[..frame.Passes],ColorRgbaBytes=frame.ColorRgbaBase64==""?color.ToArray():null}:null,
                    Timings=[..metadata.Timings]
                };
            }
        }
    }
    internal void PublishValidated(DevPreviewReply reply)
    {
        lock(gate)
        {
            if(reply.Frame?.ColorRgbaBytes is{} raw)
            {
                if(reply.Frame.ColorRgbaBase64!=""||raw.Length!=checked(reply.Frame.Width*reply.Frame.Height*4))throw new GameException("DEV_PREVIEW_STORE_COLOR");
                if(color.Length!=raw.Length)color=new byte[raw.Length];
                raw.CopyTo(color,0);
                reply=reply with{Frame=reply.Frame with{ColorRgbaBytes=null}};
            }
            metadata=reply;exported=null;
        }
    }
    internal void CopyColorTo(DevPreviewReply expected,Span<byte> destination)
    {
        lock(gate)
        {
            if(!ReferenceEquals(metadata,expected)||metadata.Frame is not{} frame||frame.ColorRgbaBase64!=""||destination.Length!=color.Length)
                throw new GameException("DEV_PREVIEW_STORE_FRONTIER");
            color.CopyTo(destination);
        }
    }
    internal void Clear(){lock(gate){metadata=exported=null;}}
}
