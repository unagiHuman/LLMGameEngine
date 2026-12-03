# 影の切り抜きと材質のテクスチャ

## 基準

- 起点は `c5855bd02929dbe960d38687a491a75739fd0c32`、公開 SDK は `20261203-200127-c5855bd`。
- B-4 の製品用入力を専用ゲームへ複製し、基準版は SDK の参照だけを更新した。atlas 版は B-4 の transcript 1354 行にある広葉・針葉・羊歯の材質と `leafAtlas` の束縛を戻した。
- 基準 SDK で atlas 版は `SHADER_GLSL_DISCARD_SHADOW` を再現した。`leaf.frag.glsl:22:14` の `textureLod(leafAtlas)` が `storageBuffer` として拒否された。
- 画像・計測・受入の記録先は共有ルートの `artifacts/shadow-cutout/e4/report.md`。
