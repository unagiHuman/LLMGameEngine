# 描画先の反復、複数出力、重ね描き

Windows Vulkan Forward の `game-three` 用。次の共通部分を `AuthorShaders/ThreeScene.cs` に置き、コメントを下の例のどれか一つで置き換えます。窓サイズの描画先はリサイズ時にも更新します。

```csharp
using THREE = Engine.Three.THREE;
using static Engine.Three.THREE;

public sealed class ThreeScene : IScene
{
    public static WebGLRenderer Create()
    {
        var r = new WebGLRenderer(new() { antialias = false });
        var camera = new PerspectiveCamera(55, 16.0 / 9, .1, 10);
        camera.position.z = 3;
        var scene = new Scene();
        var plane = new PlaneGeometry(4, 3);
        var solid = new ShaderMaterial(new() {
            fragmentShader = "void main(){ gl_FragColor = vec4(0.2,0.7,0.5,1.0); }"
        });
        var rt = new WebGLRenderTarget(1280, 720, new() {
            type = HalfFloatType, depthTexture = new DepthTexture(1280, 720)
        });
        THREE.window.addEventListener("resize", () =>
            rt.setSize(THREE.window.innerWidth, THREE.window.innerHeight));

        // ここに例を入れる
        return r;
    }
}
```

## 2 枚を交互に更新する

最初の反復は前フレームの最終結果を読みます。初回の値は 0 です。同じ材質で、固定回数だけ連続して描きます。奇数回なら次のフレームの書き先が入れ替わります。寸法・型・フィルターが同じ単一出力を使い、mip と深度テクスチャは付けません。

```csharp
scene.add(new Mesh(plane, solid));
var a = new WebGLRenderTarget(32, 32, new() { type = HalfFloatType });
var b = new WebGLRenderTarget(32, 32, new() { type = HalfFloatType });
var prev = new Uniform(a.texture);
var step = new FullScreenQuad(new ShaderMaterial(new() {
    uniforms = new() { ["prev"] = prev },
    fragmentShader = """
        uniform sampler2D prev;
        void main() {
            float v = fract(texture(prev, vUv).r + 0.005);
            gl_FragColor = vec4(v, vUv.x, 0.0, 1.0);
        }
        """
}));
var show = new FullScreenQuad(new ShaderMaterial(new() {
    uniforms = new() { ["state"] = new(a.texture) },
    fragmentShader = "uniform sampler2D state; void main(){ gl_FragColor = texture(state,vUv); }"
}));
r.setAnimationLoop(() => {
    for (int i = 0; i < 2; i++) {
        prev.value = a.texture;
        r.setRenderTarget(b);
        step.render(r);
        (a, b) = (b, a);
    }
    r.setRenderTarget(rt);
    r.render(scene, camera);
    show.material.uniforms["state"].value = a.texture;
    r.setRenderTarget(null);
    show.render(r);
});
```

## 同じ計算から 2 枚に書く

`texture` は `textures[0]` と同じです。連続する 0 始まりの location を使い、count を合わせます。数値計算は場面より前、カメラで描く場合は追加ビューのない不透明な主場面に限定します。主場面で使うときは `Mesh` の材質に 2 出力を宣言し、窓サイズの `count = 2` の描画先に描きます。下の `vUv` は全面パスの組み込み入力です。メッシュでは頂点シェーダーから `uv` を `vUv` に渡し、フラグメント側で `in vec2 vUv;` を宣言します。

```csharp
scene.add(new Mesh(plane, solid));
var pair = new WebGLRenderTarget(64, 64, new() { count = 2, type = FloatType });
var write = new FullScreenQuad(new ShaderMaterial(new() {
    glslVersion = GLSL3,
    fragmentShader = """
        layout(location = 0) out vec4 flow;
        layout(location = 1) out vec4 foam;
        void main() {
            flow = vec4(vUv, 0.0, 1.0);
            foam = vec4(vUv.y, 0.0, 0.0, 1.0);
        }
        """
}));
var show = new FullScreenQuad(new ShaderMaterial(new() {
    uniforms = new() { ["a"] = new(pair.textures[0]), ["b"] = new(pair.textures[1]) },
    fragmentShader = """
        uniform sampler2D a;
        uniform sampler2D b;
        void main(){ gl_FragColor = vec4(texture(a,vUv).r, texture(b,vUv).r, 0.0, 1.0); }
        """
}));
r.setAnimationLoop(() => {
    r.setRenderTarget(pair);
    write.render(r);
    r.setRenderTarget(rt);
    r.render(scene, camera);
    r.setRenderTarget(null);
    show.render(r);
});
```

