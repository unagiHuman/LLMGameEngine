using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Engine.Authoring;
using Engine.Commands;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Rendering.Vulkan;
using Engine.Simulation;

namespace Engine.DebugConsole;

internal sealed unsafe class GameViewHost : IDisposable
{
    internal const int PlayId = 101, PauseId = 102, StepId = 103, ResetId = 104, CaptureId = 105, ReloadId = 106, HierarchyId = 107,
        ApplyRuntimeId = 109, RuntimePositionId = 110;
    private static readonly Dictionary<nint, GameViewHost> Hosts = [];
    private readonly Dictionary<int, nint> controls = [];
    private readonly string className = "LlmGameView-" + Guid.NewGuid().ToString("N");
    private readonly nint module;
    private readonly string scenePath, output;
    private readonly string? commit;
    private readonly SceneRenderer renderer;
    private readonly FileEvidence[] buildArtifacts;
    private readonly FileEvidence? runtimeHost;
    private string sourceHash;
    private nint window;
    private nint inspector;
    private long frameNumber;
    private int captures;
    private bool runtimeDraftDirty, syncingRuntimeDraft;
    private string draftTick = "0";
    private EntityHandle? draftHandle;
    internal RuntimeSession Session { get; }
    internal byte[] Rgba { get; private set; } = [];
    internal FrameBundle Bundle { get; private set; } = null!;
    internal string InspectorText { get; private set; } = "";
    internal int PaintCalls { get; private set; }
    internal int NativePaintDcCount { get; private set; }
    internal int GdiCopiedScanlines { get; private set; }
    internal Dictionary<int, int> RoutedCommands { get; } = [];
    internal string? LastError { get; private set; }
    internal RuntimeEditResult? LastRuntimeEdit { get; private set; }
    internal List<string> CaptureDirectories { get; } = [];
    internal int ControlCount => controls.Count + 1;
    internal int CoreControlCount => controls.Keys.Count(id => id is >= PlayId and <= HierarchyId) + 1;
    internal bool HasNativeRuntimeControls => NativeWindow.IsWindow(controls[ApplyRuntimeId]) != 0 && NativeWindow.IsWindow(controls[RuntimePositionId]) != 0;
    internal bool HasNativeWindow => window != 0 && NativeWindow.IsWindow(window) != 0;

