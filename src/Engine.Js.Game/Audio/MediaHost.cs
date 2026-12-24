using Engine.Assets.WebAudio;
using Microsoft.JavaScript.NodeApi;

namespace Engine.Js.Game.Audio;

/// <summary>The page's &lt;video&gt; and &lt;audio&gt; elements (globalThis.__media, used by js/engine/media.js), one <see cref="MediaPlayer"/> each. One host per page
/// load: a reload stops the old page's.</summary>
internal sealed class MediaHost(WebAudioHost audio, bool stepped) : IDisposable
{
    private readonly Dictionary<int, MediaPlayer> players = [];
    private int made; private long pictures;

    public JSValue Bind()
    {
        var o = JSValue.CreateObject();
        MediaPlayer Of(JSCallbackArgs a) => players[a[0].GetValueInt32()];
        void On(string name, Func<JSCallbackArgs, JSValue> f) => o[name] = JSValue.CreateFunction(name, a => f(a));
        On("make", a => { players[++made] = new MediaPlayer(stepped); return made; });
        o["stepped"] = stepped;
        // A file by its path, or bytes with their type (data: and blob:).
        On("load", a => { if (a[1].IsString()) Of(a).Load((string)a[1], null, ""); else Of(a).Load(null, a[2].GetTypedArrayData<byte>().ToArray(), (string)a[3]); return JSValue.Undefined; });
        On("unload", a => { Of(a).Unload(); return JSValue.Undefined; });
        On("free", a => { if (players.Remove(a[0].GetValueInt32(), out var p)) p.Dispose(); return JSValue.Undefined; });
        On("play", a => { Of(a).Play((bool)a[1]); return JSValue.Undefined; });
        On("seek", a => { Of(a).Seek(a[1].GetValueDouble()); return JSValue.Undefined; });
        On("sound", a => { var t = Of(a).Track; t.Volume = (float)a[1].GetValueDouble(); t.Rate = (float)a[2].GetValueDouble(); return JSValue.Undefined; });
        On("attach", a => { audio.Attach(a[1].GetValueInt32(), a[2].GetValueInt32(), Of(a).Track); return JSValue.Undefined; });
        On("message", a => (Of(a).Error ?? Of(a).Notice) is { } m ? JSValue.CreateStringUtf16(m) : JSValue.Null);
        On("pixels", a => JSValue.CreateExternalArrayBuffer<byte>(Of(a).Pixels(a[1].GetValueInt32()).AsMemory()));
        // Once a frame: stage, width, height, buffer, video, audio, seeking, ended, waiting, duration, position, the picture's time, pictures shown.
        On("tick", a =>
        {
            var s = Of(a).Tick(a[1].GetValueDouble()); var to = a[2].GetTypedArrayData<double>(); pictures += s.Pictures > to[12] ? 1 : 0;
            to[0] = s.Stage; to[1] = s.Width; to[2] = s.Height; to[3] = s.Buffer; to[4] = s.Video ? 1 : 0; to[5] = s.Audio ? 1 : 0; to[6] = s.Seeking ? 1 : 0; to[7] = s.Ended ? 1 : 0; to[8] = s.Waiting ? 1 : 0;
            to[9] = s.Duration; to[10] = s.Position; to[11] = s.PictureTime; to[12] = s.Pictures; return JSValue.Undefined;
        });
        return o;
    }

    /// <summary>For the summary JSON (null when the page made no element).</summary>
    public Dictionary<string, object> Stats() => made == 0 ? null : new() { ["elements"] = made, ["kept"] = players.Count, ["readerThreads"] = MediaPlayer.Live, ["pictures"] = pictures };
    public void Dispose() { foreach (var p in players.Values) p.Dispose(); players.Clear(); }
}
