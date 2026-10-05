using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Development;

namespace Engine.DebugConsole;

internal sealed record ControllerLoadSample(int Iteration,double Milliseconds,string SaveSha256,string ImageSha256);
internal sealed record ControllerLoadReport(string Runtime,int ConsoleProcessId,int RunnerProcessId,int InputBytes,string InputSha256,
    string Scope,ControllerLoadSample[] Samples);
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true)]
[JsonSerializable(typeof(ControllerLoadReport))]
internal partial class ControllerLoadJson:JsonSerializerContext;
internal static partial class PhysicsDevelopmentProgram
{
    private static void MeasureControllerLoad(PhysicsDevelopmentController c,PhysicsDevelopmentWindow w,string output,string path,int iterations,Action<string,bool> check)
    {
        byte[] saved=File.ReadAllBytes(path);
        check("fixed-stage-input",saved.Length==109820&&DevelopmentFormat.Hash(saved)=="50d9f8b1c82817b4ad9e85134ab76281ce3c2d436d749138743782106d25c9d3");
        var samples=new List<ControllerLoadSample>();byte[]? firstImage=null;
        string userSave=Path.Combine(output,"user.devhost");File.WriteAllBytes(userSave,saved);
        for(int i=0;i<iterations;i++)
        {
            var clock=Stopwatch.StartNew();w.Click(6);clock.Stop();
            check("visible-load-full-state-"+i,c.Client.Reply.Status=="ok"&&c.Client.Reply.Tick==228&&saved.AsSpan().SequenceEqual(c.Client.Current.State));
            byte[] image=c.Client.Current.Image;
            check("visible-load-image-"+i,image.Length==256*256*4&&(firstImage is null||firstImage.AsSpan().SequenceEqual(image)));
            firstImage??=image.ToArray();
            samples.Add(new(i,clock.Elapsed.TotalMilliseconds,DevelopmentFormat.Hash(c.Client.Current.State),DevelopmentFormat.Hash(image)));
            File.WriteAllBytes(Path.Combine(output,"restore.rgba"),image);
        }
        File.WriteAllBytes(Path.Combine(output,"loaded.devhost"),c.Client.Current.State);
        byte[] bad=saved.ToArray();bad[^1]^=1;File.WriteAllBytes(userSave,bad);w.Click(6);
        check("visible-corrupt-load-state-image-held",c.Client.Reply.Status=="rejected"&&saved.AsSpan().SequenceEqual(c.Client.Current.State)&&firstImage.AsSpan().SequenceEqual(c.Client.Current.Image));
        File.WriteAllBytes(userSave,saved);w.Click(6);
        check("visible-correct-load-retry",c.Client.Reply.Status=="ok"&&saved.AsSpan().SequenceEqual(c.Client.Current.State)&&firstImage.AsSpan().SequenceEqual(c.Client.Current.Image));
        File.WriteAllBytes(Path.Combine(output,"load-timings.json"),JsonSerializer.SerializeToUtf8Bytes(new ControllerLoadReport(c.Client.Reply.Runtime,Environment.ProcessId,c.Client.Process.Id,
            saved.Length,DevelopmentFormat.Hash(saved),$"Real Win32 Load button to completed action plus Refresh/Pump. Strict replay, binary transport, Vulkan Capture and checkpoint included. Startup/Build excluded; {iterations} loads of fixed Tick228/457 commands; corruption/retry outside timing.",samples.ToArray()),ControllerLoadJson.Default.ControllerLoadReport));
    }
}
