using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Engine.Rendering;

namespace Engine.Three;

public static partial class THREE
{
    // Any change of an element: a page compares the number and lays out again only when it moved.
    private static long htmlChanges;
    private static void HtmlChanged() => Interlocked.Increment(ref htmlChanges);
    // Set by PointerEvent.stopPropagation for the event being dispatched on this thread.
    [ThreadStatic] private static bool propagationStopped;

    private static RenderContractException HtmlError(string code, string message) => new("THREE_HTML_" + code, message);

    /// <summary>element.style: the declarations set by the script (camelCase properties, setProperty or cssText).</summary>
    public sealed partial class HtmlStyle
    {
        internal readonly OrderedDictionary<string, string> Values = new(StringComparer.Ordinal);
        private string Get(string name) => Values.TryGetValue(name, out var v) ? v : "";
        private void Set(string name, string? value)
        {
            value ??= "";
            if (Get(name) == value) return;
            Values[name] = value;
            HtmlChanged();
        }
        private static string Name(string name) => name.StartsWith("--", StringComparison.Ordinal) ? name : name.ToLowerInvariant();
        public void setProperty(string name, string value) => Set(Name(name), value);
        public string getPropertyValue(string name) => Get(Name(name));
        public string removeProperty(string name) { string old = getPropertyValue(name); Set(Name(name), ""); return old; }
        public string cssText
        {
            get => string.Join(" ", Values.Where(p => p.Value.Length != 0).Select(p => $"{p.Key}: {p.Value};"));
            set { Values.Clear(); foreach (var d in HtmlCss.Declarations(value)) Values[d.Name] = d.Value; HtmlChanged(); }
        }
    }

    public sealed class HtmlClassList
    {
        private readonly HtmlElement owner;
        internal HtmlClassList(HtmlElement owner) => this.owner = owner;
        private IEnumerable<string> Names => owner.className.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Distinct();
        public bool contains(string name) => Names.Contains(name);
        public void add(params string[] names) => owner.className = string.Join(' ', Names.Union(names));
        public void remove(params string[] names) => owner.className = string.Join(' ', Names.Except(names));
        public bool toggle(string name) => toggle(name, !contains(name));
        public bool toggle(string name, bool force) { if (force) add(name); else remove(name); return force; }
    }

    public abstract class HtmlNode
    {
        internal HtmlNode() { }
        internal HtmlElement? Parent;
    }
    internal sealed class HtmlText(string data) : HtmlNode { internal readonly string Data = data; }

    /// <summary>
    /// An element of the page's visible HTML, drawn over the scene with the engine UI: blocks, text, buttons, rows and columns
    /// (flex) and absolute or fixed boxes. Create one with <c>document.createHtmlElement</c> and add it to <c>document.page.body</c>.
    /// </summary>
    public sealed partial class HtmlElement : HtmlNode
    {
        internal static readonly HashSet<string> Supported = new(StringComparer.Ordinal)
        {
            "html", "body", "div", "p", "h1", "h2", "h3", "h4", "h5", "h6", "nav", "section", "header", "footer", "main", "article", "aside",
            "figure", "figcaption", "address", "blockquote", "center", "menu", "ul", "ol", "li", "pre",
            "span", "b", "strong", "i", "em", "small", "sub", "sup", "label", "button", "br", "wbr", "kbd", "code"
        };
        private readonly Dictionary<string, string> attributes = new(StringComparer.Ordinal);
        private readonly Dictionary<(string, Action), Action<PointerEvent>> callbacks = [];
        private readonly EventListeners<PointerEvent> listeners = new();
        internal readonly List<HtmlNode> Nodes = [];
        internal IEnumerable<HtmlElement> Elements => Nodes.OfType<HtmlElement>();

        internal HtmlElement(string tag)
        {
            localName = tag.ToLowerInvariant();
            if (!Supported.Contains(localName))
                throw HtmlError("ELEMENT", $"<{localName}> is not drawn. Use one of: {string.Join(", ", Supported.Skip(2))}.");
            classList = new(this);
        }

        public string localName { get; }
        public string tagName => localName.ToUpperInvariant();
        public HtmlStyle style { get; } = new();
        public HtmlClassList classList { get; }
        public HtmlElement? parentElement => Parent;
        public string id { get => getAttribute("id") ?? ""; set => setAttribute("id", value); }
        public string className { get => getAttribute("class") ?? ""; set => setAttribute("class", value); }
        public bool hidden { get => hasAttribute("hidden"); set => Flag("hidden", value); }
        public bool disabled { get => hasAttribute("disabled"); set => Flag("disabled", value); }
        private void Flag(string name, bool value) { if (value) setAttribute(name, ""); else removeAttribute(name); }

