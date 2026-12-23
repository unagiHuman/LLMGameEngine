// The converted game of tests/cases/touch: what each finger event reaches, and where OrbitControls puts the camera.
using System.Text.Json;
using Engine.Rendering;
using THREE = Engine.Three.THREE;

static class Touch
{
    public static void Check(IHtmlTextRasterizer font, string steps, string result)
    {
        var renderer = THREE.WebGLRenderer.CreateScene<ThreeScene>();
        var all = new List<object>();
        foreach (var step in JsonDocument.Parse(File.ReadAllText(steps)).RootElement.EnumerateArray())
        {
            if (renderer.HtmlLayer(1280, 720, font) is null) throw new InvalidOperationException("no HTML layer");
            string kind = step[0].GetString()!;
            int before = ThreeScene.log.Count;
            if (kind == "blur") { renderer.domElement.CancelTouches(); renderer.DispatchBlur(); }
            else renderer.domElement.DispatchPointer(new(kind switch
            {
                "down" => THREE.PointerAction.Down, "move" => THREE.PointerAction.Move, "up" => THREE.PointerAction.Up, _ => THREE.PointerAction.Cancel
            }, THREE.MouseButton.Left, step[2].GetDouble(), step[3].GetDouble(), 720) { pointerId = step[1].GetInt32() + 2, pointerType = "touch" });
            var (p, t) = (ThreeScene.camera.position, ThreeScene.controls.target);
            all.Add(new object[] { ThreeScene.log.Skip(before).ToArray(), new[] { p.x, p.y, p.z, t.x, t.y, t.z } });
        }
        File.WriteAllText(result, JsonSerializer.Serialize(all));
    }
}
