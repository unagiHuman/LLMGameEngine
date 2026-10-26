# 50Hz基準の鍋動作と余分な区間分割の削減

2026-10-15 JST、ユーザー指定の「50Hzで生じる余分な区間分割」「鍋の動作も50Hz基準」を実装する。親`546f1a9`の固定50Hzを維持し、新規SphereAdaptive／Sphereの鍋動作時刻を整数Tickへ揃える。実装前の基準。

- 0.02秒固定更新、25Tick＝0.5秒のToss全長、位置／tiltの9制御点、2／4秒の自動開始を維持する。新keyframe時刻は`RNE(25*i/8)`＝`[0,3,6,9,12,16,19,22,25]`Tick。時刻は旧均等配置から最大10msずれ、3Tick区間の速度は約4.17%増、4Tick区間は21.875%減となる。これは明示した50Hz動作の変更であり、旧軌道との数値一致は要求しない。
- 各区間の実durationから位置／tilt補間・線速度・角速度を再導出し、guardも同じ区間とdurationを使う。角速度上限は`ceil(100*abs(deltaTilt)/durationTicks)`、曲率のduは`ceil(abs(deltaTilt)*clockWidth/(durationTicks*65536))+1`。旧係数32を新3Tick区間へ流用しない。鍋の線形移動は実端点差、回転時間は保守的な名目幅を使う。
- 新profileの全keyframe境界はTick端に揃う。境界clipで必要だったTick内の人工的分割を除き、運動guard・CCD・容量・再試行による適応分割は維持する。内部幅は既存dyadic格子／halveを保ち、warm dt許可集合と絶対時刻RNE差分（50Tick合計1秒）を変えない。
- 公開`RiceBowlMotionProfile`に`Continuous`（旧動作）／`TickAligned50`（新動作）を追加し、新4引数50Hz生成はTickAligned50既定。5引数で明示選択できる。64HzはContinuousのみ。新規Lab／通常Probeも50Hzの新profile既定。Resetは現在profileを保持する。
- 新profileは明示rate／profileを持つ新`RICEW11`に保存する。旧W10はContinuousで保存／再開しbyte互換、旧W02〜W09の64Hz・数値・保存も維持。Load後のaccepted鍋poseを保存profileから復元する。不正profile／rate／solver／shape／warm／長さを拒否し、CLIと保存の明示profile不一致は拒否する。
- 独立BigInteger／有理数参照で各keyframe前後の位置・速度・角速度、guard上限・曲率、全25Tickの分割下限（旧42→新25）を確認する。新W11の保存再開・全窓Replayと実late拒否で公開状態保持を確認。侵入production0.25mm／oracle0.2501mm・repair32・escape0を緩めない。
- fresh1,000粒を各profileで4秒進め、全Tickの独立球間／鍋／床oracleを満たすこと。2秒時点はprofile差以外の初期粒／warm状態一致を確認し、4秒時点は異軌跡として評価する。同profile反復と自己Replay／Loadの全Save bytes／29統計・公開work42／17／7は厳密一致。旧W10と64Hzは元入力／原本と厳密比較する。
- 50Hzの旧／新profileを同じconsumer sourceの二製品・独立process ABBAで比較する。半秒warm→元保存再Load→半秒測定、profile=falseのStep外時計、各窓mean／median／p95／max／20ms超過とSubsteps／SegmentRetries／BodyIntegrationsを記録する。異軌跡なので同仕事量の算術最適化率とは扱わない。利益が不安定なら新動作の意図と性能の採否を区別して記録する。Build／engine直列、Linux managed CPUに限定する。

## 初稿比較後の追加一案

初稿Alignedは実Substepsを2.52→1.60／1.36へ減らしたが、最終投影PositionIterationsが0.56→1.92／1.76→2.64へ増え、全体時間の利益は不安定だった。別CPU診断も両窓の安定利益なし。対処として、同じAlignedの鍋動作中だけ幅上限を半Tick（名目0.01秒）へ制限する一案を独立比較する。新author・0.5秒・guard／品質／保存を維持し、最終投影を減らす費用と追加substepを実測で比較する。旧profile／64Hz／非Tossは不変。境界clipだけの下限25と、この追加上限を適用したselectorの下限50を混同しない。採用時は親Continuousとの最終直接比較も行い、別cohortの率を合算しない。
