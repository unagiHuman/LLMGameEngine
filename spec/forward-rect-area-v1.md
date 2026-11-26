# Forward の矩形光源

`RenderRectAreaLight` は中心と直交する単位 Right・Up、幅・高さ、線形 RGB と強度を持つ。光る側は `cross(Up, Right)`。Three.js の局所 −Z と一致する。矩形自体の表示はゲーム側が発光メッシュなどで行う。影を要求すると `FORWARD_RECT_AREA_SHADOW_UNSUPPORTED` を返す。

`ForwardSceneLighting` の第6引数、または skeleton の `SceneDraw.RectAreaLight` に登録する。矩形は最大8灯で、点光源などと合わせて既定16灯。明示 DeviceBudget は合計の予算を拡張し、矩形の8灯上限は共通。ID は他の直接光とも重複できない。

色・ID 添付を使う Windows Vulkan Forward の標準金属粗さ、clearcoat、PBR lit GLSL が対象。GLSL は対応する SDK で `sceneLighting: true` の Cook を行う。既存 Cook 済みの追加光製品は既存光で読み込める。矩形光と組み合わせた場合は再 Cook の診断を返す。独自の非 PBR 照明、Deferred、WebGPU は対象外。矩形光には IOR・specular の F0/F90 と clearcoat の量・粗さ・法線を使う。sheen、薄膜、異方性の矩形光向け LTC は範囲外。

照明バッファの既存ヘッダーの X と直接光の並びを保持する。Y は矩形数、Z は表の開始位置。矩形1灯につき64バイト、矩形が1灯以上のときに r187 `RectAreaLightUniformsLib` の `LTC_FLOAT_1/2` を各64×64 RGBA float32、計131,072バイト追加する。線形補間と r187 の四辺の積分を用いる。Scene の入力予算・Vulkan の storage 範囲および実確保は照明バッファ全体に適用する。Scene Document の `lighting.rectArea` は光を保存し、表は実行時に埋め込まれた資産から復元する。旧シーンの JSON は変更しない。

表の SHA-256 は `8e897cb72bfa6a20f7737d21bc9e9d6d47bb1405c2cb067aabe4b02a8ba68263`。Three.js のライセンスは `src/Engine.Rendering/Ltc/THREE-LICENSE.txt` にあり、SDK の `notices/three-r187/` に同梱される。
