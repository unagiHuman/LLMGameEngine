using System.Buffers.Binary;
using System.Numerics;
using Engine.Gameplay;
using Engine.Gameplay.Browser;
using Engine.Rendering;

namespace Samples.BrowserSurface;

/// <summary>The identical fixed-update client is compiled for CoreCLR, Windows NativeAOT and WASM.</summary>
public sealed class HostLab : IGameHostClient
{
    public static readonly InputActionBinding[] Bindings = [
        new("move",InputSource.Keyboard,"KeyD"),new("move",InputSource.Keyboard,"KeyA",Polarity:-1),
        new("forward",InputSource.Keyboard,"KeyW"),new("forward",InputSource.Keyboard,"KeyS",Polarity:-1),
        new("up",InputSource.Keyboard,"KeyE"),new("up",InputSource.Keyboard,"KeyQ",Polarity:-1),
        new("fire",InputSource.Keyboard,"Space"),new("fire",InputSource.Touch,"fire"),
        new("look",InputSource.Mouse,"right"),
        new("look.x",InputSource.Mouse,"dx",InputActionMode.Delta,-10000,10000),
        new("look.y",InputSource.Mouse,"dy",InputActionMode.Delta,-10000,10000)];
    public SceneDemo Scene { get; } = new();
    public long Tick { get; private set; }
    public long PositionRaw { get; private set; }
    public int Shots { get; private set; }
    public int PointerDowns { get; private set; }
    public int Updates { get; private set; }
    public int Presents { get; private set; }
    public int EmptyFrames { get; private set; }
    public int MultipleFrames { get; private set; }
    public int ConsumedBatches { get; private set; }
    public bool FailNextUpdate { get; set; }
    public bool Disposed { get; private set; }
    public TerrainGroundWalker Walker {get;private set;}
    public bool Walking {get;private set;}=true; private Vector3 freeEye;
    public Vector3 Eye=>Walking?Walker.Eye:freeEye;
    public float Yaw { get; private set; } = 0.45f;
    public float Pitch { get; private set; } = -0.16f;
    public void RestoreView(float x,float y,float z,float yaw,float pitch)
    {
        if(new[]{x,y,z,yaw,pitch}.Any(v=>!float.IsFinite(v))||MathF.Abs(x)>1_000_000||MathF.Abs(y)>1_000_000||MathF.Abs(z)>1_000_000||pitch is <-1.3f or >1.3f)throw new GameException("LAB_VIEW_STATE");
        freeEye=new(x,y,z);Walking=false;Yaw=yaw;Pitch=pitch;
    }
    public void View(int mode)
    {
        if(mode is <0 or >1)throw new GameException("LAB_VIEW");
        if(mode==0){Walker=new(Scene.Terrain,-12000,2000);Walking=true;Yaw=.45f;Pitch=-.16f;}else{freeEye=new(-100,70,110);Walking=false;Yaw=.68f;Pitch=-.36f;}
    }
    public AudioMixer Mixer { get; } = new(48000, 8);
    private readonly AudioClip tone;
    public HostLab()
    {
        Walker=new(Scene.Terrain,-12000,2000);
        // Integer triangle wave gives byte-identical PCM across all three runtimes.
        int[] samples = new int[4800];
        for (int i=0;i<samples.Length;i++) { int phase=i%120; samples[i]=(int)((long)(phase<60?phase-30:90-phase)*8_000_000*(samples.Length-i)/samples.Length); }
        tone = new(48000, 1, samples);
    }
    public void FixedUpdate(GameHostStep step)
    {
        if (FailNextUpdate) { FailNextUpdate=false; throw new InvalidOperationException("LAB_UPDATE_FAILURE"); }
        foreach (var input in step.Inputs)
        {
            ConsumedBatches++;
            if (input.Actions["fire"].Pressed) { Shots++; if(Mixer.Observation().Voices<8) Mixer.Play(tone); }
            PointerDowns+=input.Pointers.Count(p=>p.Kind==PointerEventKind.Down);
        }
        PositionRaw += step.HeldActions["move"].ValueRaw / 64;
        var forward=new Vector3(MathF.Sin(Yaw),0,-MathF.Cos(Yaw));var right=new Vector3(MathF.Cos(Yaw),0,MathF.Sin(Yaw));
        var wish=forward*step.HeldActions["forward"].Value+right*step.HeldActions["move"].Value;if(wish.LengthSquared()>1)wish=Vector3.Normalize(wish);
        if(Walking)Walker.Move((int)MathF.Round(wish.X*47),(int)MathF.Round(wish.Z*47));
        Tick=step.Tick; Updates++;
    }
    public void Present(GameHostFrame frame)
    {
        Presents++; if(frame.Steps==0)EmptyFrames++; if(frame.Steps>1)MultipleFrames++;
        if(frame.Paused)return;
        Scene.LodTimestampMicroseconds=checked(Scene.LodTimestampMicroseconds+(long)Math.Round(frame.ElapsedSeconds*1_000_000));
        var a=frame.Input.Actions;
        if(a["look"].Active) { Yaw += a["look.x"].Value*0.003f; Pitch=Math.Clamp(Pitch-a["look.y"].Value*0.003f,-1.3f,1.3f); }
        float dt=(float)Math.Min(frame.ElapsedSeconds,0.1);
        var forward=new Vector3(MathF.Sin(Yaw),0,-MathF.Cos(Yaw));var right=new Vector3(MathF.Cos(Yaw),0,MathF.Sin(Yaw));
        if(!Walking)freeEye+=(forward*a["forward"].Value+right*a["move"].Value+Vector3.UnitY*a["up"].Value)*dt*20;
    }
    public byte[] Save()
    {
        byte[] bytes=new byte[148];"NATURE01"u8.CopyTo(bytes);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(8),Tick);BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(16),PositionRaw);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(24),Shots);BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(28),PointerDowns);
        Walker.Save().CopyTo(bytes,32);BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(108),Walking?1:0);
        float[] view=[freeEye.X,freeEye.Y,freeEye.Z,Yaw,Pitch];for(int i=0;i<5;i++)BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(112+i*4),view[i]);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(140),Checksum(bytes.AsSpan(0,140)));return bytes;
    }
    public void Restore(ReadOnlySpan<byte> bytes,BrowserGameHost host,long timestamp)
    {
        if(bytes.Length!=148||!bytes[..8].SequenceEqual("NATURE01"u8)||BinaryPrimitives.ReadUInt64LittleEndian(bytes[140..])!=Checksum(bytes[..140])||!bytes.Slice(132,8).SequenceEqual(new byte[8]))throw new GameException("LAB_SAVE_INVALID");
        long tick=BinaryPrimitives.ReadInt64LittleEndian(bytes[8..]),position=BinaryPrimitives.ReadInt64LittleEndian(bytes[16..]);int shots=BinaryPrimitives.ReadInt32LittleEndian(bytes[24..]),pointers=BinaryPrimitives.ReadInt32LittleEndian(bytes[28..]),mode=BinaryPrimitives.ReadInt32LittleEndian(bytes[108..]);
        float[] view=new float[5];for(int i=0;i<5;i++)view[i]=BinaryPrimitives.ReadSingleLittleEndian(bytes[(112+i*4)..]);
        var walker=new TerrainGroundWalker(Scene.Terrain,-12000,2000);walker.Restore(bytes.Slice(32,76));
        if(tick<0||tick>long.MaxValue-8||shots<0||pointers<0||mode is <0 or >1||view.Any(v=>!float.IsFinite(v)||MathF.Abs(v)>1_000_000)||view[4] is <-1.3f or >1.3f)throw new GameException("LAB_SAVE_INVALID");
        host.Reset(timestamp,tick);Tick=tick;PositionRaw=position;Shots=shots;PointerDowns=pointers;Walker=walker;Walking=mode==1;freeEye=new(view[0],view[1],view[2]);Yaw=view[3];Pitch=view[4];Mixer.StopAll();
    }
    private static ulong Checksum(ReadOnlySpan<byte> bytes){ulong hash=14695981039346656037;foreach(byte b in bytes)hash=unchecked((hash^b)*1099511628211);return hash;}
    public void Dispose(){Mixer.StopAll();Disposed=true;}
}
