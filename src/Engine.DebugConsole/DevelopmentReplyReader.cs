using System.Buffers.Binary;
using Engine.Gameplay;
using Engine.Gameplay.Development;

namespace Engine.DebugConsole;

/// <summary>One persistent block buffer for JSONL and framed binary replies; preserves coalesced next messages.</summary>
internal sealed class DevelopmentReplyReader(Stream stream)
{
    private readonly byte[] buffer=new byte[65536];
    private readonly byte[] prefix=new byte[DevelopmentPreviewWire.HeaderBytes],metadata=new byte[DevelopmentPreviewWire.MaximumMetadataBytes];
    private byte[] color=[];
    private int prefixReceived,metadataReceived,colorReceived;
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
    private async Task Exact(Memory<byte> destination,int section)
    {
        int received=0;
        while(received<destination.Length)
        {
            await Fill();if(count==0)throw new GameException("DEV_CONSOLE_PARTIAL_EOF");
            int take=Math.Min(destination.Length-received,count-offset);buffer.AsMemory(offset,take).CopyTo(destination[received..]);offset+=take;received+=take;
            if(section==0)prefixReceived=received;else if(section==1)metadataReceived=received;else colorReceived=received;
        }
    }
    // Owned compatibility result: callers may retain or mutate it across subsequent reads.
    internal async Task<(DevPreviewReply Reply,byte[] Metadata,int WireBytes)> ReadBinary(string? failedRaw=null)
    {
        var borrowed=await ReadBinaryBuffered(failedRaw);
        var reply=borrowed.Reply;
        if(reply.Frame is{} frame)reply=reply with{Frame=frame with{ColorRgbaBytes=frame.ColorRgbaBytes!.ToArray()}};
        return(reply,borrowed.Metadata.ToArray(),borrowed.WireBytes);
    }
    // Private workspace is valid only until the next read. The Client validates, saves metadata,
    // and copies a successful color into its private publication store before starting another read.
    internal async Task<(DevPreviewReply Reply,ReadOnlyMemory<byte> Metadata,int WireBytes)> ReadBinaryBuffered(string? failedRaw=null)
    {
        prefixReceived=metadataReceived=colorReceived=0;
        try
        {
            await Exact(prefix,0);
            if(!prefix.AsSpan(0,8).SequenceEqual(DevelopmentPreviewWire.Magic))throw new GameException("DEV_BINARY_MAGIC");
            int metadataBytes=BinaryPrimitives.ReadInt32LittleEndian(prefix.AsSpan(8)),colorBytes=BinaryPrimitives.ReadInt32LittleEndian(prefix.AsSpan(12));
            if(metadataBytes is<1 or>DevelopmentPreviewWire.MaximumMetadataBytes||colorBytes is<0 or>DevelopmentPreviewWire.MaximumColorBytes)throw new GameException("DEV_BINARY_BOUNDS");
            await Exact(metadata.AsMemory(0,metadataBytes),1);var reply=DevelopmentFormat.Parse(metadata.AsMemory(0,metadataBytes),DevelopmentJson.Default.DevPreviewReply);
            var frame=reply.Frame;int expected=0;
            if(frame is not null)
            {if(frame.Width is<1 or>512||frame.Height is<1 or>512||frame.ColorRgbaBase64!="")throw new GameException("DEV_BINARY_FRAME");expected=checked(frame.Width*frame.Height*4);}
            if(colorBytes!=expected)throw new GameException("DEV_BINARY_COLOR_SIZE");
            if(color.Length!=colorBytes)color=new byte[colorBytes];
            await Exact(color,2);
            if(frame is not null)reply=reply with{Frame=frame with{ColorRgbaBytes=color}};
            return(reply,metadata.AsMemory(0,metadataBytes),checked(DevelopmentPreviewWire.HeaderBytes+metadataBytes+colorBytes));
        }
        catch
        {
            if(failedRaw is not null)
            {using var trace=File.Create(failedRaw);trace.Write(prefix.AsSpan(0,prefixReceived));trace.Write(metadata.AsSpan(0,metadataReceived));trace.Write(color.AsSpan(0,colorReceived));}
            throw;
        }
    }
    private static void SaveFailure(string? file,MemoryStream data)
    {if(file is not null)File.WriteAllBytes(file,data.ToArray());}
}
