using Engine.Assets;
using Engine.Gameplay;
using Engine.Rendering;
using System.Numerics;
using System.Security.Cryptography;

int checks=0;
void Check(bool value,string name){if(!value)throw new Exception("FAILED "+name);checks++;Console.WriteLine("PASS "+name);}
void Reject(string code,Action action)
{
    try{action();}catch(TextAssetException error)when(error.Code==code){checks++;Console.WriteLine("PASS "+code);return;}
    throw new Exception("Expected "+code);
}
string output=args.Length==1?Path.GetFullPath(args[0]):throw new ArgumentException("new output directory");GameFormat.NewDirectory(output);
var measureBefore=WindowsTextRasterizer.NativeObservation();
var compact=WindowsTextRasterizer.Measure("A",new(Width:512,Height:128,FontSize:20));
Check(compact.Fits&&compact.RequiredWidth<512&&compact.RequiredHeight<128,"measure returns actual dimensions rather than canvas");
var aligned=WindowsTextRasterizer.Measure("A",new(Width:512,Height:128,FontSize:20,Alignment:TextAlignment.Center));
Check(aligned.Fits&&aligned.RequiredWidth==compact.RequiredWidth,"alignment does not inflate required extent");
var narrow=new TextCookOptions(Width:80,Height:48,FontSize:32,Wrap:false);
var measurement=WindowsTextRasterizer.Measure("A long generic label",narrow);
Check(!measurement.Fits&&measurement.RequiredWidth>narrow.Width,"measurement predicts width overflow");
Check(WindowsTextRasterizer.NativeObservation().Live==measureBefore.Live,"measurement releases native resources");
try{WindowsTextRasterizer.Cook("A long generic label",narrow);throw new Exception("overflow accepted");}
catch(TextAssetException e)when(e.Code=="TEXT_LAYOUT_OVERFLOW"){Check(e.Message.Contains("requiredWidth=")&&e.Message.Contains("Width=80"),"overflow includes actual and required dimensions");}
var fitted=WindowsTextRasterizer.Fit("A long generic label",narrow);
Check(fitted.FontSize<narrow.FontSize&&!WindowsTextRasterizer.Cook("A long generic label",fitted).Metrics.Clipped,"explicit fit cooks without clipping");
Check(WindowsTextRasterizer.Cook("A long generic label",narrow with{AllowClipping=true}).Metrics.Clipped,"explicit clip remains opt in");
try{WindowsTextRasterizer.Measure("label",narrow with{Width=1025});throw new Exception("option accepted");}
catch(TextAssetException e)when(e.Code=="TEXT_OPTIONS"){Check(e.Message.Contains("Width=1025")&&e.Message.Contains("1..1024"),"options identify field value bound");}
foreach(var invalid in new[]{narrow with{Width=1204},narrow with{Height=1025}}){try{invalid.Validate();throw new Exception("invalid size accepted");}catch(TextAssetException e)when(e.Code=="TEXT_OPTIONS"){Check(e.Message.Contains("Wrap=true")&&e.Message.Contains("textures")&&e.Message.Contains("Measure/Fit"),"size option includes remedies");}}
var wrapped=WindowsTextRasterizer.Measure("generic label generic label",new(Width:128,Height:256,FontSize:20,Wrap:true));
Check(wrapped.Fits&&wrapped.LineCount>1,"explicit wrapping measured");
Reject("TEXT_LAYOUT_OVERFLOW",()=>WindowsTextRasterizer.Fit("generic label",new(Width:12,Height:12,FontSize:32),minimumFontSize:16));
var adviceBefore=WindowsTextRasterizer.NativeObservation();
var tinyOptions=new TextCookOptions(FontSize:32,Width:80,Height:20,Wrap:false);
var advice=WindowsTextRasterizer.FitWithCanvasAdvice("Generic status label",tinyOptions,minimumFontSize:18);
Check(!advice.Fits&&advice.Code=="TEXT_LAYOUT_OVERFLOW"&&advice.RequiredCanvasWidth>tinyOptions.Width,"minimum-font canvas advice");
var retainedAdvice = new TextAssetException(advice);
Check(retainedAdvice.Code==advice.Code && retainedAdvice.Message==advice.Message
    && ReferenceEquals(retainedAdvice.Advice,advice) && retainedAdvice.Advice.RequiredCanvasWidth==advice.RequiredCanvasWidth
    && retainedAdvice.Advice.RequiredCanvasHeight==advice.RequiredCanvasHeight,"exception preserves complete text advice and dimensions");
