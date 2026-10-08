# ConvexHull の進捗

2026-10-08の続きは[Controller・Compound Hullの進捗](physics-hull-controller-progress.md)。Compound子／Coupled Controller・制作接続をv30へ追加し、対象63項目を確認した。以下の未対応記述は単体Hull29の時点の記録として読む。

2026-10-07開始、2026-10-08確認。「形状の種類」に対する範囲回答「ConvexHullを優先する」へ対応。ブランチ`codex/physics-controller-next`。長期計画9.3の任意凸形状追加工程、週33〜35・43〜44を参照し、既存[Query](physics-query-usability-progress.md)の公開入口を使う。

## 今回の範囲

- 所有した最大32点からの決定論的Cook、closed convex solid、COM中心化とuniform volumeの全慣性。
- 単体HullのBody／接触／Ray・Overlap・short Cast／限定CCD／完全保存、一般ECS pending生成とEntity Query。
- source SDK9の公開API利用、可視Labの実face描画と既存Save／Load／Replay。
- 既存形状の保存契約・数値経路・反復予算を保持。Compound Hull子／Controller／primitive CASは具体拒否。

公開範囲・例・限界は[契約](../spec/physics-convex-hull-v29.md)。Cylinder／Heightfield／動的凹Meshと汎用頂点編集UIは後続。

## 検証

必要な確認をWindows CoreCLRへ限定した。最終結果は[簡易記録](../artifacts/convex-hull/summary.json)。

|確認|結果|
|---|---|
|Cook・解析値・接触・Query・CCD・保存・一般ECS|40項目成功。Cube体積慣性、tetra全tensor、入力順／重複／内部点と所有コピー、非AABB corner、Mesh浅接触のfeature分離、plane manifold CCD、material／filter／sleep／Joint28／kinematicの保存を確認|
|別プロセスのwarm再開|2項目成功。完全warm保存から8Tickの全bytes一致|
|既存Query|54項目成功。旧幾何／owner／Game／保存の対象回帰|
|生成source SDK9|5項目成功。独立consumerがHull Asset／Body／Query／owned pending生成・再開と旧Joint28 Game保存を使用|
|可視Lab CPU|5項目成功。pending Save／Load、16Tick再開・Replay、実face Meshの登録と初期Load|
|実GPU Lab|4項目成功。実Win32操作20Step／Load／Replay、画像、正常終了。Vulkan Created=Destroyed=237、live0／allocation0、submitted=completed=44|

対象110項目。最終Sample／Lab／SDKのBuildは警告0・エラー0。復元は既存NuGet供給を使う私有cached restoreで、共有lock／依存を変更せずauditはオフライン省略。出荷・NativeAOT・ARM64・全旧回帰・CIは認証しない。

初期fixtureのgeneric型／Session API名とSDK consumerのinstance Load指定を修正した。clip交点へ非共有planeを引き継ぐ実装が接触Feature衝突を生む問題を修正し、浅いtriangle cornerの回帰を確認した。回転restでHullの一次arm速度が抜ける問題も全頂点上界へ修正した。現在の接触が離れ、別頂点が接近する境界では具体的な`SHAPE_SWEEP_INITIAL_ROTATION_PROXIMITY`とState保持を確認し、継続回復の完成とは扱わない。

高速32m/sの単一点CCDは角速度上限へ達して原子拒否する。面を使うmanifold CCDの代表では貫通を防ぐ。上限・反復予算・検証閾値は緩めていない。失敗経緯は簡易記録へ集約し、今回の私有Build／SDK／Shader／詳細ログを削除する。旧証拠と共有供給は維持する。

整理完了。今回の696file／115,357,373bytes（約110MiB）を削除し、簡易summary・10小型証拠だけを残した。共有供給と過去の証拠は変更していない。