        public string? getAttribute(string name) => attributes.TryGetValue(name.ToLowerInvariant(), out var v) ? v : null;
        public bool hasAttribute(string name) => attributes.ContainsKey(name.ToLowerInvariant());
        public void setAttribute(string name, string value)
        {
            name = name.ToLowerInvariant();
            if (attributes.TryGetValue(name, out var old) && old == value) return;
            attributes[name] = value;
            HtmlChanged();
        }
        public void removeAttribute(string name) { if (attributes.Remove(name.ToLowerInvariant())) HtmlChanged(); }

        public string textContent
        {
            get
            {
                if (Nodes is [HtmlText only]) return only.Data;
                var text = new StringBuilder();
                Collect(this);
                return text.ToString();
                void Collect(HtmlElement e) { foreach (var n in e.Nodes) if (n is HtmlText t) text.Append(t.Data); else Collect((HtmlElement)n); }
            }
            set
            {
                value ??= "";
                if (Nodes is [HtmlText only] && only.Data == value || Nodes.Count == 0 && value.Length == 0) return;
                Clear();
                if (value.Length != 0) Add(new HtmlText(value));
                HtmlChanged();
            }
        }

        /// <summary>Replaces the content: text, elements of the supported set, and character references.</summary>
        public string innerHTML
        {
            set { Clear(); HtmlPage.Parse(value ?? "", this, null); HtmlChanged(); }
        }

        private void Clear() { foreach (var n in Nodes) n.Parent = null; Nodes.Clear(); }
        internal void Add(HtmlNode node) { node.Parent = this; Nodes.Add(node); }

        public HtmlElement appendChild(HtmlElement child)
        {
            ArgumentNullException.ThrowIfNull(child);
            for (HtmlElement? p = this; p is not null; p = p.Parent)
                if (ReferenceEquals(p, child)) throw HtmlError("TREE", $"<{child.localName}> cannot be added to itself or to an element inside it.");
            child.remove();
            Add(child);
            HtmlChanged();
            return child;
        }

        /// <summary>Appends elements and strings (as text).</summary>
        public void append(params object[] nodes)
        {
            foreach (var n in nodes)
                if (n is HtmlElement e) appendChild(e);
                else { Add(new HtmlText((string)n)); HtmlChanged(); }
        }

        public HtmlElement removeChild(HtmlElement child)
        {
            if (!ReferenceEquals(child.Parent, this)) throw HtmlError("TREE", $"<{child.localName}> is not a child of <{localName}>.");
            child.remove();
            return child;
        }

        public void remove()
        {
            if (Parent is null) return;
            Parent.Nodes.Remove(this);
            Parent = null;
            HtmlChanged();
        }

        private static string EventType(string type) => type switch
        {
            "pointerdown" or "pointermove" or "pointerup" or "pointercancel" or "lostpointercapture" or "click" or "pointerenter" or "pointerleave" => type,
            _ => throw ThreeContract.Unsupported($"HTML element event '{type}'",
                "Use click, pointerdown, pointermove, pointerup, pointercancel, lostpointercapture, pointerenter or pointerleave (fingers are pointer events too).")
        };
        public void addEventListener(string type, Action<PointerEvent> callback) => listeners.Add(EventType(type), callback);
        public void removeEventListener(string type, Action<PointerEvent> callback) => listeners.Remove(EventType(type), callback);
        public void addEventListener(string type, Action callback)
        {
            ArgumentNullException.ThrowIfNull(callback);
            Action<PointerEvent> wrapped = _ => callback();
            if (callbacks.TryAdd((EventType(type), callback), wrapped)) listeners.Add(type, wrapped);
        }
        public void removeEventListener(string type, Action callback)
        {
            if (callbacks.Remove((EventType(type), callback), out var wrapped)) listeners.Remove(type, wrapped);
        }
        /// <summary>Runs the click listeners of this element and those around it.</summary>
        public void click() => Bubble("click", new(PointerAction.Up, MouseButton.Left, 0, 0, 0) { button = 0 });

        internal void Fire(string type, PointerEvent e) => listeners.Dispatch(type, e);
        internal void Bubble(string type, PointerEvent e)
        {
            if (type == "click" && closestDisabled) return;
            for (HtmlElement? n = this; n is not null && !propagationStopped; n = n.Parent) n.Fire(type, e);
        }
        // A disabled button takes no click, also from an element inside it.
        private bool closestDisabled
        {
            get { for (HtmlElement? n = this; n is not null; n = n.Parent) if (n.localName == "button" && n.disabled) return true; return false; }
        }
        internal bool Contains(HtmlElement? other) { for (; other is not null; other = other.Parent) if (ReferenceEquals(other, this)) return true; return false; }
    }

