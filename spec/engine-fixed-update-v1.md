# エンジン共通 FixedUpdate

ユーザー指定: 50 Hz をエンジン既定とし、Unity の FixedUpdate と同様、描画から独立した固定更新をエンジン自身が制御する。

- `Engine.Core.Timing.FixedStepLoop` は既定 50 Hz / 0.02 秒。Host は単調時計の現在値と固定更新callbackを1回渡す。経過時間×Hzの整数creditで0〜8回を実行し、成功した更新だけを消費する。render deltaを物理dtへ渡さない。
- 最初の通知は時計の起点。pause/resume/reset/Loadは壁時計の残債を捨てる。8回を超える未処理時間を破棄して診断値へ記録する。補間率は表示専用、数値状態には含めない。
- callbackのfalseは通常停止、例外は失敗分を未消費にする。callback中の時計再入・変更は拒否。rateを渡すoverloadは物理profileとの不一致を時計更新前に拒否する。
- 非同期Development Hostは既存の原子的batch/capture/FIFOを維持する。offer後、認証された成功receiptの実Tick差だけをownerが消費する。旧epoch/別loopの遅延完了を新時計へ反映しない。
- 新規GameSessionは50 Hz、既存GameState.PhysicsContractへ新タグ`gravity-gate-one-sphere-static-aabb-q32.32-fixed50-v2`を保存する。旧v1タグは64 Hzの既存演算を保持する。未知タグは拒否し旧状態を保持する。sceneの幾何タグ・save schemaは変えない。
- Q32.32の50 Hz dtは丸めた絶対境界の差。50区間の和は1秒に一致する。`FixedStepTime`の整数結果はchecked long、Q32.32絶対時刻の約68年上限でoverflowする。GameSessionは従来どおり4096 Tick上限なので範囲内。
- 新規Riceの省略constructor/Adaptive SphereとLab既定は50 Hz・TickAligned50。互換solver指定や明示64 Hz、旧snapshotのrate/solver/鍋motionは維持する。Refinedは明示指定を保つ。
- Windows GameView / Browser / RiceLabは共通loopへ接続する。BrowserはC ABI `engine_update(double milliseconds, int drive, int gate, int suspended)`に1frame通知し、JavaScriptは独自accumulatorを持たない。gate edgeは固定更新のないframeを越えて保持し、成功1回だけ消費する。手動`Tick`は診断用として残す。
- Browser/Windows/Developmentの「reset」は新規ゲームなので新しい50 Hz session、GameSession自身の`Handle(reset)`は選択済みrateを維持する。Load後は保存rateへHost時計を再束縛する。

旧Rigid/Joint/Controller/Batchedなど、64 Hzに依存した衝突保証・保存契約のあるWorldは明示互換profileを維持する。50 Hz時計から64 Hzの`Step`を呼んで50 Hz対応と見なさない。これらの数値契約移行は別作業。

試験前の主要確認: 30/60/144 fpsと不規則通知で1秒=50 Tick・同一Save、旧64演算/保存再開、異rate/未知tag/失敗時保持、pause/resume/hidden/goal/最大8回、0 Tick frameの入力と失敗再試行、Rice既定と旧snapshot、Development既存atomic batch。Cloudではmanaged compile/CPU実行とJS構文を確認し、Windows UI/GPU/browser-wasmの実行は別に記録する。
