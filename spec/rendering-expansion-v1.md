# 描画ロードマップ継続 — 最初の拡張契約

2026-10-03。ユーザーが残工程1〜8の継続実装を許可した。[長期設計](llm-rendering-development-architecture.md)と[能力対応表](ue-rendering-capability-roadmap.md)を基準に、依存を満たすWindows経路を順次追加する。全項目の完成や他Targetの確認を先取りしない。

最初は、所有されたRGBA8 Texture2D（1..1024、sRGB/Data、CPU生成mip、Nearest/Linear・Clamp/Repeat）を既存Forward Materialへ接続する。旧1texelのAPI/画像/hash契約は保持する。opaque BaseColorはalpha255に限定する。Texture内容・extent・mip・samplerの識別を分け、変換前の公開配列を保持しない。FrameのTexture総量は64MiBまで。Image/View/Barrier/Uploadは全mipを扱い、資源の回収を確認する。

Texture Reloadは既存version1の4byteを保持し、version2のサイズ/設定付きpayloadを追加する。旧1MiBのReload payload予算は保持するため、最大Textureを必ずReloadできるとはしない。拒否・候補失敗時に旧Texture/State/画像を保持し、Prepared previewの再生成と完全Captureを確認する。

続いて、Shader IRのStageを版付きで拡張し、通常MaterialのVertex/Fragment構築・Source Map・固定Compiler Cookを実Forwardへ接続する。一般Texture samplingとPBR wrapper、通常Uniform/色空間、実BinaryとIRの出所を検査する。一般Closure/透明/Texture全種・全Backendとは区別する。既存Compute schema1の正規JSON/hashを変えない。

主要確認はCoreCLR/NativeAOT CPUと実GPUのTexture sampling、非正方形/mip/色空間/境界、変更拒否/旧表示保持、候補交換・Dispose live0/allocation0。数値比較は既存float abs0.003、channel2を維持する。新TextureはSampler設定ごとの独立CPU参照を使う。今回の追加だけでPresent/安定60表示/全旧回帰/Clone/CI/他Targetの受入とはしない。GPU操作は排他。

Console統合、Present/一般Graph、照明・時間方向・大規模World、制作/他Targetは、この契約の後続として進捗へ具体的な実装/確認/依存を残す。原計画は変更しない。別系統の決定論Physicsは独立した仕様/進捗を参照する。