    /// <summary>The visible HTML of one scene's window: the page's style sheets and its body.</summary>
    public sealed partial class HtmlPage
    {
        internal readonly HtmlElement Root = new("html");
        internal readonly List<string> Sheets = [];
        public HtmlElement body { get; } = new("body");
        public HtmlPage() => Root.Add(body);

        /// <summary>Reads a page: its style elements, and the body's attributes and content. Scripts are skipped.</summary>
        public void Load(string html)
        {
            const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.Singleline;
            html = Regex.Replace(html, @"<!--.*?-->|<script\b.*?</script\s*>", "", options);
            html = Regex.Replace(html, @"<style\b[^>]*>(.*?)</style\s*>", m => { Sheets.Add(m.Groups[1].Value); return ""; }, options);
            var content = Regex.Match(html, @"<body\b.*?(?=</body\s*>|$)", options);
            Parse(content.Success ? content.Value : html, body, this);
            HtmlChanged();
        }

        internal HtmlElement? Find(Func<HtmlElement, bool> match) => Find(Root, match);
        private static HtmlElement? Find(HtmlElement e, Func<HtmlElement, bool> match)
        {
            if (match(e)) return e;
            foreach (var c in e.Elements) if (Find(c, match) is { } found) return found;
            return null;
        }

        // Text, tags, attributes, comments and character references. page: whose body a <body> tag names (null for innerHTML).
        internal static void Parse(string html, HtmlElement into, HtmlPage? page)
        {
            var stack = new Stack<HtmlElement>([into]);
            int i = 0;
            while (i < html.Length)
            {
                if (html[i] != '<' || i + 1 >= html.Length || !(char.IsAsciiLetter(html[i + 1]) || html[i + 1] is '/' or '!'))
                {
                    int next = html.IndexOf('<', i + 1);
                    if (next < 0) next = html.Length;
                    stack.Peek().Add(new HtmlText(WebUtility.HtmlDecode(html[i..next])));
                    i = next;
                    continue;
                }
                if (html[i + 1] == '!')
                {
                    bool comment = string.CompareOrdinal(html, i, "<!--", 0, 4) == 0;
                    int stop = html.IndexOf(comment ? "-->" : ">", i + 2, StringComparison.Ordinal);
                    i = stop < 0 ? html.Length : stop + (comment ? 3 : 1);
                    continue;
                }
                int end = TagEnd(html, i);
                string tag = html[(i + 1)..end];
                i = end + 1;
                if (tag[0] == '/')
                {
                    string closed = tag[1..].Trim().ToLowerInvariant();
                    if (stack.SkipLast(1).Any(e => e.localName == closed))
                        while (stack.Pop().localName != closed) { }
                    continue;
                }
                int n = 0;
                while (n < tag.Length && (char.IsAsciiLetterOrDigit(tag[n]) || tag[n] == '-')) n++;
                string name = tag[..n].ToLowerInvariant();
                var element = name == "body" && page is not null ? page.body : new HtmlElement(name);
                Attributes(tag[n..], element);
                if (!ReferenceEquals(element, into)) stack.Peek().Add(element);
                if (name is not ("br" or "wbr") && !ReferenceEquals(element, into)) stack.Push(element);
            }
        }

        private static int TagEnd(string html, int i)
        {
            char quote = '\0';
            for (int k = i; k < html.Length; k++)
            {
                char c = html[k];
                if (quote != 0) { if (c == quote) quote = '\0'; }
                else if (c is '"' or '\'' && k > i && html[..k].TrimEnd().EndsWith('=')) quote = c;
                else if (c == '>') return k;
            }
            throw HtmlError("PARSE", $"a tag has no '>': {html[i..Math.Min(html.Length, i + 40)]}");
        }

