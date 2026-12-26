// The CSS tables of the js-three backend's visible HTML (src/Engine.Js.Game/js/ui.js), and element.style's properties.
namespace Engine.Three;

public static partial class THREE
{
    internal static partial class HtmlCss
    {
        internal const string UserAgent = """
            html,body,div,p,h1,h2,h3,h4,h5,h6,nav,section,header,footer,main,article,aside,figure,figcaption,address,blockquote,center,menu,ul,ol,li,pre{display:block}
            [hidden]{display:none}
            html{color:#000;font-size:16px}
            body{margin:8px}
            p{margin:1em 0}
            h1{font-size:2em;font-weight:bold;margin:.67em 0}
            h2{font-size:1.5em;font-weight:bold;margin:.83em 0}
            h3{font-size:1.17em;font-weight:bold;margin:1em 0}
            h4{font-weight:bold;margin:1.33em 0}
            h5{font-size:.83em;font-weight:bold;margin:1.67em 0}
            h6{font-size:.67em;font-weight:bold;margin:2.33em 0}
            blockquote,figure{margin:1em 40px}
            b,strong{font-weight:bold}
            small{font-size:smaller}
            sub{vertical-align:sub;font-size:smaller}
            sup{vertical-align:super;font-size:smaller}
            pre{white-space:pre;margin:1em 0}
            pre,code,kbd,samp,tt{font-size:.8125em}
            pre code,pre kbd,pre samp,pre tt{font-size:1em}
            ul,ol,menu{margin:1em 0;padding-left:40px}
            ul ul,ul ol,ol ul,ol ol,menu ul,ul menu{margin-top:0;margin-bottom:0}
            ul,menu{list-style-type:disc}
            ol{list-style-type:decimal}
            ul ul,ol ul{list-style-type:circle}
            ul ul ul,ul ol ul,ol ul ul,ol ol ul{list-style-type:square}
            button{display:inline-block;box-sizing:border-box;font-size:13.333px;color:#000;border:2px outset #000;background-color:#efefef;padding:1px 6px;text-align:center;white-space:nowrap}
            button:disabled{color:rgba(16,16,16,.3);background-color:rgba(239,239,239,.3);border-color:rgba(118,118,118,.3)}
            label{cursor:default}
            """;
        internal static readonly HashSet<string> Inherited = new(StringComparer.Ordinal)
        {
            "color", "font-size", "font-weight", "font-family", "font-style", "line-height", "white-space", "text-align", "visibility",
            "pointer-events", "letter-spacing", "accent-color", "cursor", "text-transform", "word-break", "overflow-wrap", "list-style-type"
        };
        internal static readonly HashSet<string> Supported = new(StringComparer.Ordinal)
        {
            "display", "position", "top", "right", "bottom", "left", "width", "height", "min-width", "min-height", "max-width",
            "max-height", "margin-top", "margin-right", "margin-bottom", "margin-left", "padding-top", "padding-right",
            "padding-bottom", "padding-left", "border-top-width", "border-right-width", "border-bottom-width", "border-left-width",
            "border-top-color", "border-right-color", "border-bottom-color", "border-left-color", "border-top-style",
            "border-right-style", "border-bottom-style", "border-left-style", "border-top-left-radius", "border-top-right-radius", "border-bottom-right-radius", "border-bottom-left-radius", "background-color", "background-image",
            "color", "font-size", "font-weight", "opacity", "visibility", "line-height", "white-space", "text-align", "box-sizing",
            "flex-direction", "flex-grow", "flex-shrink", "flex-basis", "align-items", "align-self", "align-content", "justify-content", "row-gap",
            "column-gap", "z-index", "pointer-events", "accent-color", "overflow-x", "overflow-y", "flex-wrap", "font-style",
            "text-transform", "word-break", "overflow-wrap", "vertical-align", "list-style-type"
        };
        // No visible effect here, by design.
        internal static readonly HashSet<string> Quiet = new(StringComparer.Ordinal)
        {
            "font-family", "cursor", "user-select", "-webkit-user-select", "-moz-user-select", "-ms-user-select", "touch-action",
            "outline", "outline-color", "outline-style", "outline-width", "outline-offset", "-webkit-font-smoothing",
            "-moz-osx-font-smoothing", "appearance", "-webkit-appearance", "-moz-appearance", "will-change", "resize",
            "scroll-behavior", "-webkit-tap-highlight-color", "caret-color", "tab-size", "-webkit-text-size-adjust", "text-size-adjust",
            "text-rendering", "font-variant-numeric", "font-feature-settings", "overscroll-behavior", "content-visibility", "speak"
        };
        internal static readonly Dictionary<string, double[]> Named = new(StringComparer.Ordinal)
        {
            ["transparent"] = [0, 0, 0, 0], ["black"] = [0, 0, 0, 1], ["white"] = [255, 255, 255, 1],
            ["gray"] = [128, 128, 128, 1], ["grey"] = [128, 128, 128, 1], ["silver"] = [192, 192, 192, 1],
            ["red"] = [255, 0, 0, 1], ["maroon"] = [128, 0, 0, 1], ["orange"] = [255, 165, 0, 1],
            ["yellow"] = [255, 255, 0, 1], ["olive"] = [128, 128, 0, 1], ["lime"] = [0, 255, 0, 1],
            ["green"] = [0, 128, 0, 1], ["aqua"] = [0, 255, 255, 1], ["cyan"] = [0, 255, 255, 1],
            ["teal"] = [0, 128, 128, 1], ["blue"] = [0, 0, 255, 1], ["navy"] = [0, 0, 128, 1],
            ["fuchsia"] = [255, 0, 255, 1], ["magenta"] = [255, 0, 255, 1], ["purple"] = [128, 0, 128, 1],
            ["pink"] = [255, 192, 203, 1], ["gold"] = [255, 215, 0, 1], ["brown"] = [165, 42, 42, 1],
            ["darkgray"] = [169, 169, 169, 1], ["darkgrey"] = [169, 169, 169, 1], ["lightgray"] = [211, 211, 211, 1],
            ["lightgrey"] = [211, 211, 211, 1], ["dimgray"] = [105, 105, 105, 1], ["whitesmoke"] = [245, 245, 245, 1],
            ["crimson"] = [220, 20, 60, 1], ["coral"] = [255, 127, 80, 1], ["salmon"] = [250, 128, 114, 1],
            ["tomato"] = [255, 99, 71, 1], ["skyblue"] = [135, 206, 235, 1], ["steelblue"] = [70, 130, 180, 1],
            ["royalblue"] = [65, 105, 225, 1], ["dodgerblue"] = [30, 144, 255, 1], ["deepskyblue"] = [0, 191, 255, 1],
            ["limegreen"] = [50, 205, 50, 1], ["forestgreen"] = [34, 139, 34, 1], ["seagreen"] = [46, 139, 87, 1],
            ["darkgreen"] = [0, 100, 0, 1], ["indigo"] = [75, 0, 130, 1], ["violet"] = [238, 130, 238, 1],
            ["orchid"] = [218, 112, 214, 1], ["khaki"] = [240, 230, 140, 1], ["beige"] = [245, 245, 220, 1],
            ["ivory"] = [255, 255, 240, 1], ["tan"] = [210, 180, 140, 1], ["chocolate"] = [210, 105, 30, 1],
            ["sienna"] = [160, 82, 45, 1], ["wheat"] = [245, 222, 179, 1], ["lavender"] = [230, 230, 250, 1],
            ["turquoise"] = [64, 224, 208, 1], ["darkred"] = [139, 0, 0, 1], ["darkblue"] = [0, 0, 139, 1],
            ["lightblue"] = [173, 216, 230, 1], ["lightgreen"] = [144, 238, 144, 1], ["hotpink"] = [255, 105, 180, 1],
            ["orangered"] = [255, 69, 0, 1], ["greenyellow"] = [173, 255, 47, 1], ["slategray"] = [112, 128, 144, 1],
            ["darkslategray"] = [47, 79, 79, 1], ["gainsboro"] = [220, 220, 220, 1],
        };
    }

