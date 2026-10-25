using System.Text.Json;

namespace Engine.Rendering.PipelineProbe;

internal static partial class LiveShowcaseProgram
{
    private static int CheckFreeCamera()
    {
        if (ShowcaseFreeCameraChecks.Run() != 0) return 1;
        int checks = 0;
        void Check(string name, bool success)
        { if (!success) throw new InvalidOperationException("SHOWCASE_INPUT_VERIFY_" + name); checks++; }
        try
        {
            var pointer = new ShowcasePointerDelta();
            Check("uncaptured-pointer-ignored", pointer.Move(20, 30) == (0, 0));
            pointer.Begin(-600, 250);
            Check("drag-begins-without-jump", pointer.Move(-600, 250) == (0, 0));
            Check("absolute-pointer-to-relative-delta", pointer.Move(-450, 210) == (150, -40));
            Check("stationary-pointer-not-repeated", pointer.Move(-450, 210) == (0, 0));
            pointer.Reset();
            Check("released-pointer-ignored", pointer.Move(1000, 1000) == (0, 0));
            pointer.Begin(int.MinValue, int.MaxValue);
            Check("pointer-overflow-bounded", pointer.Move(int.MaxValue, int.MinValue) == (1000000, -1000000));
            var state = new LivePresentationState(true);
            var held = new ShowcaseCameraInput(true, true, true, 1, 6, -2);
            state.AcceptCameraInput(held);
            state.AcceptCameraInput(held with { Looking = false, Keys = 0, MouseX = 0, MouseY = 0 });
            var released = state.TakeCameraInput();
            Check("motion-survives-button-release-reply", released is { MouseX: 6, MouseY: -2, Looking: true, Keys: 0 });
            Check("motion-consumed-once", state.TakeCameraInput() is { MouseX: 0, MouseY: 0 });
            state.AcceptCameraInput(held); state.AcceptCameraInput(held);
            Check("two-replies-accumulate", state.TakeCameraInput() is { MouseX: 12, MouseY: -4 });
            Check("held-keys-persist", state.TakeCameraInput() is { Keys: 1, MouseX: 0, MouseY: 0 });
            state.AcceptCameraInput(held);
            state.AcceptCameraInput(held with { Focused = false, Looking = false, Keys = 0, MouseX = 0, MouseY = 0 });
            Check("focus-loss-drops-pending-motion", state.TakeCameraInput() is { Focused: false, MouseX: 0, MouseY: 0 });
            state.AcceptCameraInput(held);
            state.AcceptCameraInput(held with { Enabled = false, Looking = false, Keys = 0, MouseX = 0, MouseY = 0 });
            Check("mode-switch-drops-pending-motion", state.TakeCameraInput() is { Enabled: false, MouseX: 0, MouseY: 0 });
            var message = new ShowcaseMessage("presented") { CameraInput = held };
            var restored = JsonSerializer.Deserialize(JsonSerializer.Serialize(message, ShowcaseJson.Default.ShowcaseMessage), ShowcaseJson.Default.ShowcaseMessage);
            Check("source-generated-ipc-roundtrip", restored?.CameraInput == held);
            Console.WriteLine($"Showcase camera input: passed, {checks} CPU/IPC checks");
            return 0;
        }
        catch (Exception failure) { Console.Error.WriteLine(failure); return 1; }
    }
}
