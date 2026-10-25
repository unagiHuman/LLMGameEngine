using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Engine.Rendering.PipelineProbe;

internal sealed record ShowcaseComponentInspectorInfo(string ParentHandle, string EditHandle, bool Visible,
    int NativeTextChars, string NativeTextSha256, string? Failure);

// This inspector is a separate owned window. The existing GPU image keeps its original extent and swapchain.
internal sealed partial class ShowcaseWindow
{
    private nint componentWindow, componentEdit;
    private string componentText = "No fresh component inspection has been supplied by this host.";
    private string? componentWindowFailure;
    private bool componentWindowChanged;

    internal void SetComponentInspectorText(string text)
    {
        if (text.Length > 66000) throw new InvalidDataException("SHOWCASE_COMPONENT_TEXT_BOUNDS");
        componentText = text;
        if (componentEdit != 0)
        {
            if (NativeDemo.Text(componentEdit, text) == 0) componentWindowFailure = "SHOWCASE_COMPONENT_TEXT";
            componentWindowChanged = true;
        }
    }
    internal void ShowComponentInspector()
    {
        ResetCameraInput();
        try
        {
            if (componentWindow == 0)
            {
                componentWindow = NativeDemo.Create(0, className, "Shader components | Live authoring inspection",
                    0x00cf0000, 160, 110, 920, 760, parent, 0, instance, 0);
                if (componentWindow == 0) throw new InvalidOperationException("SHOWCASE_COMPONENT_WINDOW");
                Windows.Add(componentWindow, this);
                componentEdit = NativeDemo.Create(0x200, "EDIT", "", 0x503018c4,
                    0, 0, 900, 720, componentWindow, 0, instance, 0);
                if (componentEdit == 0) throw new InvalidOperationException("SHOWCASE_COMPONENT_EDIT");
                NativeDemo.Send(componentEdit, 0xc5, 66000, 0); // EM_LIMITTEXT; readonly multiline, selectable/copyable
                NativeDemo.Send(componentEdit, 0x30, (nuint)ComponentNative.StockObject(17), 1); // DEFAULT_GUI_FONT
                if (NativeDemo.Text(componentEdit, componentText) == 0) throw new InvalidOperationException("SHOWCASE_COMPONENT_TEXT");
            }
            NativeDemo.Show(componentWindow, 5);
            NativeDemo.Update(componentWindow); componentWindowChanged = true;
        }
        catch (InvalidOperationException error)
        { componentWindowFailure = error.Message; CloseComponentInspector(); componentWindowChanged = true; }
    }
    internal ShowcaseWindowInfo? TakeComponentInspectorWindowObservation()
    {
        if (!componentWindowChanged) return null;
        componentWindowChanged = false; return Inspect();
    }
    private ShowcaseComponentInspectorInfo? InspectComponentWindow()
    {
        if (componentWindow == 0 && componentWindowFailure is null) return null;
        int length = componentEdit == 0 ? 0 : ComponentNative.TextLength(componentEdit);
        var text = new StringBuilder(Math.Min(length, 66000) + 1);
        if (componentEdit != 0) _ = ComponentNative.ReadText(componentEdit, text, text.Capacity);
        return new(componentWindow.ToString("X"), componentEdit.ToString("X"),
            componentWindow != 0 && NativeDemo.Visible(componentWindow) != 0, text.Length,
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))), componentWindowFailure);
    }
    private bool RouteComponentInspector(nint hwnd, uint message, nuint wp, nint lp)
    {
        if (hwnd != componentWindow || componentWindow == 0) return false;
        if (message == 0x10 || message == 0x100 && wp == 0x1b)
        { NativeDemo.Show(componentWindow, 0); componentWindowChanged = true; return true; }
        if (message == 5 && componentEdit != 0)
        {
            long size = (long)lp;
            ComponentNative.Move(componentEdit, 0, 0, (int)(size & 0xffff), (int)((size >> 16) & 0xffff), 1);
            return true;
        }
        // Do not route inspector keyboard/mouse into the game camera or play controls.
        return message is 0x100 or 0x101 or 0x104 or 0x105;
    }
    private void ToggleComponentInspector()
    {
        if (componentWindow != 0 && NativeDemo.Visible(componentWindow) != 0)
        { NativeDemo.Show(componentWindow, 0); componentWindowChanged = true; }
        else ShowComponentInspector();
    }
    private void CloseComponentInspector()
    {
        if (componentWindow != 0) { Windows.Remove(componentWindow); NativeDemo.Destroy(componentWindow); }
        componentWindow = componentEdit = 0;
    }
}

internal static partial class ComponentNative
{
    [DllImport("user32.dll", EntryPoint = "GetWindowTextW", CharSet = CharSet.Unicode)]
    internal static extern int ReadText(nint window, StringBuilder text, int maximum);
    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextLengthW")] internal static partial int TextLength(nint window);
    [LibraryImport("user32.dll", EntryPoint = "MoveWindow")] internal static partial int Move(nint window, int x, int y, int width, int height, int repaint);
    [LibraryImport("gdi32.dll", EntryPoint = "GetStockObject")] internal static partial nint StockObject(int index);
}