    public sealed partial class HtmlStyle
    {
        public string display { get => Get("display"); set => Set("display", value); }
        public string position { get => Get("position"); set => Set("position", value); }
        public string top { get => Get("top"); set => Set("top", value); }
        public string right { get => Get("right"); set => Set("right", value); }
        public string bottom { get => Get("bottom"); set => Set("bottom", value); }
        public string left { get => Get("left"); set => Set("left", value); }
        public string width { get => Get("width"); set => Set("width", value); }
        public string height { get => Get("height"); set => Set("height", value); }
        public string minWidth { get => Get("min-width"); set => Set("min-width", value); }
        public string minHeight { get => Get("min-height"); set => Set("min-height", value); }
        public string maxWidth { get => Get("max-width"); set => Set("max-width", value); }
        public string maxHeight { get => Get("max-height"); set => Set("max-height", value); }
        public string marginTop { get => Get("margin-top"); set => Set("margin-top", value); }
        public string marginRight { get => Get("margin-right"); set => Set("margin-right", value); }
        public string marginBottom { get => Get("margin-bottom"); set => Set("margin-bottom", value); }
        public string marginLeft { get => Get("margin-left"); set => Set("margin-left", value); }
        public string paddingTop { get => Get("padding-top"); set => Set("padding-top", value); }
        public string paddingRight { get => Get("padding-right"); set => Set("padding-right", value); }
        public string paddingBottom { get => Get("padding-bottom"); set => Set("padding-bottom", value); }
        public string paddingLeft { get => Get("padding-left"); set => Set("padding-left", value); }
        public string borderTopWidth { get => Get("border-top-width"); set => Set("border-top-width", value); }
        public string borderRightWidth { get => Get("border-right-width"); set => Set("border-right-width", value); }
        public string borderBottomWidth { get => Get("border-bottom-width"); set => Set("border-bottom-width", value); }
        public string borderLeftWidth { get => Get("border-left-width"); set => Set("border-left-width", value); }
        public string borderTopColor { get => Get("border-top-color"); set => Set("border-top-color", value); }
        public string borderRightColor { get => Get("border-right-color"); set => Set("border-right-color", value); }
        public string borderBottomColor { get => Get("border-bottom-color"); set => Set("border-bottom-color", value); }
        public string borderLeftColor { get => Get("border-left-color"); set => Set("border-left-color", value); }
        public string borderTopStyle { get => Get("border-top-style"); set => Set("border-top-style", value); }
        public string borderRightStyle { get => Get("border-right-style"); set => Set("border-right-style", value); }
        public string borderBottomStyle { get => Get("border-bottom-style"); set => Set("border-bottom-style", value); }
        public string borderLeftStyle { get => Get("border-left-style"); set => Set("border-left-style", value); }
        public string borderTopLeftRadius { get => Get("border-top-left-radius"); set => Set("border-top-left-radius", value); }
        public string borderTopRightRadius { get => Get("border-top-right-radius"); set => Set("border-top-right-radius", value); }
        public string borderBottomRightRadius { get => Get("border-bottom-right-radius"); set => Set("border-bottom-right-radius", value); }
        public string borderBottomLeftRadius { get => Get("border-bottom-left-radius"); set => Set("border-bottom-left-radius", value); }
        public string borderRadius { get => Get("border-radius"); set => Set("border-radius", value); }
        public string backgroundColor { get => Get("background-color"); set => Set("background-color", value); }
        public string backgroundImage { get => Get("background-image"); set => Set("background-image", value); }
        public string color { get => Get("color"); set => Set("color", value); }
        public string fontSize { get => Get("font-size"); set => Set("font-size", value); }
        public string fontWeight { get => Get("font-weight"); set => Set("font-weight", value); }
        public string opacity { get => Get("opacity"); set => Set("opacity", value); }
        public string visibility { get => Get("visibility"); set => Set("visibility", value); }
        public string lineHeight { get => Get("line-height"); set => Set("line-height", value); }
        public string whiteSpace { get => Get("white-space"); set => Set("white-space", value); }
        public string textAlign { get => Get("text-align"); set => Set("text-align", value); }
        public string boxSizing { get => Get("box-sizing"); set => Set("box-sizing", value); }
        public string flexDirection { get => Get("flex-direction"); set => Set("flex-direction", value); }
        public string flexGrow { get => Get("flex-grow"); set => Set("flex-grow", value); }
        public string flexShrink { get => Get("flex-shrink"); set => Set("flex-shrink", value); }
        public string flexBasis { get => Get("flex-basis"); set => Set("flex-basis", value); }
        public string alignItems { get => Get("align-items"); set => Set("align-items", value); }
        public string alignContent { get => Get("align-content"); set => Set("align-content", value); }
        public string alignSelf { get => Get("align-self"); set => Set("align-self", value); }
        public string justifyContent { get => Get("justify-content"); set => Set("justify-content", value); }
        public string rowGap { get => Get("row-gap"); set => Set("row-gap", value); }
        public string columnGap { get => Get("column-gap"); set => Set("column-gap", value); }
        public string zIndex { get => Get("z-index"); set => Set("z-index", value); }
        public string pointerEvents { get => Get("pointer-events"); set => Set("pointer-events", value); }
        public string accentColor { get => Get("accent-color"); set => Set("accent-color", value); }
        public string overflowX { get => Get("overflow-x"); set => Set("overflow-x", value); }
        public string overflowY { get => Get("overflow-y"); set => Set("overflow-y", value); }
        public string flexWrap { get => Get("flex-wrap"); set => Set("flex-wrap", value); }
        public string fontStyle { get => Get("font-style"); set => Set("font-style", value); }
        public string textTransform { get => Get("text-transform"); set => Set("text-transform", value); }
        public string margin { get => Get("margin"); set => Set("margin", value); }
        public string padding { get => Get("padding"); set => Set("padding", value); }
        public string inset { get => Get("inset"); set => Set("inset", value); }
        public string border { get => Get("border"); set => Set("border", value); }
        public string borderTop { get => Get("border-top"); set => Set("border-top", value); }
        public string borderRight { get => Get("border-right"); set => Set("border-right", value); }
        public string borderBottom { get => Get("border-bottom"); set => Set("border-bottom", value); }
        public string borderLeft { get => Get("border-left"); set => Set("border-left", value); }
        public string borderWidth { get => Get("border-width"); set => Set("border-width", value); }
        public string borderColor { get => Get("border-color"); set => Set("border-color", value); }
        public string borderStyle { get => Get("border-style"); set => Set("border-style", value); }
        public string background { get => Get("background"); set => Set("background", value); }
        public string font { get => Get("font"); set => Set("font", value); }
        public string flex { get => Get("flex"); set => Set("flex", value); }
        public string flexFlow { get => Get("flex-flow"); set => Set("flex-flow", value); }
        public string gap { get => Get("gap"); set => Set("gap", value); }
        public string overflow { get => Get("overflow"); set => Set("overflow", value); }
        public string fontFamily { get => Get("font-family"); set => Set("font-family", value); }
        public string cursor { get => Get("cursor"); set => Set("cursor", value); }
        public string userSelect { get => Get("user-select"); set => Set("user-select", value); }
        public string touchAction { get => Get("touch-action"); set => Set("touch-action", value); }
    }
}
