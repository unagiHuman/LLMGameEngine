#nullable enable
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Authentication;
using System.Threading.Channels;
using Microsoft.JavaScript.NodeApi;

namespace Engine.Js.Jsc;

/// <summary>http(s) and WebSocket for the JavaScriptCore host: .NET's own client, as Node's is elsewhere. The work is done on other threads;
/// what happened waits in a queue, and <see cref="Drain"/> tells the page (globalThis.__engineNetwork, jsc/web.js) on its own thread, between the frames.
/// Certificates: those the system trusts. No cookies, no proxy, as in the libnode host.</summary>
internal sealed class JscNetwork : IDisposable
{
    // A message the page has not taken yet counts until it does; more than AheadBytes of them, and the socket is not read on (TCP then slows the server).
    private const int LargestMessage = 64 << 20, AheadBytes = 16 << 20; private const long LargestBuffered = 64 << 20;
    private const int DrainAtMost = 1000; // what the page hears between two frames
    private const int Chunk = 64 * 1024, Ahead = 64; // an answer is read this many pieces ahead of the page, which takes them once a frame
    private readonly record struct Told(int Id, string Kind, object? Value = null, object?[]? More = null, int Bytes = 0);
    private abstract class Work : IDisposable
    {
        public readonly CancellationTokenSource Stop = new();
        public virtual void Dispose() => Stop.Cancel();
    }
    private sealed class Asked : Work { public readonly SemaphoreSlim Room = new(Ahead); }
    private readonly record struct Message(byte[] Data, bool Text, int Code, string? Reason);
    private sealed class Socket : Work
    {
        public readonly ClientWebSocket Client = new();
        public readonly Channel<Message> Out = Channel.CreateUnbounded<Message>(new() { SingleReader = true });
        public long Buffered, Waiting; // to be sent; received and not yet taken by the page
        public readonly SemaphoreSlim Taken = new(0, 1);
        public volatile string? Failed;
        public volatile bool Bare; // the page closed it without a code
    }

    private readonly ConcurrentQueue<Told> told = new();
    private readonly ConcurrentDictionary<int, Work> open = new();
    private HttpMessageInvoker? client; // made by the first request or socket
    private int last;
    private bool disposed;

