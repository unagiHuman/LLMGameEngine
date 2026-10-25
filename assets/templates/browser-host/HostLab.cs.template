using System.Buffers.Binary;
using System.Numerics;
using Engine.Gameplay;
using Engine.Gameplay.Browser;

namespace Samples.BrowserHost;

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
    public Vector3 Eye { get; private set; } = new(8, 6, 12);
    public float Yaw { get; private set; } = -0.55f;
    public float Pitch { get; private set; } = -0.30f;
    public void View(int mode)
    {
        if(mode is <0 or >1)throw new GameException("LAB_VIEW");
        Eye=mode==0?new(6,4,8):new(16,10,24);Yaw=-0.55f;Pitch=-0.30f;
    }
    public AudioMixer Mixer { get; } = new(48000, 8);
    private readonly AudioClip tone;
    public HostLab()
    {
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
        Tick=step.Tick; Updates++;
    }
    public void Present(GameHostFrame frame)
    {
        Presents++; if(frame.Steps==0)EmptyFrames++; if(frame.Steps>1)MultipleFrames++;
        if(frame.Paused)return;
        var a=frame.Input.Actions;
        if(a["look"].Active) { Yaw += a["look.x"].Value*0.003f; Pitch=Math.Clamp(Pitch-a["look.y"].Value*0.003f,-1.3f,1.3f); }
        float dt=(float)Math.Min(frame.ElapsedSeconds,0.1);
        var forward=new Vector3(MathF.Sin(Yaw),0,-MathF.Cos(Yaw));var right=new Vector3(MathF.Cos(Yaw),0,MathF.Sin(Yaw));
        Eye+=(forward*a["forward"].Value+right*a["move"].Value+Vector3.UnitY*a["up"].Value)*dt*8;
    }
    public byte[] Save()
    {
        byte[] bytes=new byte[40];"WEBHOST1"u8.CopyTo(bytes);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(8),Tick);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(16),PositionRaw);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(24),Shots);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(28),PointerDowns);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(32),Checksum(bytes.AsSpan(0,32)));return bytes;
    }
    public void Restore(ReadOnlySpan<byte> bytes, BrowserGameHost host, long timestamp)
    {
        if(bytes.Length!=40||!bytes[..8].SequenceEqual("WEBHOST1"u8)||BinaryPrimitives.ReadUInt64LittleEndian(bytes[32..])!=Checksum(bytes[..32]))throw new GameException("LAB_SAVE_INVALID");
        long tick=BinaryPrimitives.ReadInt64LittleEndian(bytes[8..]),position=BinaryPrimitives.ReadInt64LittleEndian(bytes[16..]);
        int shots=BinaryPrimitives.ReadInt32LittleEndian(bytes[24..]),pointers=BinaryPrimitives.ReadInt32LittleEndian(bytes[28..]);
        if(tick<0||tick>long.MaxValue-8||shots<0||pointers<0)throw new GameException("LAB_SAVE_INVALID");
        host.Reset(timestamp,tick);Tick=tick;PositionRaw=position;Shots=shots;PointerDowns=pointers;Mixer.StopAll();
    }
    private static ulong Checksum(ReadOnlySpan<byte> bytes){ulong hash=14695981039346656037;foreach(byte b in bytes)hash=unchecked((hash^b)*1099511628211);return hash;}
    public void Dispose(){Mixer.StopAll();Disposed=true;}
}