Check(advice.SuggestedCanvasOptions is not null&&WindowsTextRasterizer.Measure("Generic status label",advice.SuggestedCanvasOptions).Fits,"canvas suggestion remeasured");
Check(!WindowsTextRasterizer.Cook("Generic status label",advice.SuggestedCanvasOptions).Metrics.Clipped,"explicit canvas adoption without clipping");
var impossible=WindowsTextRasterizer.FitWithCanvasAdvice(new string('W',1000),tinyOptions,minimumFontSize:18);
Check(!impossible.Fits&&impossible.RequiredCanvasWidth>1024&&impossible.SuggestedCanvasOptions is null,"oversize suggestion rejected without raising bound");
Reject("TEXT_OPTIONS",()=>WindowsTextRasterizer.FitWithCanvasAdvice("label",tinyOptions with{Width=1025}));
Check(WindowsTextRasterizer.FitWithCanvasAdvice("OK",new(Width:256,Height:64),12).Fits,"fit advice success");
Check(WindowsTextRasterizer.NativeObservation().Live==adviceBefore.Live,"canvas advice native handles recovered");
var before=WindowsTextRasterizer.NativeObservation();
var jp=WindowsTextRasterizer.Cook("日本語の描画\n海の夕景と自由な視点",new(Width:640,Height:160,FontSize:40));
Png.Write(Path.Combine(output,"japanese.png"),jp.Texture.Rgba,jp.Texture.Width,jp.Texture.Height);
Check(jp.Metrics.LineCount==2&&jp.Lines.Count==2,"Japanese explicit newline / line metrics");
byte[] rgba=jp.Texture.Rgba;
Check(Enumerable.Range(0,rgba.Length/4).Any(p=>rgba[4*p+3]>0),"native glyph coverage is visible");
Check(Enumerable.Range(0,rgba.Length/4).Any(p=>rgba[4*p+3] is >0 and <255),"grayscale antialias coverage");
Check(Enumerable.Range(0,rgba.Length/4).All(p=>rgba[4*p]==255&&rgba[4*p+1]==255&&rgba[4*p+2]==255),"coverage has no ClearType color fringes");
var repeat=WindowsTextRasterizer.Cook(jp.Text,jp.Options);
Check(repeat.Texture.Rgba.SequenceEqual(rgba),"same system font and options cook identical pixels");
byte[] encoded=jp.ToBytes();var nativeBeforeLoad=WindowsTextRasterizer.NativeObservation();var decoded=TextAsset.FromBytes(encoded);
Check(decoded.ToBytes().SequenceEqual(encoded)&&decoded.Texture.Rgba.SequenceEqual(rgba),"portable text asset byte/pixel roundtrip");
Check(WindowsTextRasterizer.NativeObservation()==nativeBeforeLoad,"loading cooked text uses no native font API");
jp.Save(Path.Combine(output,"japanese.texta"));Check(TextAsset.Load(Path.Combine(output,"japanese.texta")).ToBytes().SequenceEqual(encoded),"file save / load");
byte[] damaged=(byte[])encoded.Clone();damaged[^40]^=1;Reject("TEXT_PAYLOAD_HASH",()=>TextAsset.FromBytes(damaged));
Reject("TEXT_PAYLOAD_BOUNDS",()=>TextAsset.FromBytes(new byte[TextAsset.MaximumPayloadBytes+1]));
damaged=(byte[])encoded.Clone();damaged[0]=(byte)'x';SHA256.HashData(damaged.AsSpan(0,damaged.Length-32)).CopyTo(damaged.AsSpan(damaged.Length-32));
Reject("TEXT_PAYLOAD_VERSION",()=>TextAsset.FromBytes(damaged));
var small=WindowsTextRasterizer.Cook("Score 123",new(FontFamily:"Segoe UI",FontSize:20));
var large=WindowsTextRasterizer.Cook("Score 123",new(FontFamily:"Segoe UI",FontSize:40));
Check(large.Metrics.Width>small.Metrics.Width*1.9f&&large.Metrics.Height>small.Metrics.Height*1.9f,"font size changes native metrics");
var wrap=WindowsTextRasterizer.Cook("日本語を折り返して表示します。文字幅を指定できます。",new(Width:180,Height:256,FontSize:28));
Png.Write(Path.Combine(output,"wrapped.png"),wrap.Texture.Rgba,wrap.Texture.Width,wrap.Texture.Height);
Check(wrap.Metrics.LineCount>2,"Japanese wrapping");
Check(wrap.Lines.Sum(l=>l.Utf16Length)==wrap.Text.Length,"line lengths preserve original UTF-16 text");
var combining=WindowsTextRasterizer.Cook("A\u0301 / Á / AV fi",new(FontFamily:"Segoe UI",FontSize:40));
Check(combining.Metrics.Glyphs<combining.Text.Length,"combining marks / ligature shaping uses glyphs, not code-unit boxes");
var astral=WindowsTextRasterizer.Cook("𠮷と😀",new(Width:256,FontSize:40));
Png.Write(Path.Combine(output,"supplementary.png"),astral.Texture.Rgba,astral.Texture.Width,astral.Texture.Height);
Check(astral.Metrics.Glyphs>0&&astral.Metrics.Glyphs<astral.Text.Length,"supplementary Unicode passes shaping without splitting surrogates");
var arabic=WindowsTextRasterizer.Cook("العربية سلام",new(FontFamily:"Segoe UI",Width:512,Height:96,FontSize:40,Direction:TextDirection.RightToLeft));
Png.Write(Path.Combine(output,"arabic.png"),arabic.Texture.Rgba,arabic.Texture.Width,arabic.Texture.Height);
Check(arabic.Metrics.Glyphs>0,"RTL shaping");
var blank=WindowsTextRasterizer.Cook("");
byte[] blankPixels=blank.Texture.Rgba;
Check(Enumerable.Range(0,blank.Texture.Width*blank.Texture.Height).All(p=>blankPixels[4*p+3]==0),"empty text remains transparent");
Check(TextAsset.FromBytes(blank.ToBytes()).Text.Length==0,"empty cooked text roundtrip");
Reject("TEXT_FONT_FAMILY_NOT_FOUND",()=>WindowsTextRasterizer.Cook("a",new(FontFamily:"no-such-engine-font-91e6")));
Reject("TEXT_LAYOUT_OVERFLOW",()=>WindowsTextRasterizer.Cook("一行\n二行\n三行\n四行",new(Width:256,Height:32,FontSize:28)));
var clipped=WindowsTextRasterizer.Cook("一行\n二行\n三行\n四行",new(Width:256,Height:32,FontSize:28,AllowClipping:true));
Check(clipped.Metrics.Clipped,"clipping is explicit in asset metrics");
Reject("TEXT_OPTIONS",()=>WindowsTextRasterizer.Cook("a",new(FontSize:float.NaN)));
Reject("TEXT_OPTIONS",()=>WindowsTextRasterizer.Cook("a",new(Width:1025)));
Reject("TEXT_STRING",()=>WindowsTextRasterizer.Cook("\ud800"));
Reject("TEXT_STRING",()=>WindowsTextRasterizer.Cook("a\0b"));
Reject("TEXT_STRING",()=>WindowsTextRasterizer.Cook(new string('a',16_385)));
var after=WindowsTextRasterizer.NativeObservation();
Check(after.Live==before.Live&&after.Acquired-before.Acquired==after.Released-before.Released,"all native COM references released after success and rejection");
var canvas=new UiCanvas(100,100).AddImage(jp.Texture,new(-10,-20,100,200));var layer=canvas.Build();
Check(layer.Quads.Count==1&&layer.Quads[0].Bounds==new UiBounds(0,0,90,100),"canvas clips destination to viewport");
Check(Vector4.Distance(layer.Quads[0].Uv,new(.1f,.1f,1,.6f))<.00001f,"clipping adjusts texture UVs");
canvas.AddPanel(new(0,0,10,10),new(1,0,0,.5f));Check(layer.Quads.Count==1&&canvas.Build().Quads.Count==2,"display lists own their ordered quad storage");
var hidden=new UiCanvas(100,100).AddImage(jp.Texture,new(200,200,100,100)).AddPanel(new(0,0,10,10),Vector4.Zero);
Check(hidden.Build().Quads.Count==0,"outside and zero-alpha UI emits no work");
var graph=RenderGraphCompiler.Compile(new([new("color","color","RGBA8_SRGB",true,null){InitialAccess="transfer-read"}],
    [new("ui","loaded alpha blend",[new("color","color-read-write")],[],"test","")]));
Check(graph.Barriers.Length==1&&graph.Barriers[0].DestinationMask=="color-read-write","imported image graph declares blend read/write access");
Console.WriteLine($"Text assets: {checks} checks passed; native {after.Acquired-before.Acquired}/{after.Released-before.Released}; texture={jp.Texture.ContentSha256}");
