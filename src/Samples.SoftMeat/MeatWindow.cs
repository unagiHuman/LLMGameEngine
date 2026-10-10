using System.Runtime.InteropServices;
using Engine.Rendering.PipelineProbe;

namespace Samples.SoftMeat;

internal sealed record ButtonEdge(string Kind,int X,int Y,bool Shallow=false,string? Reason=null);
internal sealed record MouseState(int X, int Y, int Width, int Height, bool Left, bool Right, bool Middle,
    bool Shallow, bool Reset, bool Capture, bool Close, bool Cancelled=false,
    bool LeftPressed=false, bool LeftReleased=false, bool RightPressed=false, bool RightReleased=false,
    int DownX=0,int DownY=0,int UpX=0,int UpY=0,bool RightPressShallow=false,int LeftDownX=0,int LeftDownY=0,
    ButtonEdge[]? Edges=null,bool SliceTrigger=false);

// Input belongs to this sample. The existing Vulkan presenter owns the image.
internal sealed class MeatWindow : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate nint Procedure(nint hwnd, uint message, nuint wp, nint lp);
    [DllImport("user32.dll")] private static extern nint SetCapture(nint window);
    [DllImport("user32.dll")] private static extern nint GetCapture();
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern nint SetFocus(nint window);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window, out NativeDemo.Rect rect);
    private static readonly Dictionary<nint, MeatWindow> Windows = [];
    private readonly Procedure procedure = Route;
    private readonly string className = "SoftMeat-" + Guid.NewGuid().ToString("N");
    private readonly nint instance = NativeDemo.Module(null);
    private nint parent;
    private bool registered, left, right, middle, shallow, reset, capture, close, cancelled;
    private int x = 720, y = 405;
    private bool leftPressed,leftReleased,rightPressed,rightReleased;
    private int downX,downY,upX,upY;
    private int leftDownX,leftDownY;
    private bool rightPressShallow;
    private bool sliceTrigger;
    private readonly List<ButtonEdge> edges=[];
    internal nint Image { get; private set; }
    internal MeatWindow()
    {
        try
        {
            NativeDemo.Dpi(-4);
            nint name = Marshal.StringToHGlobalUni(className);
            try
            {
                var wc = new NativeDemo.WindowClass { Procedure = Marshal.GetFunctionPointerForDelegate(procedure), Instance = instance, ClassName = name };
                if (NativeDemo.Register(ref wc) == 0) throw new InvalidOperationException("MEAT_WINDOW_REGISTER");
                registered = true;
            }
            finally { Marshal.FreeHGlobal(name); }
            parent = NativeDemo.Create(0, className, "Soft meat | Left: grab | Right drag: cut | Shift: shallow | Middle: orbit | R: reset | C: capture | Esc: close",
                0x10ca0000, 80, 40, 1456, 849, 0, 0, instance, 0);
            if (parent == 0) throw new InvalidOperationException("MEAT_WINDOW_CREATE");
            Windows.Add(parent, this);
            Image = NativeDemo.Create(0, className, "Soft meat GPU", 0x50000000, 0, 0, 1440, 810, parent, 0, instance, 0);
            if (Image == 0) throw new InvalidOperationException("MEAT_VIEW_CREATE");
            Windows.Add(Image, this);
            NativeDemo.Show(parent, 5); NativeDemo.Show(parent, 5); NativeDemo.Show(Image, 5); NativeDemo.Update(parent);
            Pump();
        }
        catch { Dispose(); throw; }
    }
    internal void Title(string text) => NativeDemo.Text(parent, text);
    internal MouseState TakeInput()
    {
        GetClientRect(Image, out var rect);
        var result = new MouseState(x, y, rect.Right, rect.Bottom, left, right, middle, shallow, reset, capture, close,cancelled,
            leftPressed,leftReleased,rightPressed,rightReleased,downX,downY,upX,upY,rightPressShallow,leftDownX,leftDownY,edges.ToArray(),sliceTrigger);
        reset = capture = cancelled = false;
        leftPressed=leftReleased=rightPressed=rightReleased=false;
        edges.Clear();
        sliceTrigger=false;
        return result;
    }
    private void Edge(string kind,int px,int py)
    {
        if(edges.Count>=64) { Cancel("edge-overflow");return; }
        edges.Add(new(kind,px,py,shallow));
    }
    private void Cancel(string reason)
    {
        left=right=middle=shallow=false;cancelled=true;
        leftPressed=leftReleased=rightPressed=rightReleased=false;
        edges.Clear();edges.Add(new("cancel",x,y,Reason:reason));
        ReleaseCapture();
    }
    internal static void Pump()
    {
        while (NativeDemo.Peek(out var message, 0, 0, 0, 1) != 0)
        { NativeDemo.Translate(ref message); NativeDemo.Dispatch(ref message); }
    }
    private static nint Route(nint hwnd, uint message, nuint wp, nint lp)
    {
        if (Windows.TryGetValue(hwnd, out var window))
        {
            int px = unchecked((short)((long)lp & 0xffff)), py = unchecked((short)(((long)lp >> 16) & 0xffff));
            if (message is 0x200 or 0x201 or 0x202 or 0x204 or 0x205 or 0x207 or 0x208)
            {
                window.x = px; window.y = py;
                if(message is 0x201 or 0x204 or 0x207) SetFocus(hwnd);
                if (message == 0x201) window.left = true;
                if (message == 0x202) window.left = false;
                if (message == 0x204) window.right = true;
                if (message == 0x205) window.right = false;
                if(message==0x201) window.leftPressed=true;
                if(message==0x202) window.leftReleased=true;
                if(message==0x204) window.rightPressed=true;
                if(message==0x205) window.rightReleased=true;
                if(message==0x204) {window.downX=px;window.downY=py;}
                if(message==0x201){window.leftDownX=px;window.leftDownY=py;}
                if(message==0x204)window.rightPressShallow=window.shallow;
                if(message==0x205) {window.upX=px;window.upY=py;}
                if(message==0x201)window.Edge("left-down",px,py);
                if(message==0x202)window.Edge("left-up",px,py);
                if(message==0x204)window.Edge("right-down",px,py);
                if(message==0x205)window.Edge("right-up",px,py);
                if (message == 0x207) window.middle = true;
                if (message == 0x208) window.middle = false;
                // Reacquiring on every move can emit WM_CAPTURECHANGED ourselves.
                if(message is 0x201 or 0x204 or 0x207)
                { if((window.left||window.right||window.middle)&&GetCapture()!=hwnd)SetCapture(hwnd); }
                if(message is 0x202 or 0x205 or 0x208 && !window.left && !window.right && !window.middle)
                    ReleaseCapture();
                return 0;
            }
            if (message == 0x10) { window.close = true; return 0; }
            if (message == 0x100 || message == 0x101)
            {
                if (wp == 0x10) window.shallow = message == 0x100;
                if (message == 0x100)
                {
                    if (wp == 0x1b) window.close = true;
                    if (wp == 0x52 && ((long)lp & (1L << 30)) == 0) window.reset = true;
                    if (wp == 0x43) window.capture = true;
                    if (wp == 0x53 && ((long)lp & (1L << 30)) == 0) window.sliceTrigger = true;
                }
                return 0;
            }
            // Moving focus between our parent and image retains the pressed Shift.
            // Losing focus to another window cancels the unfinished gesture.
            if (message == 0x1f || message == 0x8 &&
                (!Windows.TryGetValue((nint)wp,out var focused) || !ReferenceEquals(window,focused)))
            { window.Cancel(message==0x1f?"cancel-mode":"external-focus-loss"); }
            if(message==0x215 && (window.left||window.right||window.middle) &&
                (!Windows.TryGetValue(lp,out var captured) || !ReferenceEquals(window,captured)))
            {window.Cancel("capture-loss");}
            if (message == 0x14) return 1;
        }
        return NativeDemo.Default(hwnd, message, wp, lp);
    }
    public void Dispose()
    {
        if (Image != 0) { Windows.Remove(Image); NativeDemo.Destroy(Image); Image = 0; }
        if (parent != 0) { Windows.Remove(parent); NativeDemo.Destroy(parent); parent = 0; }
        if (registered) { NativeDemo.Unregister(className, instance); registered = false; }
        GC.KeepAlive(procedure);
    }
}
