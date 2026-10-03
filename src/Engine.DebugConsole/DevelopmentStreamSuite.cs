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
            async Task Reject(string name,byte[] bytes,string code,bool binary=true)
            {using var stream=new FragmentStream(bytes,7);var reader=new DevelopmentReplyReader(stream);bool rejected=false;try{if(binary)await reader.ReadBinary();else await reader.ReadJson();}catch(GameException error){rejected=error.Code==code;}Check(name,rejected);}
            await Reject("partial-prefix",Packet()[..8],"DEV_CONSOLE_PARTIAL_EOF");
            await Reject("partial-body",Packet()[..^1],"DEV_CONSOLE_PARTIAL_EOF");
            await Reject("wrong-body-size",Packet(3),"DEV_BINARY_COLOR_SIZE");
            byte[] malformed=Packet();malformed[0]=0;await Reject("magic",malformed,"DEV_BINARY_MAGIC");
            byte[] huge=Packet();BinaryPrimitives.WriteInt32LittleEndian(huge.AsSpan(12),DevelopmentPreviewWire.MaximumColorBytes+1);await Reject("oversize-before-allocation",huge[..16],"DEV_BINARY_BOUNDS");
            await Reject("json-eof",[],"DEV_CONSOLE_EOF",false);await Reject("json-partial",[123],"DEV_CONSOLE_PARTIAL_EOF",false);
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
}
