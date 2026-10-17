using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.PipelineProbe;
using Samples.LanternTrail;

namespace Samples.LanternTrail.Windows;

internal static class TrailSafetyChecks
{
    internal static void Run(TrailRuntime runtime, TrailWindow window, string output)
    {
        var results = new List<object>();
        void Check(bool ok, string name) { results.Add(new { name, passed = ok }); if (!ok) throw new InvalidOperationException(name); }
        nint hwnd = (nint)long.Parse(window.View.Window.ParentHandle, NumberStyles.HexNumber);
        void Tap(int key) { NativeDemo.Send(hwnd, 0x100, (nuint)key, 0); NativeDemo.Send(hwnd, 0x101, (nuint)key, 0); }
        string folder = Path.Combine(runtime.DataDirectory, "saves"), path = Path.Combine(folder, "current.save");
        window.Draw(); byte[] before = runtime.Game.World.Save();
        byte[] pixels = File.ReadAllBytes(window.Draw(capture: true).CapturePath!);
        long seq = 100;
        foreach (string failure in new[] { "missing", "corrupt", "unwritable" })
        {
            Directory.CreateDirectory(folder);
            if (failure == "corrupt") File.WriteAllText(path, "sentinel-corrupt-save");
            if (failure == "unwritable") Directory.CreateDirectory(path + ".tmp"); // Actual CreateFile failure, independent of administrator ACL bypass.
            foreach (bool keyboard in new[] { true, false })
            {
                TrailWindow.Response? reply;
                if (keyboard) { Tap(failure == "unwritable" ? 116 : 120); window.Draw(); reply = window.LastCommand; }
                else reply = window.Apply(new(++seq, failure == "unwritable" ? "save" : "load"));
                Check(reply?.Status == "rejected" && !string.IsNullOrEmpty(reply.Reason), failure + (keyboard ? " keyboard" : " JSON") + " returns diagnostic");
                Check(before.SequenceEqual(runtime.Game.World.Save()) && pixels.SequenceEqual(File.ReadAllBytes(window.Draw(capture: true).CapturePath!)), failure + (keyboard ? " keyboard" : " JSON") + " retains World and pixels, process alive");
            }
            if (failure == "corrupt") File.Delete(path);
            if (failure == "unwritable") Directory.Delete(path + ".tmp");
        }
        runtime.SaveGame(); byte[] sentinel = File.ReadAllBytes(path);
        foreach (bool fail in new[] { false, true })
        {
            string isolated = TrailPlayerProgram.DataDirectory(true, runtime.DataDirectory);
            try
            {
                Directory.CreateDirectory(Path.Combine(isolated, "saves"));
                File.WriteAllText(Path.Combine(isolated, "saves/current.save"), "test-victory");
                if (fail) throw new IOException("INJECTED_VERIFICATION_FAILURE");
            }
            catch (IOException e) when (e.Message == "INJECTED_VERIFICATION_FAILURE") { }
            Check(!isolated.Equals(runtime.DataDirectory, StringComparison.OrdinalIgnoreCase) && File.ReadAllBytes(path).SequenceEqual(sentinel), "verification " + (fail ? "failure" : "success") + " never writes normal Save");
        }
        Check(TrailPlayerProgram.DataDirectory(true, null).StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase), "default verification uses a private temporary directory");
        foreach (int key in new[] { 68, 65, 87, 83 })
        {
            runtime.Code.Restore(Convert.ToBase64String(before));
            window.Apply(new(++seq,"resume",ExpectedRevision:runtime.Revision));
            var camera=TrailScene.Camera(runtime.Shown);var a=runtime.Code.PlayerPosition;
            NativeDemo.Send(hwnd,0x100,(nuint)key,0);window.Draw();window.Advance();NativeDemo.Send(hwnd,0x101,(nuint)key,0);window.Draw();
            var delta=Vector4.Transform(new Vector4(runtime.Code.PlayerPosition-a,0),camera.ViewProjection);
            Check(key switch {68=>delta.X>0&&Math.Abs(delta.Y)<.001,65=>delta.X<0&&Math.Abs(delta.Y)<.001,87=>delta.Y<0&&Math.Abs(delta.X)<.001,_=>delta.Y>0&&Math.Abs(delta.X)<.001},"real Windows held key maps to screen direction: "+key);
        }
        foreach (bool close in new[] { false, true })
            foreach (var input in new[] { (1,0),(-1,0),(0,1),(0,-1),(1,1) })
            {
                var camera = TrailScene.Camera(TrailLook.Day, close);var at = new Vector3(0,0,-2.5f);
                var direction = ScreenPlaneInput.Direction(camera, at, input.Item1, input.Item2);
                Vector3 Project(Vector3 p) { var v=Vector4.Transform(new Vector4(p,1),camera.ViewProjection);return new(v.X/v.W,v.Y/v.W,v.Z/v.W); }
                var delta = Project(at + new Vector3(direction.X,0,direction.Z)/1024f) - Project(at);
                Check((input.Item1 == 0 ? Math.Abs(delta.X)<.0003 : delta.X*input.Item1>0)
                    && (input.Item2 == 0 ? Math.Abs(delta.Y)<.0003 : delta.Y*input.Item2<0), $"screen direction {input} close={close}");
            }
        File.WriteAllText(Path.Combine(output,"safety-report.json"),JsonSerializer.Serialize(new { status="passed",results,normalReadbacks=window.View.OrdinaryMappedBytes },TrailRuntime.Json));
    }
}