        private static void Attributes(string text, HtmlElement element)
        {
            int i = 0;
            while (true)
            {
                while (i < text.Length && (char.IsWhiteSpace(text[i]) || text[i] == '/')) i++;
                if (i >= text.Length) return;
                int start = i;
                while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] is not ('=' or '/')) i++;
                string name = text[start..i], value = "";
                if (i == start) { i++; continue; }
                while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
                if (i < text.Length && text[i] == '=')
                {
                    i++;
                    while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
                    if (i < text.Length && text[i] is '"' or '\'')
                    {
                        int close = text.IndexOf(text[i], i + 1);
                        if (close < 0) close = text.Length;
                        value = text[(i + 1)..close];
                        i = Math.Min(text.Length, close + 1);
                    }
                    else { start = i; while (i < text.Length && !char.IsWhiteSpace(text[i])) i++; value = text[start..i]; }
                }
                element.setAttribute(name, WebUtility.HtmlDecode(value));
            }
        }

        // ---------- pointer ----------
        // over: the elements the mouse is over. hover, active: what the style sheet's :hover and :active match.
        private HashSet<HtmlElement> over = [], hover = [], active = [];
        private static HashSet<HtmlElement> Chain(HtmlElement? e) { var s = new HashSet<HtmlElement>(); for (; e is not null; e = e.Parent) s.Add(e); return s; }

        /// <summary>The element under the pointer in the last drawn layout; null for the canvas.</summary>
        internal HtmlElement? Hit(double x, double y)
        {
            for (int k = hits.Count - 1; k >= 0; k--)
            {
                var (e, r, c) = hits[k];
                if (x >= r[0] && y >= r[1] && x < r[0] + r[2] && y < r[1] + r[3] &&
                    (c is null || x >= c[0] && y >= c[1] && x < c[0] + c[2] && y < c[1] + c[3] && Round(c, x, y))) return e;
            }
            return null;
            // Not in a corner that a round box cuts off.
            static bool Round(double[] c, double x, double y)
            {
                for (int k = 4; k < c.Length; k += 6)
                {
                    double u = Math.Max(0, Math.Max(c[k] + c[k + 4] - x, x - c[k] - c[k + 2] + c[k + 4])) / c[k + 4], v = Math.Max(0, Math.Max(c[k + 1] + c[k + 5] - y, y - c[k + 1] - c[k + 3] + c[k + 5])) / c[k + 5];
                    if (u * u + v * v > 1) return false;
                }
                return true;
            }
        }

        internal void Hover(HtmlElement? target, PointerEvent e)
        {
            if (target is null && over.Count == 0 && hover.Count == 0) return;
            var next = Chain(target);
            if (!next.SetEquals(hover)) { hover = next; HtmlChanged(); }
            Cross(ref over, next, e);
        }

        // A finger is over what receives its events, from the moment it goes down until it is lifted. As on a phone, :hover
        // stays on the last element touched.
        internal void Touch(HtmlElement? target, ref HashSet<HtmlElement> fingerOver, bool down, bool ends, PointerEvent e)
        {
            var next = Chain(target);
            if (!next.SetEquals(hover)) { hover = next; HtmlChanged(); }
            if ((down || ends) && (active.Count != 0 || down && next.Count != 0)) { active = down ? next : []; HtmlChanged(); }
            Cross(ref fingerOver, next, e);
        }
        internal void Leave(ref HashSet<HtmlElement> fingerOver, PointerEvent e) => Cross(ref fingerOver, [], e);

        private static void Cross(ref HashSet<HtmlElement> over, HashSet<HtmlElement> next, PointerEvent e)
        {
            if (next.SetEquals(over)) return;
            var before = over;
            over = next;
            foreach (var left in before) if (!next.Contains(left)) left.Fire("pointerleave", e);
            foreach (var entered in next.Reverse()) if (!before.Contains(entered)) entered.Fire("pointerenter", e);
        }

        internal void Press(HtmlElement? target)
        {
            if (target is null && active.Count == 0) return;
            active = Chain(target);
            HtmlChanged();
        }

        // ---------- one frame ----------
        private HtmlUiPainter? painter;
        private IHtmlTextRasterizer? rasterizer;
        private UiLayer? layer;
        private (long Changes, int Width, int Height, double CssWidth, double CssHeight) drawn = (-1, 0, 0, 0, 0);
        private readonly HashSet<string> notes = [];
        private void Note(string text) { if (notes.Add(text)) Console.Error.WriteLine("THREE_HTML_STYLE: " + text); }

        internal UiLayer? Layer(int width, int height, double cssWidth, double cssHeight, IHtmlTextRasterizer text)
        {
            var key = (Interlocked.Read(ref htmlChanges), width, height, cssWidth, cssHeight);
            if (key == drawn && ReferenceEquals(rasterizer, text)) return layer;
            if (!ReferenceEquals(rasterizer, text)) { rasterizer = text; painter = new(text) { Note = Note }; }
            double scale = width / cssWidth;
            layer = painter!.Build(DisplayList(cssWidth, cssHeight, scale, text), width, height, scale);
            drawn = key;
            return layer;
        }
    }

    public sealed partial class WebGLRenderer
    {
        /// <summary>For the host: the page's visible HTML as a UI layer over a frame of this size, or null when there is none.</summary>
        public UiLayer? HtmlLayer(int width, int height, IHtmlTextRasterizer text)
            => sceneWindow.Html?.Layer(width, height, sceneWindow.innerWidth, sceneWindow.innerHeight, text);
    }
}
