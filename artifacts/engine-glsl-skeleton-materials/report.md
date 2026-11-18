## 段 c

`artifacts/worktrees/engine-shoreline` の `codex/glsl-skeleton-materials` で着手し、開始時の HEAD `8528b5df` と clean を確認した。SDK の標準窓と `ForwardRenderer` 直結版で同じシーンと GLSL を使う。窓のコピーゲームとビルド中間物は作業ツリーの `artifacts/gsc` に置いた。標準窓には段 b で検証済みのローカル SDK を使った。

### 作例と固定視点

半透明の `water` は頂点の波、屈折、空の反射、泡 R を担当し、`waveField`・`foamField`・`skyField` の 3 本を読む。不透明の `sand` は地形 mesh で `foamField` の G を読み、濡れを base color に反映する。砂の色を変えながら従来の Forward 照明と粗さ 0.88 を使うため、GLSL の色を `BaseColor` に渡した。岩と礁は既定の材質。post は `vSurfaceValid` で空を合成し、`vViewDepth` の 5〜12 m に沿って空の色を最大 23% 混ぜる。濡れと霞の係数は作例内だけの値。Cook 済み計画から各 program の field を照合した。[field 宣言](c/material-fields.json)

段 2c と同じ 1920×1080、眼 (2.15, 2.65, 6.88)、注視点 (0, 0.10, −0.45)、垂直 FOV 0.77 rad。直接版は PNG、標準窓版は製品を各 runtime で 1 回起動して得た PPM が、CoreCLR／NativeAOT 間でそれぞれ 3 組ともバイト一致した。窓版の PNG 変換は画素を保持し、両形式の RGB は 3 枚すべて全画素一致した。表の 6 枚が段 c で意図的に置き換えた海岸作例の画像で、段 2c の基準画像は下の比較元に保存している。[画像ハッシュと比較](c/images.json)

| frame | 直接版 段 2c | 直接版 段 c | 標準窓 段 2c | 標準窓 段 c |
| --- | --- | --- | --- | --- |
| 32 | [PNG](../engine-glsl-render-target/b2/direct-032.png) | [PNG](c/direct-032.png) | [PNG](../engine-glsl-render-target/b2/window-032.png) | [PNG](c/window-032.png) |
| 95 | [PNG](../engine-glsl-render-target/b2/direct-095.png) | [PNG](c/direct-095.png) | [PNG](../engine-glsl-render-target/b2/window-095.png) | [PNG](c/window-095.png) |
| 192 | [PNG](../engine-glsl-render-target/b2/direct-192.png) | [PNG](c/direct-192.png) | [PNG](../engine-glsl-render-target/b2/window-192.png) | [PNG](c/window-192.png) |

- 固定視点の全 193 フレームで、同じ頂点波と深度テストを通る水の fragment に検証用の HDR 色を付け、post の `vSurfaceValid` と交差を調べた。水の向こうに不透明面がある画素はフレームあたり 450,025〜477,761。水の向こうが背景の画素は全フレームで 0。背景部分の scene 入力を紫に置き換えた対照も、撮影 3 枚で差分 0 画素。視点と地形の形状を維持した。[全フレームの水面と背景](c/water-coverage.json)
- 濡れた砂は水際に暗い帯として見え、`sand` の G による色変化を止めた対照では frame 95 の右水際で 22,378 画素が変わった。同じフレームで、霞を止めると遠方の砂の確認範囲で 28,619 画素が変わった。水面の波頭、礁の屈折、空の反射、白泡を画像で確認した。泡 R を使わない対照は同フレームの水面確認範囲で 32,240 画素、頂点波を止めた対照は 168,507 画素が変わった。確認は各表現が画像に出ることに絞った。[濡れを止めた対照](c/control-095-dry.png) · [霞を止めた対照](c/control-095-no-haze.png) · [画素差](c/images.json)
- 波データ 131,072 byte の差し替えを tick 128 に一度実施。差し替えを省いた対照との水面画素差は frame 32 と 95 で 0、frame 192 で 167,827。空の bake は frame 0 と太陽変更の 160 で各 1 回、他の 191 frame は 0 回。上部の空は 32→95 で一致し、95→192 で 603,753 画素が変わった。泡の History は 193 frame まで連続。直接版は終了時 live 0・確保 0 byte、標準窓は renderer 221/221・presenter 23/23・共有 handle 9/9 を両 runtime で回収した。[直接 CoreCLR](c/direct-coreclr.log) · [直接 NativeAOT](c/direct-nativeaot.log) · [窓 CoreCLR](c/window-coreclr.log) · [窓 NativeAOT](c/window-nativeaot.log)

