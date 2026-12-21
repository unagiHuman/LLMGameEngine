# 計画：guinea-herd を Unity 7 の ECS へ移す

2026-12-21。計画だけ。**着手は未定**で、まだ何も作らない。判断は利用者、計画は Claude。

## 決めたこと（利用者、2026-12-21）

- 移すなら **Unity 7** に合わせる。Unity 6 では作らない。
- **ECS ベース**（Entities、Burst、Jobs）で作る。GameObject を 1 匹ずつ置く形にはしない。
- 今は手をつけない。

## 前提（2026-12-21 時点の公開情報。着手時に確かめ直す）

- Unity 7 は Unity 6 の続きで、CoreCLR、.NET 10、C# 14 を使える。プレビューは 2026 年 12 月、正式版は 2027 年の第 1 四半期の予定（Unite Seoul 2026 の発表）。日付は確定していない。
- Unity 6.7 の CoreCLR は実験扱いで、Mac・Windows・Linux だけ。
- Burst の `FloatMode.Deterministic` は 64 bit で動く。数学関数を決まった実装にし、非常に小さな数（subnormal）を 0 にそろえる。NaN の中身は保証しない。Burst の外（managed code）から来た値や、ハードウェア固有の命令を使うと崩れる。

## 今の開発を邪魔しない（利用者、2026-12-21）

LLM が three.js を TS で書く今の作り方を、移植のために変えない。

- **TS と three.js は見た目の正本のまま。** 地形、毛、歩き方、カメラ、HUD は、今後も LLM が TS で自由に書く。生成を C# に寄せる、見た目の数値を別の file に出す、といった変更はしない。Unity では作り直すと割り切る。
- **今のゲームの開発に、移植のための決まりを足さない。** 書き方の制限（static 関数に分ける、列を表にする、物理を入口の後ろに隠す）を、開発中の LLM に守らせない。
- **整理は、移植を始めるときに 1 回だけ、写しの上で行う。** 元のゲームは変えない。写しの整理は動きを変えない作業にし、`--herd-test` の hash が整理の前後ですべて一致することで確かめる。
- 今やってよいのは、コードを変えない文書の追加だけ（例：検査の項目と合否の線の表）。やらなくても移植は困らない。今の計算コードは、配列を番号で回すループで書かれていて、もともと Burst に近い。

移植のときに写しで行う整理：

1. system の中身を、配列と数値だけを受け取る static 関数に分ける（`IJobEntity` から同じ形で呼べるように）。
2. 匹ごとの列とその型を、コードから一覧に書き出す（`IComponentData` の設計図）。
3. 物理（SoftStep）を使う所を、狭い入口の後ろに置く（Unity Physics に差し替えるため）。

## 何を移し、何を作り直すか

今のゲームは、計算が C#（約 6,800 行、うち検査用の道具が約 1,800 行）、描画・入力・音が TS と three.js（約 4,400 行）。エンジン側では、群れの ECS（`Engine.Simulation.Fast`、約 1,300 行）と物理（`Engine.Physics.SoftStep`、約 6,400 行）を使う。

**基本の方針：コードは移さず、設計と数値と検査を移す。** 今の C# は普通のクラスと配列なので、Unity 7 で compile できても Burst は効かない。Burst が効く形（`IComponentData`、`ISystem`、`NativeArray`）に書き直す。

| 今 | Unity 7 | 移し方 |
| --- | --- | --- |
| `Tuning.cs`、`Profile.cs` の数値 | 同じ数値の定数、または `ScriptableObject` | そのまま写す |
| Fast ECS の kind（表）と列 | Archetype と `IComponentData` | 列ごとに component を決め直す |
| system（`PigSense`、`PigMove`、`Giant`、`Footing`、`Climb` など） | `ISystem` と `IJobEntity`（Burst） | 式と順序を写し、書き方を直す |
| 近所探し（`Grid.cs`） | 固定の格子と `NativeArray` の詰め直し | 同じ考え方で書き直す |
| 水の流れ（`ValleyFlow`、`StreamFlow`、`River`） | Burst の job | 書き直す。量が多い（約 900 行） |
| SoftStep（石、石垣） | Unity Physics（DOTS） | 移さず、置き換える |
| 64 Hz の固定刻み | `FixedStepSimulationSystemGroup`（1/64 秒） | 設定する |
| `FastRenderBridge`、`ecs.js` | 不要（Entities Graphics が `LocalToWorld` を読む） | 消える |
| 補間（前の刻みと今の刻み） | 描画側で補間する system | 作る |
| モルモットの形と毛色（`model.ts`、`coat.ts`） | メッシュと Shader Graph | 作り直す |
| 歩き方の頂点シェーダー（`gait.ts`） | Shader Graph と、個体ごとの値（`MaterialProperty` の component） | 作り直す |
| 地形・谷・川・草・石垣の形（`canyon.ts`、`sward.ts`、`range.ts`、`wall.ts` など） | C# でメッシュを作る | 作り直す。TS で最も大きい部分 |
| カメラ（`RunCamera.cs`、`camera.ts`） | Cinemachine、または自前 | 酔わない規則（下記）を守って作る |
| HUD、入力、音 | UI Toolkit、Input System、AudioSource | 作り直す |
| 検査の道具（`RunAudit`、`HerdTest` など） | Unity の Test Framework と、窓なしの実行 | 項目と合否の線を写す |