    private void Begin() => client ??= new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseProxy = false, AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(10), PooledConnectionIdleTimeout = TimeSpan.FromSeconds(10),
    });

    /// <summary>The functions jsc/web.js calls (__native.network). In a scope.</summary>
    public JSValue Functions()
    {
        var n = JSValue.CreateObject();
        // request(method, address, [name, value, ...], body | null, redirect) -> id
        n["request"] = JSValue.CreateFunction("request", a =>
        {
            var names = a[2]; int count = names.GetArrayLength(); var headers = new string[count];
            for (int i = 0; i < count; i++) headers[i] = (string)names[i];
            string method = (string)a[0], address = (string)a[1], redirect = (string)a[4];
            byte[]? body = a[3].IsNull() ? null : a[3].GetTypedArrayData<byte>().ToArray();
            var asked = new Asked(); int id = Add(asked);
            Task.Run(() => Ask(id, asked, method, new Uri(address), headers, body, redirect));
            return id;
        });
        n["taken"] = JSValue.CreateFunction("taken", a => { if (open.TryGetValue(a[0].GetValueInt32(), out var w) && w is Asked r) r.Room.Release(); return JSValue.Undefined; });
        n["stop"] = JSValue.CreateFunction("stop", a => { if (open.TryRemove(a[0].GetValueInt32(), out var w)) w.Dispose(); return JSValue.Undefined; });
        // socket(address, [protocol, ...]) -> id
        n["socket"] = JSValue.CreateFunction("socket", a =>
        {
            var s = new Socket(); s.Client.Options.KeepAliveInterval = TimeSpan.Zero;
            for (int i = 0, count = a[1].GetArrayLength(); i < count; i++) s.Client.Options.AddSubProtocol((string)a[1][i]);
            string address = (string)a[0]; int id = Add(s);
            Task.Run(() => Talk(id, s, new Uri(address)));
            return id;
        });
        n["send"] = JSValue.CreateFunction("send", a =>
        {
            if (!open.TryGetValue(a[0].GetValueInt32(), out var w) || w is not Socket s) return JSValue.Undefined;
            byte[] data = a[1].GetTypedArrayData<byte>().ToArray();
            // As browsers do when the send buffer is full: the connection ends, and the page hears why.
            if (Interlocked.Read(ref s.Buffered) + data.Length > LargestBuffered) { s.Failed = "send buffer full: more than 64 MiB wait to be sent (watch bufferedAmount)"; s.Stop.Cancel(); return JSValue.Undefined; }
            Interlocked.Add(ref s.Buffered, data.Length); s.Out.Writer.TryWrite(new(data, (bool)a[2], 0, null)); return JSValue.Undefined;
        });
        n["buffered"] = JSValue.CreateFunction("buffered", a => open.TryGetValue(a[0].GetValueInt32(), out var w) && w is Socket s ? (double)Interlocked.Read(ref s.Buffered) : 0.0);
        n["close"] = JSValue.CreateFunction("close", a =>
        {
            if (open.TryGetValue(a[0].GetValueInt32(), out var w) && w is Socket s) { s.Out.Writer.TryWrite(new([], false, a[1].GetValueInt32(), (string)a[2])); s.Out.Writer.TryComplete(); }
            return JSValue.Undefined;
        });
        return n;
    }

    private int Add(Work w)
    {
        ObjectDisposedException.ThrowIf(disposed, this); Begin();
        int id = ++last; open[id] = w; return id;
    }
    /// <summary>The page hears what happened since the last call. One call from C# for each, so that its promise jobs run in between. In a scope.</summary>
    public bool Drain()
    {
        if (told.IsEmpty) return false;
        var hear = JSValue.Global["__engineNetwork"];
        for (int left = Math.Min(told.Count, DrainAtMost); left > 0 && !disposed && told.TryDequeue(out var t); left--)
        {
            if (!open.TryGetValue(t.Id, out var from)) continue; // stopped by the page
            if (t.Bytes > 0 && from is Socket s && Interlocked.Add(ref s.Waiting, -t.Bytes) <= AheadBytes) try { s.Taken.Release(); } catch (SemaphoreFullException) { }
            if (t.Kind is "end" or "failed" or "closed") open.TryRemove(t.Id, out _);
            var more = JSValue.CreateArray(t.More?.Length ?? 0);
            for (int i = 0; i < (t.More?.Length ?? 0); i++) more[i] = Value(t.More![i]);
            hear.Call(JSValue.Undefined, t.Id, t.Kind, Value(t.Value), more);
        }
        return true;
    }
    private static JSValue Value(object? v) => v switch
    {
        null => JSValue.Null, string s => JSValue.CreateStringUtf16(s), int i => i, bool b => b,
        byte[] b => JSValue.CreateExternalArrayBuffer(b.AsMemory()), _ => throw new ArgumentException(v.GetType().Name),
    };

    // ---- http ----
    private async Task Ask(int id, Asked w, string method, Uri address, string[] headers, byte[]? body, string redirect)
    {
        var stop = w.Stop.Token;
        try
        {
            HttpResponseMessage answer; int turns = 0;
            while (true)
            {
                var ask = new HttpRequestMessage(new HttpMethod(method), address);
                if (body != null) ask.Content = new ByteArrayContent(body);
                for (int i = 0; i < headers.Length; i += 2)
                    if (!ask.Headers.TryAddWithoutValidation(headers[i], headers[i + 1])) ask.Content?.Headers.TryAddWithoutValidation(headers[i], headers[i + 1]);
                answer = await client!.SendAsync(ask, stop).ConfigureAwait(false);
                if (redirect == "manual" || (int)answer.StatusCode is not (301 or 302 or 303 or 307 or 308) || answer.Headers.Location is not { } to) break;
                int status = (int)answer.StatusCode; answer.Dispose();
                if (redirect == "error") throw new HttpRequestException("unexpected redirect");
                if (++turns > 20) throw new HttpRequestException("redirect count exceeded");
                var next = new Uri(address, to);
                if (next.Scheme is not ("http" or "https")) throw new HttpRequestException("redirected to " + next.Scheme + ":");
                if (status == 303 && method is not ("GET" or "HEAD") || status is 301 or 302 && method == "POST") { method = "GET"; body = null; }
                // As browsers do: who is asked now may not see what was meant for the first server.
                if (Uri.Compare(next, address, UriComponents.SchemeAndServer, UriFormat.UriEscaped, StringComparison.OrdinalIgnoreCase) != 0)
                    headers = [.. headers.Chunk(2).Where(h => h[0].ToLowerInvariant() is not ("authorization" or "proxy-authorization" or "cookie" or "cookie2" or "host")).SelectMany(h => h)];
                address = next;
            }
            using (answer)
            {
                var more = new List<object?> { answer.ReasonPhrase ?? "", address.AbsoluteUri, turns > 0 };
                foreach (var h in answer.Headers.NonValidated.Concat(answer.Content.Headers.NonValidated)) foreach (string v in h.Value) { more.Add(h.Key); more.Add(v); }
                Tell(new(id, "head", (int)answer.StatusCode, [.. more]));
                using var from = await answer.Content.ReadAsStreamAsync(stop).ConfigureAwait(false);
                var piece = new byte[Chunk];
                while (true)
                {
                    await w.Room.WaitAsync(stop).ConfigureAwait(false);
                    int n = await from.ReadAsync(piece, stop).ConfigureAwait(false);
                    if (n == 0) break;
                    Tell(new(id, "data", piece.AsSpan(0, n).ToArray()));
                }
            }
            Tell(new(id, "end"));
        }
        catch (Exception) when (stop.IsCancellationRequested) { }
        catch (Exception e) { Tell(new(id, "failed", Reason(e))); }
    }

    // ---- WebSocket ----
    private async Task Talk(int id, Socket w, Uri address)
    {
        var stop = w.Stop.Token; Task sends = Task.CompletedTask; int code = 1006; string reason = ""; bool clean = false; string? why = null;
        using var talk = w.Client;
        try
        {
            using (var late = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                late.CancelAfter(TimeSpan.FromSeconds(30));
                await talk.ConnectAsync(address, client, late.Token).ConfigureAwait(false);
            }
            Tell(new(id, "open", talk.SubProtocol ?? ""));
            sends = Send(w);
            var piece = new byte[Chunk]; using var whole = new MemoryStream();
            while (true)
            {
                var got = await talk.ReceiveAsync(piece.AsMemory(), stop).ConfigureAwait(false);
                if (got.MessageType == WebSocketMessageType.Close)
                {
                    code = (int?)talk.CloseStatus ?? 1005; reason = talk.CloseStatusDescription ?? ""; clean = true; if (w.Bare && code == 1000) code = 1005;
                    w.Out.Writer.TryWrite(new([], false, code == 1005 ? 1000 : code, "")); w.Out.Writer.TryComplete(); // the answer; nothing when the page began
                    await sends.WaitAsync(TimeSpan.FromSeconds(3), stop).ConfigureAwait(false);
                    break;
                }
                if (whole.Length + got.Count > LargestMessage) throw new WebSocketException("a message of more than 64 MiB");
                whole.Write(piece, 0, got.Count);
                if (!got.EndOfMessage) continue;
                int bytes = (int)whole.Length + 64; Interlocked.Add(ref w.Waiting, bytes);
                Tell(new(id, "message", got.MessageType == WebSocketMessageType.Text ? System.Text.Encoding.UTF8.GetString(whole.GetBuffer(), 0, (int)whole.Length) : whole.ToArray(), Bytes: bytes));
                while (Interlocked.Read(ref w.Waiting) > AheadBytes) await w.Taken.WaitAsync(stop).ConfigureAwait(false);
                whole.SetLength(0); if (whole.Capacity > 1 << 20) whole.Capacity = 0;
            }
        }
        catch (Exception) when (stop.IsCancellationRequested && !open.ContainsKey(id)) { return; } // the page has gone
        catch (Exception e) { if (!clean) why = w.Failed ?? Reason(e); }
        finally { w.Stop.Cancel(); }
        if (why != null) Tell(new(id, "error", why));
        Tell(new(id, "closed", code, [reason, clean]));
    }
    private static async Task Send(Socket w)
    {
        try
        {
            await foreach (var m in w.Out.Reader.ReadAllAsync(w.Stop.Token).ConfigureAwait(false))
            {
                if (m.Code != 0)
                {
                    // Without a code a browser sends none. .NET's client cannot: the server hears 1000, the page 1005 as in a browser.
                    w.Bare = m.Code == 1005;
                    await w.Client.CloseOutputAsync((WebSocketCloseStatus)(m.Code == 1005 ? 1000 : m.Code), m.Reason, w.Stop.Token).ConfigureAwait(false);
                    w.Stop.CancelAfter(TimeSpan.FromSeconds(3)); // a server that does not answer the goodbye
                    return;
                }
                await w.Client.SendAsync(m.Data, m.Text ? WebSocketMessageType.Text : WebSocketMessageType.Binary, true, w.Stop.Token).ConfigureAwait(false);
                Interlocked.Add(ref w.Buffered, -m.Data.Length);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or WebSocketException or ObjectDisposedException or IOException or InvalidOperationException) { w.Failed = Reason(e); w.Stop.Cancel(); }
    }

    private void Tell(Told t) { if (!disposed) told.Enqueue(t); }
    /// <summary>What went wrong, with the names Node gives, so that a page's log reads the same on every platform.</summary>
    private static string Reason(Exception e)
    {
        for (Exception? c = e; c != null; c = c.InnerException)
        {
            if (c is SocketException s)
                return s.SocketErrorCode switch
                {
                    SocketError.HostNotFound or SocketError.NoData => "ENOTFOUND", SocketError.TryAgain => "EAI_AGAIN", SocketError.ConnectionRefused => "ECONNREFUSED",
                    SocketError.ConnectionReset => "ECONNRESET", SocketError.TimedOut => "ETIMEDOUT", SocketError.NetworkUnreachable => "ENETUNREACH", SocketError.HostUnreachable => "EHOSTUNREACH",
                    var other => other.ToString(),
                } + ": " + s.Message;
            if (c is AuthenticationException) return "ERR_TLS: " + c.Message;
        }
        if (e is OperationCanceledException) return "ETIMEDOUT";
        while (e.InnerException is { } inner) e = inner;
        return e.Message;
    }

    /// <summary>Ends every request and socket. The page hears nothing more.</summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var w in open.Values) w.Dispose();
        open.Clear(); told.Clear(); client?.Dispose();
    }
}
