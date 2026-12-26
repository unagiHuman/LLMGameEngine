using System.Numerics;
using Engine.Assets;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Platform.Ios;
using Engine.Platform.Windows;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

using PointerSample = Engine.Gameplay.PointerSample;

namespace Samples.LanternTrail.Ios;

/// <summary>Lantern Trail with two thumbs: the left one steers from where it lands, the right one holds the dash button.</summary>
internal class TrailPhone : IosGame
{
    // The camera looks along (-8.4, 13.85); a push up on the stick goes there, a push right goes to its right.
    private static readonly Vector2 Forward = Vector2.Normalize(new(-8.4f, 13.85f)), Right = new(-Forward.Y, Forward.X);
    protected TrailGame Game = new();
    protected ForwardWindowPresenter Presenter = null!;
    protected ForwardRenderer Renderer = null!;
    protected readonly AudioMixer Mixer = new();
    protected readonly UiInteraction Interaction = new();
    protected UiLayoutFrame Layout = null!;
    protected UiWidgetHandle DashButton, MuteButton, RestartButton, LicenseButton, AgainButton;
    protected long PlayTicks, BestTicks;
    protected bool Muted;
    // The clock makes a new text every second; keep only a few of the old ones.
    private readonly TextAssetCache texts = new(maximumTextureBytes: 4 * 1024 * 1024);
    private DevelopmentPipelinePackage package = null!;
    private TrailScene scene = null!;
    private AudioClip music = null!, effect = null!;
    private UiDocument ui = null!;
    private UiWidgetHandle status, stickBase, stickKnob, result, resultText;
    private Texture2DAsset disc = null!;
    private PointerKey? stick;
    private Vector2 stickCenter, stickPush;
    private string shownStatus = "", shownResult = "";
    private double accumulator;
    private long lights;
    private bool won;

    protected virtual string SaveName => "trail.save";
    private float Points(float points) => points * Screen.Scale;
    protected static Vector2 ToScreen(Vector2 world) => new(Vector2.Dot(world, Right), -Vector2.Dot(world, Forward));

    public override void Start()
    {
        package = DevelopmentPipelinePackage.Load(File.ReadAllBytes(Path.Combine(IosGameHost.BundleDirectory, "trail.dpv")));
        disc = Disc(); Connect();
        Mixer.AddBus("music", 250); Mixer.AddBus("sfx", 450);
        music = WaveAudioImport.FromBytes(AudioAssets.Music()).Clip; effect = WaveAudioImport.FromBytes(AudioAssets.Effect()).Clip;
        Load(); Mixer.SetMuted(Muted);
        scene = new(Game.State, new string('0', 64)); BuildUi();
        Mixer.Play(music, new(Loop: true, Bus: "music")); Audio = new(Mixer);
    }
    /// <summary>The screen has three pixels per point. Under steady work iOS slows the GPU down, up to 2.5 times: at three pixels after twenty seconds,
    /// at 2.5 after three minutes, and both then miss the 60 Hz frame. The presenter enlarges the image.</summary>
    protected virtual float PixelsPerPoint => 2;
    protected (int Width, int Height) RenderSize => ((int)MathF.Round(Screen.Width * PixelsPerPoint / Screen.Scale), (int)MathF.Round(Screen.Height * PixelsPerPoint / Screen.Scale));
    private void Connect()
    {
        string shaders = Path.Combine(IosGameHost.BundleDirectory, "shaders");
        Renderer = package.CreateGpuPresentationRenderer(RenderSize.Width, RenderSize.Height, new UiOverlayShaderPaths(Path.Combine(shaders, "ui-overlay.vert.spv"), Path.Combine(shaders, "ui-overlay.frag.spv")));
        Presenter = Renderer.CreateWindowPresenter(Screen.Layer);
    }
    private void Disconnect() { Presenter.Dispose(); Renderer.Dispose(); }

    public override void Frame(IReadOnlyList<PointerSample> pointers, double seconds)
    {
        foreach (var pointer in pointers) Touch(pointer);
        accumulator = Math.Min(accumulator + seconds, .125);
        var input = Input();
        while (accumulator >= 1d / TrailGame.TicksPerSecond) { accumulator -= 1d / TrailGame.TicksPerSecond; Step(input); }
        ShowStatus();
        Layout = ui.Layout(Screen.Width, Screen.Height); Apply(Interaction.Refresh(Layout, new(Screen.Width, Screen.Height)));
        var frame = scene.Bind(Game.Capture(), TrailLook.Day, Game.World.Save(), aspect: (float)Screen.Width / Screen.Height).WithOverlay(Layout.Draw(Interaction));
        Present(frame);
    }
    protected virtual void Present(RenderSceneFrame frame) => Presenter.BeginPresent(frame);