## 結果の一致について

- 今のエンジンとビットまで同じ結果は、**目指さない**。subnormal と NaN の扱いが違い、物理も別物になるため。
- Unity 版の中では決定的にする。Burst は `FloatMode.Deterministic`、乱数は種から作る、入力は刻み番号で記録する。同じ入力の記録から同じ hash が出ることを検査する。
- 今のゲームとは「見た目と数字が同じくらいか」で比べる。比べる数字は、95％が持ち場に入るまでの秒数、群れの広がり、橋と球の成功率、匹数の増減など。今の `--herd-test` の項目を使う。

## 段階

各段階の終わりに報告して止まり、次へ進むかを利用者が決める。

**段階 0：下調べ（半日程度）**
- 今のゲームの区切りのよい版を写し、上の「移植のときに写しで行う整理」を行う。hash の一致で確かめる。
- Unity 7 の Entities、Entities Graphics、Burst、Unity Physics の版と、CoreCLR で動くかを確かめる。
- 空の場面に、10 万個の箱を Entities Graphics（GPU Resident Drawer）で出し、Mac（Apple M3）と Windows の描画時間を測る。
- 今のエンジンの計算 DLL（net10）を、Unity 7 の CoreCLR で読めるかを試す。読めれば、段階 1 で「今の計算」を同じ場面で動かし、見比べの基準にできる。読めなくても先へ進む。

**段階 1：群れだけ（合否を数字で決める）**
- 平らな地面で、ボスに付いていく 10 万匹と、「固まる ⇄ 弾ける」。
- 合格の目安：
  - 計算は 1 刻み p95 13 ms 以下（今のエンジンの課題 1 と同じ線）
  - 描画を含めて 60 fps
  - 決定性の hash が一致
  - 持ち場に入るまでの秒数が、今のゲームと同じくらい

**段階 2：歩き方と毛色**
- 1 匹 100 三角形以下の形、歩き方、毛色。近くでも遠くでも、今の three.js 版と並べて見劣りしないこと。

**段階 3：地形と見せ場**
- 牧草地（食べると減る）、谷、川と橋、崖と球、石垣（Unity Physics）。

**段階 4：カメラ、HUD、音、通しプレイ**
- 3 万匹で始まり 10 万匹まで増える通しプレイを、今のゲームと見比べる。

段階ごとの作業量は、段階 0 の結果を見てから見積もる。今の大まかな見方では、計算の書き直しより、地形・毛・歩き方の見た目を合わせる方が手間が大きい。

## 守ること

- 今のゲーム（`artifacts/mac/games/guinea-herd`、branch `game/guinea-herd`）は変えない。Unity 版は別の場所に作る。移植の準備のためにも変えない（上の「今の開発を邪魔しない」）。
- 数値と合否の線は、今のゲームのものを使う。通すために緩めない。
- 見た目は実機の GPU で確かめる。近景と遠景、短いカメラの移動を見る（`spec/render-distance-quality-review-v1.md` の考え方）。
- カメラは酔わない作りにする（急な回転・揺れ・ズームを避ける）。
- 実装を Astra に頼む場合は、段階ごとに作業指示書を書く。

## まだ決めていないこと

- 着手の時期（Unity 7 のプレビューで始めるか、正式版を待つか）
- 置き場所（新しい repository か、この repository の `games/` か）
- 対象（Mac と Windows だけか、iPhone や WebGPU も含めるか）
- 今の three.js 版を、Unity 版ができた後も続けるか

## 参考

- [Unite Seoul 2026 Keynote Recap: Announcing Unity 7](https://unity.com/blog/unite-seoul-keynote-2026-recap)
- [CoreCLR, Scripting, and Serialization Update - June 2026](https://discussions.unity.com/t/coreclr-scripting-and-serialization-update-june-2026/1723299)
- [CoreCLR scripting back end (Experimental) – Unity 6000.7](https://docs.unity.com/en-us/engine/6000.7/manual/programming-environment/scripting-backends/coreclr)
- [Float precision and determinism – Unity 6000.7](https://docs.unity.com/en-us/engine/6000.7/manual/programming-environment/script-compilation/burst/compilation/float-precision-determinism)
- ゲームの設計：branch `game/guinea-herd` の `games/guinea-herd/GAME.md`
