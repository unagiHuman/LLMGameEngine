# G10a-4 の実行時テクスチャと動画

- Windows Vulkan Forward に RGBA8 の全体・矩形の同期転送を追加。標準ベースマップと GLSL の名前付き sampler2D に接続。所有スレッド、先行フレーム完了、入力と実確保予算を検査する。
- Media Foundation でローカル動画を RGBA8 にデコード。ゲーム側の時計で再生・一時停止・停止・シーク・ループを扱う。
- [API 契約](../spec/forward-runtime-texture-v1.md)と[SDK 作例](../eng/binary-sdk/examples/runtime-video-texture/README.md)。検証、比較、残り、統合と配布 SDK は共通ルートの `artifacts/threejs-physical-extras-4/report.md` に記録。