    private void Step(TrailInput input)
    {
        if (!won && (PlayTicks > 0 || input.X != 0 || input.Z != 0)) PlayTicks++;
        Game.Step(input);
        var progress = Game.Capture().Get("progress"); long count = progress.Read(Game.State.Count); bool wins = progress.Read(Game.State.Won);
        if (count > lights || wins && !won) Mixer.Play(effect, new(Bus: "sfx"));
        if (wins && !won) { if (BestTicks == 0 || PlayTicks < BestTicks) BestTicks = PlayTicks; won = true; Save(); }
        lights = count;
    }
    private TrailInput Input()
    {
        bool dash = Interaction.IsPressed(DashButton);
        if (stickPush.Length() < Points(12)) return new(0, 0, dash);
        var world = Right * stickPush.X - Forward * stickPush.Y; // screen y grows downward
        int step = (int)MathF.Round(MathF.Atan2(world.Y, world.X) / (MathF.PI / 4));
        return new(Math.Sign(MathF.Round(MathF.Cos(step * MathF.PI / 4), 3)), Math.Sign(MathF.Round(MathF.Sin(step * MathF.PI / 4), 3)), dash);
    }

    private void Touch(PointerSample sample)
    {
        if (sample.Kind == PointerEventKind.CancelAll) { stick = null; stickPush = default; }
        if (sample.Pointer == stick)
        {
            var push = sample.Position - stickCenter; float reach = Points(52);
            stickPush = push.Length() > reach ? push / push.Length() * reach : push;
            if (sample.Kind is PointerEventKind.Up or PointerEventKind.Cancel) { stick = null; stickPush = default; }
            MoveStick(); return;
        }
        var answer = Interaction.ProcessPointer(sample, Layout, new(Screen.Width, Screen.Height)); Apply(answer);
        if (!answer.Handled && stick is null && sample.Kind == PointerEventKind.Down && sample.Position.X < Screen.Width * .5f)
        { stick = sample.Pointer; stickCenter = sample.Position; stickPush = default; }
        MoveStick();
    }
    private void Apply(UiInputResult answer)
    {
        foreach (var e in answer.Events)
        {
            if (e.Kind != UiEventKind.Activated) continue;
            if (e.Target == MuteButton) { Muted = !Muted; Mixer.SetMuted(Muted); ui.SetImage(MuteButton, MuteLabel()); }
            else if (e.Target == LicenseButton) IosGameHost.ShowText("ライセンス", File.ReadAllText(Path.Combine(IosGameHost.BundleDirectory, "THIRD-PARTY-NOTICES.txt")), "閉じる");
            else if (e.Target == RestartButton || e.Target == AgainButton) { Game = new(); scene = new(Game.State, new string('0', 64)); PlayTicks = 0; lights = 0; won = false; accumulator = 0; Save(); }
        }
    }

