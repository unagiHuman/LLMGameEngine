# Build速度調査：区切り1

2026-11-11、`codex/build-speed`／`origin/engine` e4fba5d。公開SDK `20261110-195252-e4fba5d` でBの写しと新規ゲームを計測した。Bのshader変更は50.733秒、新規のlogic／shader変更は35.040／37.578秒。Bの表示上memory hit 0とは別にpersistent hitがあり、既定1 MiBを超える無変更SPIR-Vが再compileされていた。完全検証1,020.011秒、ZIP検証304.392秒は成功。ZIPの5画像組は別のUnity compileとの重なりを観測した。1～2案として明示cache予算の診断と作者／Scene依存分離を提案し、5秒／10秒目標は未達・実装未着手。条件・負荷・失敗・候補の詳細は[報告](../engine-build-speed-stage1/report.md)。engine merge・push・SDK公開なし。
