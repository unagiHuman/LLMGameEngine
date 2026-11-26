# G9 普通の作品で当たる残りの進捗

2026-11-26 の作業では、Windows Forward の奥行き霧・wireframe・flat varying と不透明 unlit、点光源と spot の PCF、予算指定の CPU 骨格と通常 action、画面幅の線と Sprite、Windows Forward SSR を作業ブランチに実装した。今回の受入範囲、画像、検証記録、未完了の項目は専用報告に記載する。 [G9 報告](../artifacts/threejs-common-gaps/report.md) [作業指示](engine-threejs-common-gaps-workorder.md)

## 再開 1

名前付き Forward に材質単位の霧、七つの材質と GLSL の面法線を追加。局所光 PCF の受光面比較、平行光 PCF、spot の投影画像を実 GPU で確認し、Three.js r187 の材質・トゥーン・室内と等倍比較した。区切り 3・4 の残りと群全体の確認は再開 2。 [再開 1 の結果](../artifacts/threejs-common-gaps/report.md#再開-1) [公開契約](../spec/forward-classic-materials-and-filters-v1.md)

## G9 の残り

明示の Vulkan スキニングで 33 関節の人物を撮影し、4 画像の色出力が CPU スキニングと全画素一致した。deferred の motion では、前姿勢の投影、特異な候補の拒否と色の保持、履歴リセットを確認した。複数 emitter の明示予算と加算合成を実装した。1080p の測定、比較画像、群の確認と SDK 公開の結果は専用報告を参照。 [報告](../artifacts/threejs-common-gaps-rest/report.md)
