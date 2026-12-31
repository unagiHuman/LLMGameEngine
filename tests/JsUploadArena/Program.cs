using Engine.Js;

static void Check(bool ok)
{
    if (!ok) throw new Exception("Unexpected arena ownership, offset or contents");
}

var slots = new[] { new JsUploadArena(), new JsUploadArena() };
var pending = new JsUploadArena();
var payload = new byte[3 * 1024 * 1024 + 1];
var live = new ReadOnlyMemory<byte>[slots.Length];
// The initial load may already occupy the first slot. An empty handoff preserves it.
slots[0].Add([9]);
JsUploadArena.TakePending(ref slots[0], ref pending);
Check(slots[0].Share().Span[0] == 9);

for (int i = 0; i < 32; i++)
{
    int k = i % slots.Length;
    slots[k].Reset();
    payload.AsSpan().Fill((byte)i);
    Check(pending.Add(payload) == 0);
    int second = pending.Add([1, 2, 3]);
    Check(second == payload.Length + 15);
    var full = pending;
    JsUploadArena.TakePending(ref slots[k], ref pending);
    Check(ReferenceEquals(full, slots[k]) && pending.Used == 0);
    Check(slots[k].Add([4]) == second + 16);
    live[k] = slots[k].Share();
    Check(live[k].Span[..payload.Length].SequenceEqual(payload));
    Check(live[k].Span[second..(second+3)].SequenceEqual(new byte[] { 1, 2, 3 }));
    Check(live[k].Span[^1] == 4);
    if (i > 0) Check(live[1-k].Span[0] == i-1 && live[1-k].Span[payload.Length-1] == i-1);
}
pending.Add([5]);
try { JsUploadArena.TakePending(ref slots[0], ref pending); throw new Exception("overwrote a live slot"); }
catch (InvalidOperationException e) when (e.Message == "JS_UPLOAD_ARENA_IN_USE") { }
Check(pending.Used == 1 && live[0].Span[0] == 30);
Console.WriteLine($"32 transfers, {32L * payload.Length} payload bytes handed off without a second copy");
