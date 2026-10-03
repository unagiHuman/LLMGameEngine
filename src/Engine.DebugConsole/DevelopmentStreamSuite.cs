using System.Buffers.Binary;
using System.Text.Json;
using Engine.Gameplay;
using Engine.Gameplay.Development;

namespace Engine.DebugConsole;

internal sealed record DevelopmentStreamReport(string Status,int ProcessId,GameCheck[] Checks,string Scope);
internal static class DevelopmentStreamSuite
{
    internal static int Run(string[] args)
    {
        string directory=args[Array.IndexOf(args,"--output")+1];GameFormat.NewDirectory(directory);var checks=new List<GameCheck>();
        void Check(string name,bool passed){checks.Add(new(name,passed,"Bounded framing control; not gameplay or actual GPU evidence."));if(!passed)throw new GameException("DEV_STREAM_"+name);}
        async Task Execute()
        {
            var reply=new DevPreviewReply(1,1,Guid.NewGuid().ToString("D"),1,"ok",null,Environment.ProcessId,new('0',64),new('0',40),new('0',64),new('0',64),null!,new(null!,1,1,"",[]),[]);
            byte[] metadata=JsonSerializer.SerializeToUtf8Bytes(reply,DevelopmentJson.Default.DevPreviewReply),color=[10,0,255,13];
            byte[] Packet(int bytes=4){byte[] value=new byte[16+metadata.Length+color.Length];DevelopmentPreviewWire.Magic.CopyTo(value);BinaryPrimitives.WriteInt32LittleEndian(value.AsSpan(8),metadata.Length);BinaryPrimitives.WriteInt32LittleEndian(value.AsSpan(12),bytes);metadata.CopyTo(value,16);color.CopyTo(value,16+metadata.Length);return value;}
            foreach(int chunk in new[]{1,7,65536})
            {
                byte[] all=[.."{\"one\":1}\n"u8,..Packet(),.."{\"two\":2}\n"u8];using var stream=new FragmentStream(all,chunk);var reader=new DevelopmentReplyReader(stream);
                Check("json-before-"+chunk,(await reader.ReadJson()).AsSpan().SequenceEqual("{\"one\":1}"u8));
                var frame=await reader.ReadBinary();Check("binary-body-"+chunk,frame.Reply.Frame!.ColorRgbaBytes!.AsSpan().SequenceEqual(color));
                Check("json-after-"+chunk,(await reader.ReadJson()).AsSpan().SequenceEqual("{\"two\":2}"u8));
            }
            byte[] LargePacket(byte pixel)
            {
                byte[] body=new byte[256*256*4];Array.Fill(body,pixel);
                var large=reply with{Frame=reply.Frame! with{Width=256,Height=256}};
                byte[] json=JsonSerializer.SerializeToUtf8Bytes(large,DevelopmentJson.Default.DevPreviewReply);
                byte[] packet=new byte[16+json.Length+body.Length];DevelopmentPreviewWire.Magic.CopyTo(packet);
                BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(8),json.Length);BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(12),body.Length);
                json.CopyTo(packet,16);body.CopyTo(packet,16+json.Length);return packet;
            }
            using(var images=new FragmentStream([..LargePacket(19),..LargePacket(37)],65536))
            {
                var reader=new DevelopmentReplyReader(images);var store=new DevelopmentPreviewStore();
                var first=await reader.ReadBinaryBuffered();store.PublishValidated(first.Reply);var old=store.Export!;
                byte[] image=new byte[256*256*4];store.CopyColorTo(store.Metadata!,image);
                Check("private-publish-copies-borrowed-image",image.All(b=>b==19)&&old.Frame!.ColorRgbaBytes!.All(b=>b==19));
                var second=await reader.ReadBinaryBuffered();
                store.CopyColorTo(store.Metadata!,image);
                Check("unpublished-next-read-keeps-accepted",ReferenceEquals(old,store.Export)&&image.All(b=>b==19));
                Check("old-export-stable-after-next-read",old.Frame!.ColorRgbaBytes!.All(b=>b==19));
                store.PublishValidated(second.Reply);var next=store.Export!;
                old.Frame!.ColorRgbaBytes![0]=255;next.Frame!.ColorRgbaBytes![0]=255;second.Reply.Frame!.ColorRgbaBytes![1]=255;
                store.CopyColorTo(store.Metadata!,image);
                Check("export-and-reader-mutation-isolated",image.All(b=>b==37));
                Check("new-export-independent",!ReferenceEquals(old,next)&&!ReferenceEquals(old.Frame.ColorRgbaBytes,next.Frame.ColorRgbaBytes));
                store.Clear();Check("clear-removes-preview",store.Metadata is null&&store.Export is null);
            }
            using(var images=new FragmentStream([..LargePacket(19),..LargePacket(37)],65536))
            {
                var reader=new DevelopmentReplyReader(images);var first=await reader.ReadBinary();var second=await reader.ReadBinary();
                Check("owned-reader-results-stable",first.Reply.Frame!.ColorRgbaBytes!.All(b=>b==19)&&second.Reply.Frame!.ColorRgbaBytes!.All(b=>b==37));
                Check("owned-metadata-stable",DevelopmentFormat.Parse(first.Metadata,DevelopmentJson.Default.DevPreviewReply).Frame!.Width==256);
            }
            // Same source-generated metadata/parser and private publish copy; only owned exports differ.
            long Measure(bool owned)
            {
                using var images=new RepeatingStream(LargePacket(43));var reader=new DevelopmentReplyReader(images);var store=new DevelopmentPreviewStore();
                for(int i=0;i<16;i++){var warm=reader.ReadBinaryBuffered().GetAwaiter().GetResult();store.PublishValidated(warm.Reply);}
                long start=GC.GetTotalAllocatedBytes(true);
                for(int i=0;i<64;i++)
                {
                    var item=owned?ReadOwned():reader.ReadBinaryBuffered().GetAwaiter().GetResult();store.PublishValidated(item.Reply);
                }
                return GC.GetTotalAllocatedBytes(true)-start;
                (DevPreviewReply Reply,ReadOnlyMemory<byte> Metadata,int WireBytes) ReadOwned()
                {var item=reader.ReadBinary().GetAwaiter().GetResult();return(item.Reply,item.Metadata,item.WireBytes);}
            }
            long ownedAllocation=Measure(true),bufferedAllocation=Measure(false);
            checks.Add(new("buffered-receive-allocation-observation",true,$"64 repeated 256x256 replies after16 warmup; owned={ownedAllocation}; buffered={bufferedAllocation}; private publication copy included; no UI/GPU timing claim."));
            Check("buffered-receive-removes-image-allocation",bufferedAllocation<ownedAllocation/4);
            async Task Reject(string name,byte[] bytes,string code,bool binary=true)
            {using var stream=new FragmentStream(bytes,7);var reader=new DevelopmentReplyReader(stream);bool rejected=false;try{if(binary)await reader.ReadBinary();else await reader.ReadJson();}catch(GameException error){rejected=error.Code==code;}Check(name,rejected);}
            await Reject("partial-prefix",Packet()[..8],"DEV_CONSOLE_PARTIAL_EOF");
            await Reject("partial-body",Packet()[..^1],"DEV_CONSOLE_PARTIAL_EOF");
            await Reject("wrong-body-size",Packet(3),"DEV_BINARY_COLOR_SIZE");
            byte[] malformed=Packet();malformed[0]=0;await Reject("magic",malformed,"DEV_BINARY_MAGIC");
            byte[] huge=Packet();BinaryPrimitives.WriteInt32LittleEndian(huge.AsSpan(12),DevelopmentPreviewWire.MaximumColorBytes+1);await Reject("oversize-before-allocation",huge[..16],"DEV_BINARY_BOUNDS");
            await Reject("json-eof",[],"DEV_CONSOLE_EOF",false);await Reject("json-partial",[123],"DEV_CONSOLE_PARTIAL_EOF",false);
            byte[] duplicate="{\"sequence\":1,\"sequence\":2}"u8.ToArray();bool duplicateRejected=false;
            try{_ = DevelopmentFormat.Parse((ReadOnlyMemory<byte>)duplicate,DevelopmentJson.Default.DevPreviewReply);}catch(GameException){duplicateRejected=true;}
            Check("memory-json-keeps-duplicate-rejection",duplicateRejected);
            bool utf8Rejected=false;try{_ = DevelopmentFormat.Parse((ReadOnlyMemory<byte>)new byte[]{123,255,125},DevelopmentJson.Default.DevPreviewReply);}catch(GameException error){utf8Rejected=error.Code=="DEV_JSON_UTF8";}
            Check("memory-json-keeps-invalid-utf8-rejection",utf8Rejected);
            string failedFile=Path.Combine(directory,"partial-body.failed.raw");byte[] partial=Packet()[..^1];
            using(var failureStream=new FragmentStream(partial,7))
            {try{await new DevelopmentReplyReader(failureStream).ReadBinaryBuffered(failedFile);}catch(GameException){}Check("partial-body-evidence-exact",File.ReadAllBytes(failedFile).AsSpan().SequenceEqual(partial));}
            using var blocked=new BlockedStream();var deadline=new DevelopmentReplyReader(blocked);bool timed=false;
            var pending=deadline.ReadBinary();try{await pending.WaitAsync(TimeSpan.FromMilliseconds(20));}catch(TimeoutException){timed=true;}finally{blocked.Release();try{await pending;}catch(GameException){}}
            Check("shared-response-deadline",timed);
        }
        string status="passed";try{Execute().GetAwaiter().GetResult();}catch(Exception error){status="failed";checks.Add(new("failure",false,error.GetType().Name+":"+error.Message));}
        var report=new DevelopmentStreamReport(status,Environment.ProcessId,checks.ToArray(),"Persistent mixed JSONL/raw RGBA block reader: fragmentation, coalescing, LF inside body, EOF, bounded length and response deadline.");
        File.WriteAllText(Path.Combine(directory,"report.json"),JsonSerializer.Serialize(report,DevelopmentConsoleJson.Default.DevelopmentStreamReport)+"\n",DevelopmentFormat.Utf8);return status=="passed"?0:1;
    }
    private sealed class FragmentStream(byte[] bytes,int chunk):Stream
    {
        private int position;
        public override int Read(byte[] buffer,int offset,int count){int take=Math.Min(Math.Min(count,chunk),bytes.Length-position);bytes.AsSpan(position,take).CopyTo(buffer.AsSpan(offset));position+=take;return take;}
        public override ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken token=default){int take=Math.Min(Math.Min(buffer.Length,chunk),bytes.Length-position);bytes.AsMemory(position,take).CopyTo(buffer);position+=take;return ValueTask.FromResult(take);}
        public override bool CanRead=>true;public override bool CanSeek=>false;public override bool CanWrite=>false;public override long Length=>bytes.Length;public override long Position{get=>position;set=>throw new NotSupportedException();}
        public override void Flush(){}public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();public override void SetLength(long value)=>throw new NotSupportedException();public override void Write(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
    }
    private sealed class BlockedStream:Stream
    {
        private readonly TaskCompletionSource<int> completion=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal void Release()=>completion.TrySetResult(0);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken token=default)=>new(completion.Task);
        public override int Read(byte[] buffer,int offset,int count)=>throw new NotSupportedException();public override bool CanRead=>true;public override bool CanSeek=>false;public override bool CanWrite=>false;public override long Length=>0;public override long Position{get=>0;set=>throw new NotSupportedException();}
        public override void Flush(){}public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();public override void SetLength(long value)=>throw new NotSupportedException();public override void Write(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
    }
    private sealed class RepeatingStream(byte[] packet):Stream
    {
        private int offset;
        public override ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken token=default)
        {int bytes=Math.Min(buffer.Length,packet.Length-offset);packet.AsMemory(offset,bytes).CopyTo(buffer);offset=(offset+bytes)%packet.Length;return ValueTask.FromResult(bytes);}
        public override int Read(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
        public override bool CanRead=>true;public override bool CanSeek=>false;public override bool CanWrite=>false;public override long Length=>throw new NotSupportedException();public override long Position{get=>0;set=>throw new NotSupportedException();}
        public override void Flush(){}public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();public override void SetLength(long value)=>throw new NotSupportedException();public override void Write(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
    }
}
