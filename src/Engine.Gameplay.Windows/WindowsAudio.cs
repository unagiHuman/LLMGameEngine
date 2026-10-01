using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using Engine.Gameplay;
namespace Engine.Gameplay.Windows;
public sealed record SoundObservation(string Cue,int Frequency,int GainPermille,bool Muted,int Samples,string PcmSha256,int Peak,string Status,uint OpenResult,uint WriteResult,bool HeaderDone,bool ResetUsed,bool Unprepared,bool Freed,string Scope);
/// <summary>Own PCM amplitude only. No OS mixer mutation. Buffers survive native writes until WHDR_DONE.</summary>
public static unsafe class WindowsAudio
{
    public static byte[] Pcm(int frequency,int gain,bool muted,out int peak)
    {
        if(frequency is <1 or >4000 || gain is <0 or >1000) throw new GameException("AUDIO_RANGE");
        const int rate=22050,count=2646; byte[] bytes=new byte[count*2]; peak=0;
        for(int i=0;i<count;i++) {long phase=(long)i*frequency*65536/rate%65536; long triangle=phase<32768?phase*2-32768:98304-phase*2; int sample=muted?0:(int)(triangle*gain/1000/4); peak=Math.Max(peak,Math.Abs(sample)); bytes[2*i]=(byte)sample;bytes[2*i+1]=(byte)(sample>>8);} return bytes;
    }
    public static SoundObservation Play(string cue,int frequency,GameSettings settings,int timeoutMilliseconds=2000)
    {
        byte[] pcm=Pcm(frequency,settings.MasterGainPermille,settings.Muted,out int peak); string sha=GameFormat.Hash(pcm);
        var format=new NativeDevices.WaveFormat{Format=1,Channels=1,SampleRate=22050,ByteRate=44100,BlockAlign=2,Bits=16};
        uint open=NativeDevices.WaveOpen(out nint handle,uint.MaxValue,ref format,0,0,0);
        if(open!=0) return new(cue,frequency,settings.MasterGainPermille,settings.Muted,pcm.Length/2,sha,peak,"unverified-device-unavailable",open,0,false,false,false,false,"actual waveOut device API; audibility not asserted");
        nint data=Marshal.AllocHGlobal(pcm.Length), header=Marshal.AllocHGlobal(sizeof(NativeDevices.WaveHeader)); Marshal.Copy(pcm,0,data,pcm.Length); *(NativeDevices.WaveHeader*)header=new(){Data=data,Length=(uint)pcm.Length};
        uint prepare=NativeDevices.WavePrepare(handle,header,(uint)sizeof(NativeDevices.WaveHeader)); uint write=prepare==0?NativeDevices.WaveWrite(handle,header,(uint)sizeof(NativeDevices.WaveHeader)):prepare; bool reset=false,done=false,unprepared=false,freed=false;
        if(write==0) {var clock=Stopwatch.StartNew(); while(clock.ElapsedMilliseconds<timeoutMilliseconds && ((NativeDevices.WaveHeader*)header)->Flags%2==0) Thread.Sleep(1); done=(((NativeDevices.WaveHeader*)header)->Flags&1)!=0; if(!done){reset=true;NativeDevices.WaveReset(handle);clock.Restart();while(clock.ElapsedMilliseconds<timeoutMilliseconds&&(((NativeDevices.WaveHeader*)header)->Flags&1)==0)Thread.Sleep(1);done=(((NativeDevices.WaveHeader*)header)->Flags&1)!=0;}}
        if(prepare!=0 || write!=0 || done) { unprepared=prepare!=0 || NativeDevices.WaveUnprepare(handle,header,(uint)sizeof(NativeDevices.WaveHeader))==0; if(unprepared){Marshal.FreeHGlobal(header);Marshal.FreeHGlobal(data);freed=true;NativeDevices.WaveClose(handle);} }
        // A device that fails reset completion owns the memory: quarantine it for process lifetime rather than free an in-use buffer.
        return new(cue,frequency,settings.MasterGainPermille,settings.Muted,pcm.Length/2,sha,peak,write==0&&done&&unprepared?"completed":"unverified-native-completion",open,write,done,reset,unprepared,freed,"actual waveOut prepare/write/WHDR_DONE/unprepare; audibility not asserted");
    }
}
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true)]
[JsonSerializable(typeof(SoundObservation[]))]
[JsonSerializable(typeof(WindowObservation))]
public partial class WindowsJson:System.Text.Json.Serialization.JsonSerializerContext;