    // ---- interface: sizes in points, positions inside the safe area
    private Texture2DAsset Text(string text, float width, float height, float size, TextAlignment alignment = TextAlignment.Center)
        => texts.GetOrCook(text, new(FontSize: Points(size), Width: (int)Points(width), Height: (int)Points(height), Alignment: alignment, Wrap: false)).Texture;
    private Texture2DAsset MuteLabel() => Text(Muted ? "音を出す" : "音を消す", 96, 28, 17);
    private void BuildUi()
    {
        ui = new(); shownStatus = shownResult = ""; var safe = Screen.SafeArea; float edge = Points(12);
        float left = Math.Max(edge, safe.Left), right = Math.Max(edge, safe.Right), top = Math.Max(edge, safe.Top), bottom = Math.Max(edge, safe.Bottom);
        UiRectTransform At(Vector2 corner, float width, float height, float x, float y)
            => UiRectTransform.Anchored(corner, corner, new(Points(width), Points(height)), new(corner.X == 0 ? left + Points(x) : -right - Points(x), corner.Y == 0 ? top + Points(y) : -bottom - Points(y)));
        status = ui.AddImage("status", At(Vector2.Zero, 230, 40, 0, 0), Text(" ", 230, 40, 22, TextAlignment.Leading));
        RestartButton = ui.AddButton("restart", At(new(1, 0), 120, 48, 0, 0), Text("最初から", 96, 28, 17));
        MuteButton = ui.AddButton("mute", At(new(1, 0), 120, 48, 132, 0), MuteLabel());
        LicenseButton = ui.AddButton("license", At(new(1, 0), 120, 48, 264, 0), Text("ライセンス", 96, 28, 17));
        var round = new UiButtonStyle { Normal = Vector4.Zero, Hover = Vector4.Zero, Pressed = Vector4.Zero, Disabled = Vector4.Zero, Focus = Vector4.Zero, Padding = Vector2.Zero };
        ui.AddImage("dash-disc", At(Vector2.One, 104, 104, 16, 16), disc, color: new(.95f, .62f, .2f, .35f));
        DashButton = ui.AddButton("dash", At(Vector2.One, 104, 104, 16, 16), Text("ダッシュ", 104, 31, 19), style: round);
        stickBase = ui.AddImage("stick-base", UiRectTransform.Fixed(0, 0, 1, 1), disc, color: new(1, 1, 1, .16f));
        stickKnob = ui.AddImage("stick-knob", UiRectTransform.Fixed(0, 0, 1, 1), disc, color: new(1, 1, 1, .5f));
        result = ui.AddPanel("result", UiRectTransform.Anchored(new(.5f), new(.5f), new(Points(330), Points(170))), new(.012f, .022f, .04f, .92f), blocksInput: true);
        resultText = ui.AddImage("result-text", UiRectTransform.Fixed(Points(15), Points(12), Points(300), Points(84)), Text(" ", 300, 84, 22), result);
        AgainButton = ui.AddButton("again", UiRectTransform.Fixed(Points(75), Points(108), Points(180), Points(48)), Text("もう一度", 150, 31, 19), result);
        ui.SetVisible(result, false); MoveStick();
        Layout = ui.Layout(Screen.Width, Screen.Height);
    }
    private void MoveStick()
    {
        // At rest it shows where the left thumb goes.
        var center = stick is null ? new Vector2(Math.Max(Points(12), Screen.SafeArea.Left) + Points(84), Screen.Height - Math.Max(Points(12), Screen.SafeArea.Bottom) - Points(76)) : stickCenter;
        UiRectTransform Around(Vector2 at, float radius) => UiRectTransform.Fixed(at.X - Points(radius), at.Y - Points(radius), Points(2 * radius), Points(2 * radius));
        ui.SetTransform(stickBase, Around(center, 60)); ui.SetTransform(stickKnob, Around(center + stickPush, 27));
    }
    private static string Seconds(long ticks) => (ticks / (double)TrailGame.TicksPerSecond).ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
    private void ShowStatus()
    {
        string text = $"灯り {lights}/3　　{PlayTicks / TrailGame.TicksPerSecond} 秒";
        if (text != shownStatus) ui.SetImage(status, Text(shownStatus = text, 230, 40, 22, TextAlignment.Leading));
        ui.SetVisible(result, won);
        text = won ? $"門をぬけた！\n{Seconds(PlayTicks)} 秒（最高 {Seconds(BestTicks)} 秒）" : "";
        if (won && text != shownResult) ui.SetImage(resultText, Text(shownResult = text, 300, 84, 22));
    }
    private static Texture2DAsset Disc()
    {
        const int size = 192; var rgba = new byte[size * size * 4]; Array.Fill(rgba, (byte)255);
        for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
            rgba[(y * size + x) * 4 + 3] = (byte)(255 * Math.Clamp(size / 2f - new Vector2(x + .5f - size / 2f, y + .5f - size / 2f).Length(), 0, 1));
        return new(size, size, rgba, TextureColorSpace.Srgb, TextureFilter.Linear);
    }

    // ---- pauses, window changes and saves
    public override void Suspend() { Presenter.DiscardForPause(); Save(); }
    public override void Resized() { Disconnect(); Connect(); stick = null; stickPush = default; Interaction.CancelAll(); BuildUi(); }
    public override void AudioLost() { try { Audio?.Dispose(); } catch (GameException) { } Audio = new(Mixer); }
    public override void Stop() { Save(); try { Mixer.StopAll(); Audio?.Dispose(); } finally { Disconnect(); } }

    protected void Save() => IosGameHost.WriteSave(SaveName, new TrailSave(Game.World.Save(), PlayTicks, BestTicks, Muted).Encode());
    private void Load()
    {
        string path = Path.Combine(IosGameHost.SaveDirectory, SaveName);
        if (!File.Exists(path)) return;
        try
        {
            var save = TrailSave.Decode(File.ReadAllBytes(path)) ?? throw new InvalidDataException("TRAIL_SAVE_DAMAGED");
            BestTicks = save.BestTicks; Muted = save.Muted; Game.World.Restore(save.World); PlayTicks = save.PlayTicks;
            var progress = Game.Capture().Get("progress"); lights = progress.Read(Game.State.Count); won = progress.Read(Game.State.Won);
        }
        catch (Exception error) when (error is InvalidDataException or GameException or Engine.Simulation.Authoring.LogicAuthoringException or ArgumentException)
        {
            // Keep the file for a later look; the game starts from the beginning.
            Console.WriteLine("TRAIL_SAVE_REFUSED " + error.Message); File.Move(path, path + ".refused", true); Game = new(); PlayTicks = 0;
        }
    }
}