同一形式で 2～4 出力まで。RGBA の Float、HalfFloat、UnsignedByte に対応し、mip は無効にします。数値パスの HalfFloat は同時出力の後に各面を半精度へ変換するので、一時領域と変換パスが必要です。主場面の補助出力名は材質間で揃えます。実行時にはデバイスの添付数、形式、資源予算の検査も受けます。

## コピーの後に元の場面へ重ねる

同じカメラで `autoClear = false` にして戻ります。中間のコピーは全画素を書く不透明な全面パスです。色と深度を保持するため、戻るたびに直前の版を別ビューとして確保します。初回に決めた順序、場面、カメラ、コピー元を維持してください。単一色の透視投影で、深度比較サンプラー、`clearDepth()`、部分ビューポートは使えません。右半分にコピー、左半分に重ね描きの結果が見えます。

```csharp
scene.add(new Mesh(plane, solid));
var overlay = new Scene();
var box = new Mesh(new BoxGeometry(1, 1, 1), new ShaderMaterial());
box.position.x = -.75;
overlay.add(box);
var saved = new WebGLRenderTarget(1280, 720, new() { type = HalfFloatType });
THREE.window.addEventListener("resize", () =>
    saved.setSize(THREE.window.innerWidth, THREE.window.innerHeight));
var copy = new FullScreenQuad(new ShaderMaterial(new() {
    uniforms = new() { ["c"] = new(rt.texture), ["z"] = new(rt.depthTexture!) },
    fragmentShader = """
        uniform sampler2D c;
        uniform sampler2D z;
        void main(){ gl_FragColor = vec4(texture(c,vUv).rg, texture(z,vUv).r, 1.0); }
        """
}));
var show = new FullScreenQuad(new ShaderMaterial(new() {
    uniforms = new() { ["live"] = new(rt.texture), ["saved"] = new(saved.texture) },
    fragmentShader = """
        uniform sampler2D live;
        uniform sampler2D saved;
        void main(){
            gl_FragColor = vUv.x < 0.5 ? texture(live,vUv) : texture(saved,vUv);
        }
        """
}));
r.setAnimationLoop(() => {
    r.autoClear = true;
    r.setRenderTarget(rt);
    r.render(scene, camera);
    r.setRenderTarget(saved);
    copy.render(r);
    r.autoClear = false;
    r.setRenderTarget(rt);
    r.render(overlay, camera);
    r.setRenderTarget(null);
    show.render(r);
});
```

画面へ戻る場合は、まず `null` に場面を描き、別の描画先でカメラ描画やコピーを行います。続いて `autoClear = false` で `null` へ戻り、最初のカメラで `overlay` を描いて終えます。画面自体にはサンプラーがないため、画面の色や深度を読みたい場合は上の例のように明示的な描画先を使います。

## 途中の場面の MSAA

後続の場面から色と深度を読む場合は、先に描く側の `WebGLRenderTarget` に `new WebGLRenderTargetOptions { type = HalfFloatType, samples = 4, depthTexture = new DepthTexture(w, h) }` を渡します。Windows Vulkan 1.2 で 2、4、8 のうちデバイスが対応する数を選びます。既定は 0 です。

同じカメラで続けて重ねる場面はサンプルを共有します。描画が終わると、色は平均、深度はサンプル 0 の値として後続の材質やポスト処理から読めます。主場面のサンプル数は独立です。MRT、別の描画先を挟む再開、`FullScreenQuad` の書き込み先には指定できません。形式やサンプル数がデバイスの対応外なら `TARGET_RENDER_VIEW_DEVICE_FORMAT` で拒否します。

## 主場面の MSAA

共通部分の `rt` のオプションに `samples = 4` を追加して、次の例を使います。既定は 0 です。デバイスが対応する 2、4、8 のいずれかを選びます。単一の主場面で色を解決してから最終パスで読みます。MRT、途中での再開、縮小・半精度の中間ポスト処理とは組み合わせられません。

```csharp
scene.add(new Mesh(plane, solid));
var show = new FullScreenQuad(new ShaderMaterial(new() {
    uniforms = new() { ["c"] = new(rt.texture) },
    fragmentShader = "uniform sampler2D c; void main(){ gl_FragColor = texture(c,vUv); }"
}));
r.setAnimationLoop(() => {
    r.setRenderTarget(rt);
    r.render(scene, camera);
    r.setRenderTarget(null);
    show.render(r);
});
```
