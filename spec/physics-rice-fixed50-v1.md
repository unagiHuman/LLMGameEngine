# 球形米の50Hz固定更新

後続の新規50Hzは[整数Tick鍋動作とW11](physics-rice-aligned50-v1.md)を使う。以下の均等25/8Tick配置は旧W10/Continuousとして維持する契約。

ユーザー指定（2026-10-15 JST）により、SphereAdaptive／Sphereの新規Lab・通常Probe実行をUnity標準と同じ名目1/50秒の固定更新へ変更する。描画周期・実frame時間を積分dtへ渡さず、既存accumulatorを50Hzで動かす。一般RigidWorld・他grain solver・既存64Hz保存の数値契約は変更しない。実装前の確認基準。

- 公開の明示固定rate生成を50／64に限定する。従来constructorとRICEW02〜W09のLoadは64Hzを保持。新規Adaptive/SphereのLab／通常Probeは50Hz既定、明示64Hzも選べる。他modeは従来64Hz。Loadは保存rateを尊重し、矛盾するCLI指定は拒否する。
- 1Tickの論理間隔は常に1/50秒。内部Q16では絶対境界 `T(n,c)=RNE((n*65536+c)/50)` の差を各区間dtへ使う。1310／1311rawの量子化は実frame由来の可変刻みではない。任意の分割で境界差分がtelescopingし、50Tickの合計が正確に65536rawとなる。dtからclockを逆算しない。64Hzは元の整数式を維持する。
- 鍋Tossの継続0.5秒・8keyframe区間・物理速度を維持し、50Hzでは25Tick。keyframe境界で区間をclipする。自動Tossは2／4秒（100／200Tick）、旧64Hzは128／256Tick。accepted pose・保存再開も同じclockから復元する。
- 50Hzはrateを記録する新RICEW10形式とする。旧形式はbyte互換を維持し、50Hzのwarm dtを明示的に検査する。rate／shape／solver不正・長さ・clock・warm不正を受理しない。拒否StepはTick／Bowl／全粒／Save／統計・公開workを保持する。
- 外側50Hzと内部の保守的適応分割を区別する。侵入production0.25mm／独立oracle0.2501mm、repair32・escape0、solver反復・guard予算を緩めない。固定loopの既存最大8catch-up・pause/reset credit処理を維持し、UnityのmaximumDeltaTimeやPhysX自体の同等性までは主張しない。
- 時計・Toss pose／速度・区間dt総和を独立参照で確認。代表1,000粒のfresh50Hzを2秒／4秒のToss窓で実際に実行し、全測定Tickの球間・鍋・床oracle、自己Replay／Load、保存byte一致を確認する。旧64Hzの同一入力との厳密比較も行う。50Hzと64Hzは異なる軌跡なので、相互のSave一致を速度比較の前提にしない。
- 性能予算は20ms／Tick。profile=falseのStep外時計でwarmを分離し、mean／median／p95／max／20ms超過を記録する。別工程の絶対時間から短縮率を計算しない。Build・エンジン実行は直列。Linux managed CPUの範囲で、Windows描画・他Target・長期安定性は未確認として残す。