### 1080p の GPU 時間

RTX 4070 Laptop GPU、Vulkan 1.4.341、CoreCLR の直接版、Immediate 実 Present、readback 0。段 2c と同じ Vulkan producer の連続 pass 終端時刻を使い、初回を含む全フレームを集計した。表示側の共有画像処理は集計範囲外。段 2c は 30.003582 秒で 6,227 フレーム、段 c は 30.000056 秒で 7,232 フレーム、深度なし対照は 30.001648 秒で 7,388 フレーム。

| 計測区間 | 平均 ms | p95 ms |
| --- | ---: | ---: |
| 段 2c GPU 全体 | 2.585116 | 2.905280 |
| 段 c GPU 全体 | 2.111337 | 2.286176 |
| 段 c `user-post` 深度あり | 0.308955 | 0.344064 |
| 段 c `user-post` 深度なし対照 | 0.295280 | 0.304128 |
| `user-post` の差 | +0.013674 | +0.039936 |

深度なし対照は同じ色サンプルを読み、UV から得たマスクと距離で同じ霞の式を評価した。差分は深度読み出し・位置の復元とマスク分布の差を含む。泡 Compute 平均 0.004696 ms、History copy 0.007492 ms、空を据え置く同期 0.002169 ms。空の bake は初回 0.006144 ms、太陽変更時 0.005120 ms。tick 128 の波の転送は GPU 0.013504 ms、CPU で API 0.359000 ms、staging と command 記録 0.019700 ms。[段 2c](../engine-glsl-render-target/b2/timing.json) · [段 c](c/timing.json) · [深度なし対照](c/timing-no-post-depth.json) · [計測ログ](c/timing.log)

### Live

開発コピーで泡の進行間隔だけを 0 にし、固定 tick の画像を照合した。`inspect` で `sand → sand`、`water → water` の割り当てを確認。`MaterialModule` の砂色を変えた候補は同一 PID の tier 0 で受理され、1,263,205 画素が変わった。次の候補は砂の式で NaN を作り、屈折が読む不透明色を経て `PIPELINE_NONFINITE_RESULT` で拒否された。報告位置は下流の `coast-water.frag.glsl:16:18`。拒否直後の画像は受理済み画像とバイト一致し、次の step も描画した。候補と旧 renderer の退役時は live 0・確保 0 byte。[割り当て](c/live-inspect.json) · [受理](c/module-accepted.json) · [拒否](c/module-rejected.json) · [開発ログ](c/live.log)

### 対応表と互換性

`ShaderMaterial` で名前付きの複数 program、`depthTexture` で post の深度・世界位置・有効性・カメラの目の行を取得できる。既存 37 行と順序を保持し、全 39 行の参照を既存 SDK の API index と照合して C# 例をビルド・実行した。短縮した既存行は `MeshStandardMaterial.emissive`（参照 8→3）、`MeshStandardMaterial.map`（6→3）、`MeshBasicMaterial`（8→3）、`shadow.mapSize`（9→3）。各行の説明、例、主要メンバー参照を維持した。`threejs-map` は 32,720→32,752 byte。描画 catalog は 31 項目、32,760 byte で段 2c とバイト一致。両上限は 32,768 byte。[検索結果](c/threejs-search.json) · [対応表サイズ](c/threejs-map-size.json) · [C# 例の実行](c/map-snippets.log) · [catalog](c/catalog-check.json)

新しい形を使わない段 b の範囲を再実行した。各 runtime で 16 プローブの 2,151 ファイル・パス列 25 本が基準とバイト一致。直接描画の `GlslVertexWater` と `GlslTranslucentWater` は Cook 171 件・画像 7 枚、既定と従来 GLSL の skeleton はオフスクリーン・窓の画像 4 枚、従来 GLSL の Cook 19 件と作者 manifest が一致した。固定 SDK シェーダー 66 件も一致した。直接版 `GlslTargetsCoast` と標準窓版 `glsl-targets-coast` は今回の書き直しに伴い Cook と画像を更新した。対象画像は表の frame 32・95・192 の両形式。[互換性集計](c/compatibility.json) · [要約ログ](c/compatibility.log)

固定 .NET 10.0.403、段 b のローカル SDK の package feed、子プロセスの `vcvarsall.bat x64` と `IlcUseEnvironmentalTools=true` を使った。GPU・Cook・重い Build は共通 GPU lock 下で実行した。初回の対応表スニペットの型推論と検証用ソース生成のフック・文字列展開を修正し、同じ検査で再実行した。[失敗ビルドの原本](c/failures/)
