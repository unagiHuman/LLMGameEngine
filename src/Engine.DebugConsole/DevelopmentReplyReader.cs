using System.Buffers.Binary;
using Engine.Gameplay;
using Engine.Gameplay.Development;

namespace Engine.DebugConsole;

/// <summary>One persistent block buffer for JSONL and framed binary replies; preserves coalesced next messages.</summary>
internal sealed class DevelopmentReplyReader(Stream stream)
{
    private readonly byte[] buffer=new byte[65536];
    private int offset,count;
    private async Task Fill()
    {if(offset<count)return;offset=0;count=await stream.ReadAsync(buffer);}
    internal async Task<byte[]> ReadJson(string? failedRaw=null)
    {
        using var data=new MemoryStream();
        try
        {
            while(true)
            {
                await Fill();if(count==0)throw new GameException(data.Length==0?"DEV_CONSOLE_EOF":"DEV_CONSOLE_PARTIAL_EOF");
                int end=Array.IndexOf(buffer,(byte)10,offset,count-offset);int bytes=end<0?count-offset:end-offset;
                if(data.Length+bytes>DevelopmentFormat.MaximumBytes)throw new GameException("DEV_CONSOLE_REPLY_SIZE");
                data.Write(buffer,offset,bytes);offset+=bytes;if(end>=0){offset++;return data.ToArray();}
            }
        }
        catch{SaveFailure(failedRaw,data);throw;}
    }
    private async Task<byte[]> Exact(int bytes,MemoryStream trace,bool record=true)
    {
        byte[] result=new byte[bytes];int received=0;
        try
        {
            while(received<bytes)
            {
                await Fill();if(count==0)throw new GameException("DEV_CONSOLE_PARTIAL_EOF");
                int take=Math.Min(bytes-received,count-offset);buffer.AsSpan(offset,take).CopyTo(result.AsSpan(received));offset+=take;received+=take;
            }
            if(record)trace.Write(result);return result;
        }
        catch{trace.Write(result.AsSpan(0,received));throw;}
    }
    internal async Task<(DevPreviewReply Reply,byte[] Metadata,int WireBytes)> ReadBinary(string? failedRaw=null)
    {
        using var trace=new MemoryStream();
        try
        {
            byte[] prefix=await Exact(DevelopmentPreviewWire.HeaderBytes,trace);
            if(!prefix.AsSpan(0,8).SequenceEqual(DevelopmentPreviewWire.Magic))throw new GameException("DEV_BINARY_MAGIC");
            int metadataBytes=BinaryPrimitives.ReadInt32LittleEndian(prefix.AsSpan(8)),colorBytes=BinaryPrimitives.ReadInt32LittleEndian(prefix.AsSpan(12));
            if(metadataBytes is<1 or>DevelopmentPreviewWire.MaximumMetadataBytes||colorBytes is<0 or>DevelopmentPreviewWire.MaximumColorBytes)throw new GameException("DEV_BINARY_BOUNDS");
            byte[] metadata=await Exact(metadataBytes,trace);var reply=DevelopmentFormat.Parse(metadata,DevelopmentJson.Default.DevPreviewReply);
            var frame=reply.Frame;int expected=0;
            if(frame is not null)
            {if(frame.Width is<1 or>512||frame.Height is<1 or>512||frame.ColorRgbaBase64!="")throw new GameException("DEV_BINARY_FRAME");expected=checked(frame.Width*frame.Height*4);}
            if(colorBytes!=expected)throw new GameException("DEV_BINARY_COLOR_SIZE");
            byte[] color=await Exact(colorBytes,trace,false);
            if(frame is not null)reply=reply with{Frame=frame with{ColorRgbaBytes=color}};
            return(reply,metadata,checked(DevelopmentPreviewWire.HeaderBytes+metadataBytes+colorBytes));
        }
        catch{SaveFailure(failedRaw,trace);throw;}
    }
    private static void SaveFailure(string? file,MemoryStream data)
    {if(file is not null)File.WriteAllBytes(file,data.ToArray());}
}
