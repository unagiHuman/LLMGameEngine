// The converted game of tests/cases/html: who receives a click, and what the script changes.
using Engine.Rendering;
using THREE = Engine.Three.THREE;

static class Pointer
{
    public static void Check(IHtmlTextRasterizer font)
    {
        var renderer = THREE.WebGLRenderer.CreateScene<ThreeScene>();
        var canvas = new List<string>();
        renderer.domElement.addEventListener("click", (THREE.PointerEvent _) => canvas.Add("click"));
        void Draw() { if (renderer.HtmlLayer(1280, 720, font) is null) throw new InvalidOperationException("no HTML layer"); }
        void Send(THREE.PointerAction action, double x, double y) => renderer.domElement.DispatchPointer(new(action, THREE.MouseButton.Left, x, y, 720));
        void Click(double x, double y) { Draw(); Send(THREE.PointerAction.Down, x, y); Send(THREE.PointerAction.Up, x, y); }
        void Is(string what, object? got, object? want) { if (!Equals(got, want)) throw new InvalidOperationException($"{what}: {got}, expected {want}"); }

        Is("text", ThreeScene.score.textContent, "SCORE 0");
        Click(100, 400);
        Is("a click beside the menu reaches the canvas", canvas.Count, 1);
        Click(540, 140);
        Is("a click on the menu does not", canvas.Count, 1);
        double y = 200;
        for (; y < 600 && !ThreeScene.playing; y += 5) Click(540, y);
        Is("the button starts the game", ThreeScene.playing, true);
        // pointerdown stopped at the button, so the window's listener added nothing.
        Is("points", ThreeScene.points, 100.0);
        Is("class", ThreeScene.score.className, "badge hot");
        Is("toast", Toast.current!.textContent, "Go!");
        canvas.Clear();
        Click(540, y);
        Is("the menu is gone", canvas.Count, 1);
        Is("the window hears the canvas", ThreeScene.points, 110.0);
        Click(1200, 690);
        Is("pointer-events: none lets the click through", canvas.Count, 2);
        // A press on the canvas released over the score is a click on neither.
        Send(THREE.PointerAction.Down, 100, 400);
        Send(THREE.PointerAction.Up, 40, 30);
        Is("a drag onto an element", canvas.Count, 2);
        Click(40, 30);
        Is("the window hears the element", ThreeScene.points, 140.0);
        var before = renderer.HtmlLayer(1280, 720, font);
        Is("an unchanged page keeps its layer", ReferenceEquals(before, renderer.HtmlLayer(1280, 720, font)), true);
        renderer.DispatchKeyboard(true, new("KeyH", "h", false));
        Is("help", ThreeScene.help!.style.display, "none");
        Is("a changed page is drawn again", ReferenceEquals(before, renderer.HtmlLayer(1280, 720, font)), false);
        renderer.DispatchKeyboard(true, new("Escape", "Escape", false));
        Is("disabled", ThreeScene.start.disabled, ThreeScene.menu!.hidden);
        Console.WriteLine("pointer ok");
    }
}