    internal GameViewHost(string scene, string vertex, string fragment, string outputDirectory, string? sourceCommit, bool hidden)
    {
        scenePath = Path.GetFullPath(scene); output = outputDirectory; commit = sourceCommit;
        (SceneIr initial, string initialSourceHash) = LoadScene(); sourceHash = initialSourceHash; Session = new(initial);
        buildArtifacts = FrameBundle.BuildArtifacts();
        runtimeHost = Environment.ProcessPath is string process && File.Exists(process) ? new(process, FrameBundle.Hash(File.ReadAllBytes(process))) : null;
        renderer = new(vertex, fragment); module = NativeWindow.Module(null);
        nint name = Marshal.StringToHGlobalUni(className);
        try
        {
            var nativeClass = new NativeWindow.WindowClass
            {
                Procedure = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint>)&Procedure,
                Instance = module, ClassName = name, Background = (nint)6
            };
            if (NativeWindow.Register(ref nativeClass) == 0) throw new InvalidOperationException("RegisterClassW failed: " + Marshal.GetLastPInvokeError());
            window = NativeWindow.Create(hidden ? 0x08000000u : 0, className, "C# Engine GameView — one-axis debug proxy", 0x02cf0000,
                100, 100, 1100, 650, 0, 0, module, 0);
            if (window == 0) throw new InvalidOperationException("CreateWindowExW failed: " + Marshal.GetLastPInvokeError());
            Hosts.Add(window, this);
            string[] buttons = ["Play", "Pause", "Step", "Reset", "Capture", "Reload saved"];
            for (int i = 0; i < buttons.Length; i++) controls.Add(PlayId + i, Child("BUTTON", buttons[i], 0, 10 + i * 115, 10, 110, 35, PlayId + i));
            controls.Add(HierarchyId, Child("LISTBOX", "", 0x00800001, 10, 70, 200, 512, HierarchyId));
            inspector = Child("STATIC", "", 0, 750, 70, 320, 435, 108);
            controls.Add(RuntimePositionId, Child("EDIT", "", 0x00800080, 750, 530, 140, 30, RuntimePositionId));
            NativeWindow.Send(controls[RuntimePositionId], 0x00c5, 131, 0); // EM_SETLIMITTEXT: bounded decimal draft.
            controls.Add(ApplyRuntimeId, Child("BUTTON", "Apply runtime", 0, 900, 525, 165, 35, ApplyRuntimeId));
            RefreshHierarchy();
            if (initial.Entities.Count > 0) SelectIndex(0);
            Render();
            if (!hidden) { NativeWindow.Show(window, 1); NativeWindow.SetTimer(window, 1, 16, 0); NativeWindow.Update(window); }
        }
        catch { Dispose(); throw; }
        finally { Marshal.FreeHGlobal(name); }
    }

    private nint Child(string type, string text, uint style, int x, int y, int width, int height, int id)
    {
        nint child = NativeWindow.Create(0, type, text, 0x50000000 | style, x, y, width, height, window, (nint)id, module, 0);
        if (child == 0) throw new InvalidOperationException("Native control creation failed: " + Marshal.GetLastPInvokeError());
        return child;
    }
    private (SceneIr Scene, string Hash) LoadScene()
    {
        byte[] bytes;
        using (var input = new FileStream(scenePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            if (input.Length > SceneSchema.MaximumInputBytes) throw new InvalidDataException("Scene source exceeds the input byte limit.");
            bytes = new byte[(int)input.Length]; input.ReadExactly(bytes);
        }
        int offset = bytes.Length >= 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf ? 3 : 0;
        SceneCompilation compilation = SceneCompiler.Compile(new System.Text.UTF8Encoding(false, true).GetString(bytes.AsSpan(offset)));
        if (!compilation.Success) throw new InvalidDataException(string.Join("; ", compilation.Diagnostics.Select(d => d.Code + " " + d.Path)));
        return (compilation.Scene!, FrameBundle.Hash(bytes));
    }
    private void RefreshHierarchy()
    {
        NativeWindow.Send(controls[HierarchyId], NativeWindow.ListReset, 0, 0);
        foreach (BodyState body in Session.QueryCanonical())
        {
            nint text = Marshal.StringToHGlobalUni(body.Name + "  " + body.Id);
            try { NativeWindow.Send(controls[HierarchyId], NativeWindow.ListAdd, 0, text); }
            finally { Marshal.FreeHGlobal(text); }
        }
    }
    internal void SelectIndex(int index)
    {
        NativeWindow.Send(controls[HierarchyId], NativeWindow.ListSetSelection, (nuint)index, 0);
        NativeWindow.Send(window, NativeWindow.Command, (nuint)((1 << 16) | HierarchyId), controls[HierarchyId]);
    }
    internal void Click(int id) => NativeWindow.Send(controls[id], NativeWindow.ButtonClick, 0, 0);
    internal void TimerMessage() => NativeWindow.Send(window, NativeWindow.Timer, 1, 0);
    internal void PaintMessage() => NativeWindow.Send(window, NativeWindow.Paint, 0, 0);
    internal string ReadNativeInspector()
    {
        char* buffer = stackalloc char[4096];
        int count = NativeWindow.GetText(inspector, buffer, 4096);
        return new string(buffer, 0, count);
    }
    internal void SetRuntimePositionDraft(string text) => NativeWindow.Text(controls[RuntimePositionId], text);
    internal string ReadNativeRuntimePosition()
    {
        char* buffer = stackalloc char[132];
        int count = NativeWindow.GetText(controls[RuntimePositionId], buffer, 132);
        return new string(buffer, 0, count);
    }
    internal int NativeHierarchyCount => (int)NativeWindow.Send(controls[HierarchyId], 0x18b, 0, 0);
    private void Route(int id)
    {
        RoutedCommands[id] = RoutedCommands.TryGetValue(id, out int count) ? count + 1 : 1;
        switch (id)
        {
            case PlayId: Session.Play(); break;
            case PauseId: Session.Pause(); break;
            case StepId: Session.Step(); break;
            case ResetId: Session.Reset(); runtimeDraftDirty = false; LastRuntimeEdit = null; break;
            case CaptureId:
                string capture = Path.Combine(output, "capture-" + (++captures).ToString("D4", CultureInfo.InvariantCulture));
                Bundle.Save(capture, Rgba); CaptureDirectories.Add(capture); break;
            case ReloadId:
                (SceneIr scene, string hash) = LoadScene(); Session.Reload(scene); sourceHash = hash; RefreshHierarchy();
                runtimeDraftDirty = false; LastRuntimeEdit = null;
                if (Session.Selection.HasValue)
                {
                    int selected = Session.QueryCanonical().Select(b => b.Id).ToList().IndexOf(Session.Selection.Value);
                    NativeWindow.Send(controls[HierarchyId], NativeWindow.ListSetSelection, (nuint)selected, 0);
                }
                break;
            case HierarchyId:
                int index = (int)NativeWindow.Send(controls[HierarchyId], NativeWindow.ListGetSelection, 0, 0);
                var bodies = Session.QueryCanonical(); if (index >= 0 && index < bodies.Count) Session.Select(bodies[index].Id);
                runtimeDraftDirty = false; LastRuntimeEdit = null; break;
            case ApplyRuntimeId:
                LastRuntimeEdit = Session.EditSelected(draftTick, new(Position: ReadNativeRuntimePosition()), draftHandle);
                if (LastRuntimeEdit.Success || LastRuntimeEdit.Diagnostics.Any(d => d.Code == "TICK_CONFLICT")) runtimeDraftDirty = false;
                break;
        }
        Render();
    }
    private void Render()
    {
        CanonicalWorldState state = Session.CaptureState();
        Rgba = renderer.Capture(Session.QueryCanonical().Select(b => new SceneProxy(b.Id.ToString(), b.PositionRaw, b.RadiusRaw, Session.Selection == b.Id)).ToArray());
        Bundle = new()
        {
            FrameNumber = (++frameNumber).ToString(CultureInfo.InvariantCulture), Tick = state.Tick.ToString(CultureInfo.InvariantCulture),
            SceneRevision = Session.SavedScene.Revision.ToString(CultureInfo.InvariantCulture), SceneId = Session.SavedScene.SceneId,
            SavedSourceSha256 = sourceHash, SourceCommit = commit, SourceCommitReason = commit is null ? "Not supplied by harness." : "Supplied by the source verification harness; matched there to the compiled source.",
            SelectedEntityId = Session.Selection?.ToString(), CanonicalState = state.CanonicalJson, StateSha256 = state.Sha256,
            RgbaSha256 = FrameBundle.Hash(Rgba), VertexShaderSha256 = renderer.VertexSha256, FragmentShaderSha256 = renderer.ActiveFragmentSha256,
            Device = renderer.DeviceInfo, AppArtifacts = buildArtifacts, AppBuildHash = FrameBundle.BuildHash(buildArtifacts), RuntimeHost = runtimeHost,
            RuntimeHostReason = runtimeHost is null ? "Environment.ProcessPath did not identify an existing runtime host file." : null
        };
        AuthoringEntityIr? saved = Session.SelectedSaved; BodyState? runtime = Session.SelectedRuntime;
        if (!runtimeDraftDirty)
        {
            draftTick = Session.Tick.ToString(CultureInfo.InvariantCulture); draftHandle = runtime?.Handle;
            syncingRuntimeDraft = true;
            try { NativeWindow.Text(controls[RuntimePositionId], runtime is null ? "" : Fix64.FromRaw(runtime.PositionRaw).ToString()); }
            finally { syncingRuntimeDraft = false; }
        }
        string editStatus = LastRuntimeEdit is null ? "" : "\r\nRuntime edit: " + LastRuntimeEdit.Status + " " + string.Join(",", LastRuntimeEdit.Diagnostics.Select(d => d.Code));
        InspectorText = $"Tick {Session.Tick}\r\nRevision {Session.SavedScene.Revision}\r\n{Session.Selection}\r\n\r\nSaved (read only)\r\nName: {saved?.Name}\r\nPosition raw: {saved?.PositionRaw}\r\nVelocity raw: {saved?.VelocityRaw}\r\nRadius raw: {saved?.RadiusRaw}\r\n\r\nRuntime\r\nPosition raw: {runtime?.PositionRaw}\r\nVelocity raw: {runtime?.VelocityRaw}\r\nRadius raw: {runtime?.RadiusRaw}\r\n\r\n{(Session.IsPlaying ? "Playing" : "Paused")}\r\nReal GPU one-axis debug proxies\r\nRuntime position decimal draft below{editStatus}";
        NativeWindow.Text(inspector, InspectorText); NativeWindow.Invalidate(window, 0, 0); NativeWindow.Update(window);
    }
    private void PaintWindow()
    {
        nint dc = NativeWindow.BeginPaint(window, out NativeWindow.PaintData paint); PaintCalls++;
        try
        {
            if (dc == 0) throw new InvalidOperationException("BeginPaint did not return a native DC.");
            NativePaintDcCount++;
            if (Rgba.Length == 0) return;
            byte[] bgra = Rgba.ToArray();
            for (int i = 0; i < bgra.Length; i += 4) (bgra[i], bgra[i + 2]) = (bgra[i + 2], bgra[i]);
            var bitmap = new NativeWindow.BitmapInfo { Size = 40, Width = 256, Height = -256, Planes = 1, Bits = 32, ImageBytes = (uint)bgra.Length };
            nint memoryDc = NativeWindow.CreateDc(dc);
            if (memoryDc == 0) throw new InvalidOperationException("CreateCompatibleDC failed.");
            nint dib = 0, previous = 0;
            try
            {
                var surface = new NativeWindow.BitmapInfo { Size = 40, Width = 512, Height = -512, Planes = 1, Bits = 32, ImageBytes = 512 * 512 * 4 };
                dib = NativeWindow.CreateBitmap(memoryDc, ref surface, 0, out _, 0, 0);
                if (dib == 0) throw new InvalidOperationException("CreateDIBSection failed.");
                previous = NativeWindow.SelectObject(memoryDc, dib);
                int copied;
                fixed (byte* data = bgra) copied = NativeWindow.Stretch(memoryDc, 0, 0, 512, 512, 0, 0, 256, 256, data, ref bitmap, 0, 0x00cc0020);
                if (copied <= 0) throw new InvalidOperationException("StretchDIBits did not copy scanlines.");
                GdiCopiedScanlines += copied;
                if (NativeWindow.Copy(dc, 220, 70, 512, 512, memoryDc, 0, 0, 0x00cc0020) == 0)
                    throw new InvalidOperationException("BitBlt of the readback canvas failed.");
            }
            finally
            {
                if (previous != 0) NativeWindow.SelectObject(memoryDc, previous);
                if (dib != 0) NativeWindow.DeleteObject(dib);
                NativeWindow.DeleteDc(memoryDc);
            }
        }
        finally { NativeWindow.EndPaint(window, ref paint); }
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint Procedure(nint window, uint message, nuint wParam, nint lParam)
    {
        if (!Hosts.TryGetValue(window, out GameViewHost? host)) return NativeWindow.Default(window, message, wParam, lParam);
        try
        {
            if (message == NativeWindow.Command)
            {
                int id = (int)(wParam & 0xffff), notification = (int)((wParam >> 16) & 0xffff);
                if (id == RuntimePositionId)
                { if (notification == 0x300 && !host.syncingRuntimeDraft) host.runtimeDraftDirty = true; return 0; }
                if (id == HierarchyId && notification == 1 || id is >= PlayId and <= ReloadId && notification == 0 || id == ApplyRuntimeId && notification == 0)
                { host.Route(id); return 0; }
            }
            if (message == NativeWindow.Timer) { if (host.Session.Advance()) host.Render(); return 0; }
            if (message == NativeWindow.Paint) { host.PaintWindow(); return 0; }
            if (message == NativeWindow.Destroy) { NativeWindow.Quit(0); return 0; }
        }
        catch (Exception e) { host.LastError = e.GetType().Name + ": " + e.Message; host.Session.Pause(); }
        return NativeWindow.Default(window, message, wParam, lParam);
    }
    internal void MessageLoop()
    {
        while (true)
        {
            int result = NativeWindow.GetMessage(out NativeWindow.Message message, 0, 0, 0);
            if (result == 0) break; if (result < 0) throw new InvalidOperationException("GetMessageW failed.");
            NativeWindow.Translate(ref message); NativeWindow.Dispatch(ref message);
        }
    }
    public void Dispose()
    {
        if (window != 0) { NativeWindow.KillTimer(window, 1); NativeWindow.DestroyWindow(window); Hosts.Remove(window); window = 0; }
        NativeWindow.Unregister(className, module); renderer.Dispose();
    }
}
