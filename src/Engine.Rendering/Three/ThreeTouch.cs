namespace Engine.Three;

public static partial class THREE
{
    /// <summary>What OrbitControls does with fingers: <c>controls.touches.ONE = THREE.TOUCH.PAN</c>.</summary>
    public enum TOUCH { ROTATE = 0, PAN = 1, DOLLY_PAN = 2, DOLLY_ROTATE = 3 }

    /// <summary>The actions of one finger and of two. null does nothing.</summary>
    public sealed class Touches
    {
        public TOUCH? ONE { get; set; } = TOUCH.ROTATE;
        public TOUCH? TWO { get; set; } = TOUCH.DOLLY_PAN;
    }

    public sealed partial class DomElement
    {
        // A finger that is down: as in browsers, what it went down on receives its events until it is lifted.
        private sealed class Finger
        {
            public double X, Y;
            public bool Primary;
            public HtmlElement? Down;
            public HashSet<HtmlElement> Over = [];
        }
        private readonly Dictionary<int, Finger> fingers = [];
        // The element (null: the canvas) that receives every event of a pointer.
        private readonly Dictionary<int, HtmlElement?> captured = [];
        private readonly List<HtmlElement?> lost = [];
        // The first finger's tap on the canvas: a click unless it moves more than 15 pixels or stays 0.7 s.
        private (int Id, double X, double Y, long At)? tap;

        /// <summary>The canvas receives the events of this pointer until it is released, also over an element or outside the
        /// window. A pointer that is not down is not captured.</summary>
        public void setPointerCapture(double pointerId) => Capture((int)pointerId, null);
        public void releasePointerCapture(double pointerId) => Release((int)pointerId, null);
        public bool hasPointerCapture(double pointerId) => captured.TryGetValue((int)pointerId, out var owner) && owner is null;

        internal void Capture(int id, HtmlElement? owner)
        {
            if (id == 1 ? mouseButtons == 0 : !fingers.ContainsKey(id)) return;
            if (captured.TryGetValue(id, out var before) && !ReferenceEquals(before, owner)) lost.Add(before);
            captured[id] = owner;
        }
        internal void Release(int id, HtmlElement? owner)
        {
            if (captured.TryGetValue(id, out var before) && ReferenceEquals(before, owner)) Release(id);
        }
        internal bool Captures(int id, HtmlElement owner) => captured.TryGetValue(id, out var now) && ReferenceEquals(now, owner);
        private void Release(int id) { if (captured.Remove(id, out var before)) lost.Add(before); }

        // An element that left the page no longer holds a pointer.
        private bool Captured(int id, HtmlPage? page, out HtmlElement? owner)
        {
            if (!captured.TryGetValue(id, out owner)) return false;
            if (owner is null || page is not null && page.Root.Contains(owner)) return true;
            captured.Remove(id);
            owner = null;
            return false;
        }

        private void SendLost(PointerEvent e)
        {
            if (lost.Count == 0) return;
            var owners = lost.ToArray();
            lost.Clear();
            foreach (var owner in owners) Bubble("lostpointercapture", e with { button = 0 }, owner, owner is null);
        }

        /// <summary>Cancels every finger that is down (the game loses the screen or the focus).</summary>
        public void CancelTouches()
        {
            foreach (int id in fingers.Keys.ToArray())
                DispatchTouch(new(PointerAction.Cancel, MouseButton.Left, 0, 0, 0) { pointerId = id, pointerType = "touch" });
        }

        private void DispatchTouch(PointerEvent input)
        {
            int id = input.pointerId;
            bool down = input.Action == PointerAction.Down, ends = input.Action is PointerAction.Up or PointerAction.Cancel;
            var page = SceneWindow?.Html;
            var under = page?.Hit(input.X, input.Y);
            if (!fingers.TryGetValue(id, out var finger))
            {
                if (!down) return;
                fingers.Add(id, finger = new() { Primary = fingers.Count == 0, Down = under, X = input.X, Y = input.Y });
                captured[id] = under;
                tap = finger.Primary && under is null ? (id, input.X, input.Y, Environment.TickCount64) : null;
            }
            else if (down) return;
            var target = Captured(id, page, out var owner) ? owner : under;
            bool move = input.Action == PointerAction.Move;
            var modifiers = SceneWindow?.Modifiers ?? default;
            var e = input with
            {
                Button = MouseButton.Left, isPrimary = finger.Primary, button = move ? -1 : 0, buttons = ends ? 0 : 1,
                movementX = move ? input.X - finger.X : 0, movementY = move ? input.Y - finger.Y : 0,
                shiftKey = modifiers.Shift, ctrlKey = modifiers.Control, altKey = modifiers.Alt, metaKey = modifiers.Meta
            };
            (finger.X, finger.Y) = (input.X, input.Y);
            bool click = false;
            if (tap is { } t && t.Id == id)
            {
                if (input.Action == PointerAction.Cancel || Math.Sqrt((e.X - t.X) * (e.X - t.X) + (e.Y - t.Y) * (e.Y - t.Y)) > 15) tap = null;
                else if (ends) { click = under is null && Environment.TickCount64 - t.At < 700; tap = null; }
            }
            string type = input.Action switch
            {
                PointerAction.Down => "pointerdown", PointerAction.Move => "pointermove", PointerAction.Up => "pointerup", _ => "pointercancel"
            };
            var previous = currentWindow;
            currentWindow = SceneWindow ?? previous;
            try
            {
                page?.Touch(target, ref finger.Over, down, ends, e);
                // three.js's controls listen for the end of a drag and its moves from the moment it starts: after the
                // canvas's own listeners, before the window's. Everything else they hear first.
                bool late = move || input.Action == PointerAction.Up;
                if (target is null && !late) Pointer?.Invoke(e);
                Bubble(type, e, target, target is null, late ? e : null);
                if (ends) { Release(id); page?.Leave(ref finger.Over, e); }
                SendLost(e);
                // A finger lifted where it went down is a click there: on an element for any finger, on the canvas for a tap.
                if (input.Action == PointerAction.Up && under is not null && finger.Down is not null)
                {
                    var common = under;
                    while (common is not null && !common.Contains(finger.Down)) common = common.Parent;
                    if (common is not null) Bubble("click", e, common, false);
                }
                else if (click) Bubble("click", e, null, true);
            }
            finally
            {
                if (ends) { fingers.Remove(id); captured.Remove(id); }
                currentWindow = previous;
            }
        }
    }

    public sealed partial class HtmlElement
    {
        /// <summary>This element receives the events of the pointer until it is released, also outside its box.</summary>
        public void setPointerCapture(double pointerId) => document.body.Capture((int)pointerId, this);
        public void releasePointerCapture(double pointerId) => document.body.Release((int)pointerId, this);
        public bool hasPointerCapture(double pointerId) => document.body.Captures((int)pointerId, this);
    }
}
