# 自然環境表現ロードマップ — theHunter: Call of the Wildを制作基準に加える

2026-10-24、ユーザー指定による方針追加。UE相当の汎用機能を長期目標として維持し、
**theHunter: Call of the Wildのような、森林・草原・水辺を歩き、光・天候・風・生き物の変化を感じられる自然環境**を、当面の表現開発の代表課題にする。
機能の有無に加え、同じシーンで組み合わせたときの見た目、動き、操作、負荷を評価する。

本書は実装計画。2026-10-24に[N0代表課題とN1の地形・地表・接地歩行](nature-terrain-progress.md)の基本経路を受入。
同日、[N2のseed配置・共有prototype・風・cutout影](nature-vegetation-progress.md)も3Runtime／実ブラウザーまで限定受入。形状・材質と時間品質を継続する。
同日、[N2の入れ子LOD・連続密度](nature-vegetation-transition-progress.md)を3Runtime／実Chromeまで限定受入。色と影で共通のUV coverage・主描画observerを使い、完全fade後のみ詳細instanceを除去する。
同日、[N2のGPU草・一括描画](nature-gpu-grass-progress.md)を3Runtime／実Chromeまで限定受入。根元固定の頂点風と法線・影を共通化し、色／影を各4drawへまとめた。配置・距離選別のCompute／Indirect化は次工程。
同日、[N2のGPU配置・選別・compaction／Indirect](nature-gpu-grass-indirect-progress.md)を3Runtime／実Chromeまで限定受入。配置とcamera／lightの独立した安定圧縮をGPUへ移し、通常frameの草件数readback0で各4Indirect callへ接続。従来の風・連続fadeを維持した。遮蔽／Hi-Zと密度拡大・時間品質は継続する。
固定profileと限定範囲の3Runtime確認であり、森林・湖面や参考作品相当の画質、下記の全機能の完成を意味しない。
N0〜N7は依存順であり、完成予定日や工数の約束ではない。G1〜G8／LG0〜LG5／UE対応表のIDと既存の実装履歴は保持する。
対応IDは利用する能力カテゴリを示す。各段階に必要な部分の完成を、そのカテゴリの全機能完成へ拡張しない。

## 1. 参考作品から採用する表現上の要件

公式紹介は多様な地形・植生・動物、昼夜、動的天候、風、環境音と動物行動の組合せを挙げている。
[公式ゲーム紹介](https://callofthewild.thehunter.com/thehunter-base-game/)、
[開発元の作品紹介](https://avalanchestudios.com/games/thehunter-call-of-the-wild)を2026-10-24に確認。
開発元はApex Engineによる自然環境制作を説明している。[開発元の技術紹介](https://avalanchestudios.com/technology)。

以下の必要機能と工程は、その体験を目指す**LLMGameEngine側の設計判断**であり、参考作品の内部実装の説明ではない。
公式紹介から、その作品が特定のGI・植生・地形・streaming方式を使っているとは推定しない。
UEの機能名との対応と、作品に見られる表現の到達度は別に記録する。

| 表現の軸 | 制作する状態 | 特に確認すること |
|---|---|---|
| 森・草原・地表 | 樹冠、幹、低木、草、落葉、土、岩、道の複数の層がつながる | 浮き・貫通、均一な配置、地表の反復、葉の板感、林内と林外の密度差 |
| 近景から遠景 | 足元の草から斜面・対岸・山並みまで構図が続く | 葉や草の消失、HLODの明るさ・輪郭の変化、地形の継ぎ目、遠景のちらつき |
| 光と大気 | 林冠の影、葉の透過感、木漏れ日、逆光、空・霧・遠景の色が整合する | 黒つぶれ、光漏れ、影の縞・浮き、風で動く影の不一致、露出の急変 |
| 時間・天候・水 | 昼夜、雲、霞、雨、濡れ、湖や川の反射・岸辺が連動する | 空と地表の時刻差、濡れの一括切替、水際の断絶、晴雨切替の残像 |
| 生き物 | 四足動物の体形・毛並み・接地・歩行、鳥や虫の気配が成立する | 足滑り、関節崩れ、斜面への沈み、遠景個体の消失、Animation LODの跳ね |
| 音と応答 | 風、葉擦れ、鳥、水、動物の声と足音が位置・距離・地面に対応する | 左右・前後・距離の不整合、cell境界での音切れ、視覚上の風と音の不一致 |

最初の制作対象は温帯の森林・草地・湖畔。地域・季節・動物種を増やす順序は、そのシーンが成立してから決める。
狩猟に固有の詳細な弾道・創傷・戦利品・ミッション、multiplayer等は、作品として必要になった段階で既存Gameplay計画へ接続する。

## 2. 現在の基礎と不足の位置

下表は既存コード／契約・受入記録への入口。部品があることと、森林シーンへ統合済みであることを区別する。

| 領域 | 再利用する現在の基礎 | 自然環境に向けて補うこと |
|---|---|---|
| 地形 | 既存`WorldTerrainHeight`のCPU／GPU採取に加え、[N0／N1](nature-terrain-progress.md)のportable整数高さ・境界保持patch LOD・地表・接地歩行を3Runtime／SDK／Webへ接続 | 地形編集・一般Controller／ジャンプ・overhang、LODの時間品質、cell管理／streamingと素材品質。N1の点接地を一般capsule衝突へ拡張しない |
| 大量描画・距離 | 既存instancing、[距離LOD](instant-game-light-lod-progress.md)、[hysteresis](instant-game-lod-hysteresis-progress.md)、[crossfade](instant-game-lod-crossfade-progress.md)と[N2のseed配置・共有prototype](nature-vegetation-progress.md)／[入れ子LOD・連続密度](nature-vegetation-transition-progress.md) | 植生の形状・材質とsubpixel品質、階層culling・cluster／HLOD・impostor、batch最適化、FOV／zoomを考慮した選択。汎用LODを森林全体の完成としない |
| 材質・光・影 | Surface／normal map、Scene Light、Camera追従cascade、[SSGIの受信面フィルター](instant-game-ssgi-surface-filter-progress.md)、[N2のcutout色／影・共通風matrix](nature-vegetation-progress.md) | 遠景alpha mipとちらつき、物理的な両面葉の透過、枝階層の風とMotion／Temporal、影のLOD遷移、広域の間接光供給 |
| 空・霧・雲・水 | [大気の制作・更新](atmosphere-residual-progress.md)、公開Volume Fog、[海・沿岸表現](coastal-quality-authoring-progress.md)等の限定成果 | 同じ自然環境と共通時計への統合、必要Targetへの公開、日照／霧／雲影／水面の整合、湖・河川・雨・濡れの品質と費用 |
| 動物 | [Skin／Clip](instant-game-skeletal-progress.md)、[Mixer](instant-game-animation-mixer-progress.md)、[State Machine](instant-game-animation-state-progress.md)、[G6 SDK](instant-game-g6-sdk-progress.md) | 四足動物の制作例、接地IK・移動とAnimation同期、必要なGPU Skin／変形Motion、個体と群れの距離別更新、地形上の移動・知覚 |
| Audio／操作 | Audio Asset／mixer、Windows・Web Host、Input／Camera、基本NPC／Perception | Listener基準の3D位置・距離／遮蔽、環境音zone、地面別足音、共通の風・天候との連動。既存PCM再生を高度な環境音響の完成としない |
| 広域World／素材 | Scene／Prefab／GLB、Asset Cache、明示Cook／Reload・保存、既存の所有／失敗時保持 | cellの非同期読込・取消・GPU公開・退避、遠景代理、必要な大規模座標、動物と変更差分の保存、視覚・物理・AIの整合 |

SSGIのMesh補完は旧経路96三角形、重点経路32三角形／発光16三角形の限定機能。
森林の全三角形をそのまま登録する設計にはしない。cellごとのProbe／環境光、必要な遮蔽代理・空間加速と組み合わせ、
screen GI・画面外補完・更新費用の役割をN3／N4で決める。既存上限を無断で引き上げない。

## 3. 実装順序と段階の完了判断

N0の初回profileとN1の静的heightfield・地表・接地歩行に続き、[N2のseed配置・共有prototype・風・cutout影](nature-vegetation-progress.md)と[入れ子LOD・連続密度](nature-vegetation-transition-progress.md)を限定受入。[草の密度・形状／材質と移動gust](nature-grass-quality-progress.md)の限定実装に続き、植生素材・coverage mip／subpixel時間品質と遠景への連続性を進める。
N3の簡易な空・光は初期シーンから使い、天候全体の完成をN1／N2の前提にはしない。
負荷の観測は全工程で行い、N4やN7まで先送りしない。

| 段階 | 実装・制作すること | 主な依存／既存目標 | 進むための確認 |
|---|---|---|---|
| N0 代表課題 | 素材・単位・座標・参考画角、植生密度・個体数・移動経路、品質profileと予算を固定。現行API／Targetの差を記録 | LG0／LG2、R25／R26／A09 | 参照の画像・動画位置と利用可能な素材の由来、Scene仕様、未対応一覧を保存。ここでは画質達成を宣言しない |
| N1 地形・地表・歩行 | 高さからTerrain Mesh、隣接patch／LOD境界、土・草・岩・落葉のlayer／macro variation、道・岸、同じ高さに基づくcollisionとCamera／Controller | G1／G4／G7、R25、P0-01〜05／09、P1-31 | 起伏を歩き、patch端を往復。穴・段差・浮き、地表の格子／反復を確認。保存復元と失敗候補の旧地形保持 |
| N2 植生・風・影 | [草の性能工程](nature-grass-performance-progress.md)（Population v6・近景8刃の影12〜18m fade／遠景caster除外、private可視bit再利用、色近32／遠20→12刃とv5区域・被覆を保持。旧遠24刃表記を実Mesh12＋8へ訂正）と[草品質v4工程](nature-grass-quality-progress.md#v4-修正工程2026-10-25)（Population v5・世界固定の近遠2window、0.5m／2m・近32／遠24→12刃、高被覆と乾燥区域／裸地の回復・草地の彩度、旧v1〜v4互換）を基礎に、再現可能な樹木／低木／草の配置、slope／密度／除外域、batch／culling、cutout・両面葉・透過感、風と同じ変形のShadow／前位置、密度・LOD／impostor | N1、R04／R05／R08／R21／R23／R26、A09、P1-38／39 | v6の3Runtime各131条件・実Chrome23＋Scene100・両Windows180Presentと近遠／移動を確認。同process・Tick0・10秒待機のChrome stage近11.076／遠8.847ms。通常18.481／21.365ms、CoreCLR通常近15.645msと条件変動は保持し、固定Core比較では短縮。proxy・樹木縞・subpixel／Motion・Hi-Z／streaming、写実／全frame60は未受理 |
| N3 環境の一体化 | 共通時刻・天候・風、Sky／Sun／IBL・影／霧／雲影、林内の環境光／Probe＋SSGI、湖・緩い河川・水際、雨・濡れの最小接続 | N1／N2、R07／R08／R10〜14／R18／R19／R21／R27／R30 | 朝・昼・夕／曇雨と林内外・水辺で色・光量・反射・接触が連続。時刻切替とCamera移動の破綻、GPU pass費用を確認 |
| N4 広域化 | world cell、非同期Asset／Texture／Mesh読込・取消・preload、Terrain／植生HLOD、必要なorigin精度、cell差分保存、CPU／GPU予算と寿命 | N1／N2、R04／R23／R25／R26／R31、E12、P2-06 | 複数cellを越えて戻る。読込時の穴・停止、物理／AIとのずれ、個体の重複、退避後の資源と再開状態を確認。N3の更新にもcell寿命を適用 |
| N5 動物・生態の表現 | 四足動物のrig／material／毛並み、歩行・走行・休息の遷移、地形接地／足IK・移動同期、Animation／Skin更新LOD、採食・休息・警戒・逃走と群れの基本 | N1／N4、G5／G6、R28、E05／E06、P1-21〜25／28〜30／33、P2-01／02 | 斜面・草地・水辺で接地と足滑り、向き・速度変化、遠景／zoom／cell復帰を確認。消えても個体の状態を維持し、保存復元を通す |
| N6 音と環境応答 | 3D Listener／attenuation／遮蔽、風・葉・鳥・動物・水の音zone、地面別足音、必要な草の押し分け・足跡、視覚／音／風の知覚入力 | N2／N3／N5、E09、P0-12／13、P1-30／36 | 位置・距離・向き・遮蔽の変化を実再生で確認。cell／天候の切替、Pause／focus復帰・終了、動物の反応との対応 |
| N7 共通制作・SDKと総合評価 | 自然環境用の公開C#部品・素材Cook／生成例、Source不要SDK、品質profile、保存・再開、必要なTarget接続、性能改善と代表シーンの品質レビュー | N0〜N6、G7／LG1〜LG5、A07／A09／A10／A15、E12／E17 | エンジン内部を編集せず別ゲームとして生成・Build・操作・保存復元。対象のCoreCLR／NativeAOT／WASM・実ブラウザーを確認し、未対応と画質／性能未達を明記 |

N7のSDK接続を最後だけの一括作業にはしない。各段階の公開API・最小例と対応Targetを更新し、N7で共通シーンとしてまとめる。
樹木・草の配置はbiome・高さ／傾斜・湿り・林冠・道／水際の除外域、seedと作者のoverrideから再現し、局所の再生成にも対応させる。
動物1体の既存Clip再生・接地の小さな制作例はN1以後に先行でき、個体保存・群れ・広域再訪の統合をN4へ接続する。
GPU Skin、NavMesh、仮想Texture／geometry等は、その段階の品質・容量・費用の不足から範囲を決める。
既存のbatch／LOD／cacheで足りる部分は再利用し、高度な方式の全機能完成を自然環境制作の着手条件にはしない。

## 4. 最初の代表シーンと品質確認

初期案は**256m四方程度の、林内→林縁の草地→湖畔→見晴らしの良い斜面を歩くシーン**。
64m区画を4×4にする等の構成をN0で選び、高さ解像度・密度・読込単位を記録する。
N1の最小接続は隣接する少数patchから始める。1km級の移動・複数cell往復はN4で追加する。
これらの寸法はLLMGameEngineの試験案であり、参考作品の仕様値ではない。

| 条件 | 確認する見え方 |
|---|---|
| 近景・約0.5〜10m | 草・幹・葉・土・岩の材質と厚み、足元の接触、押し分け、動物の足／毛並み |
| 中景・約10〜150m | 林冠と低木・草の層、風の空間差、木漏れ日、複数個体の移動と地形への接地 |
| 遠景・約150〜1000mを見通せる画角 | 地形と樹冠の連続性、霞・空・山並み、LOD／HLODの密度と明るさ。歩行可能範囲とは別に宣言 |
| 視点・時間の変化 | 一人称の右drag／移動、近遠の往復、FOV zoom、風の強弱、朝昼夕、晴→曇→雨。N5以後は動物の一連の動作 |

同じBuild・素材・seed・Camera経路・時刻・露出・解像度・History条件で比較する。
参考作品の画面は出典・版・場面・画角を記録し、実写の自然物も材質・形・動きの参考にする。
参考素材の権利、制作物の素材／モデル／音声のライセンスと出所を管理する。
素材の実寸・texel密度、sRGB／Data、normal／tangent、opacity／両面、風用の重み／pivot、rig／influenceとclipをN0で照合する。
現在のimport・Texture・Joint等の上限に合わない素材は、対応範囲・変換・新profileの必要性を記録してから採用する。
公式ページを確認しただけで、特定動画との画質一致を達成済みにはしない。

日常確認は[近遠の品質ルール](../spec/render-distance-quality-review-v1.md)と[検証方針](../AGENTS.md#検証の範囲と完了判断)に従う。
変更に直結する少数の画角と短い移動・時間変化から始め、同じ問題の大量撮影や全旧suiteの再実行を常態化しない。
数値・所有／保存、機能動作、見た目と動き、性能を別に判定し、重大な表示破綻は次工程へ持ち越さず対象を直す。

## 5. 規模・性能・共通Runtimeの条件

- N0で対象GPU／CPU・driver、解像度、品質、密度、描画距離、zoom、動物数、移動／天候条件を固定する。密度を落とした別条件を同等品質の高速化として扱わない。
- Nativeの最終性能目標は1080p／60fps。GPU stage単体や短い平均を安定60fpsと呼ばず、CPU更新／Skin／culling・Draw／upload・GPU pass・Present、中央値／p95／p99／最悪値・読込停止を分けて記録する。正式な連続運転・全frame評価は対応する性能工程で行う。
- Webは同じScene／seed・ゲーム状態を使い、植生密度・影・霧・解像度等の品質profileと未対応を明示する。Nativeと異なるGPU／extentの時間を直接速度比にしない。CoreCLR成功をNativeAOT／WASM成功へ拡張しない。
- 通常実装はWindows代表経路から始め、SDK・AOT・interop・Web境界の変更時に該当経路を追加する。3Runtime／空cache／実ブラウザー等のユーザー指定がある工程はその範囲まで確認する。計画文書の変更だけでBuild／GPU試験を要求しない。
- 既存のShader・numeric／GPUメモリ・保存／transaction予算を維持する。新しい大規模用profileが必要なら、容量・拒否・取消・候補失敗時保持を先に定め、旧上限を一律に解除しない。
- Terrain・植生の視覚データと、物理／Navigation・知覚が使う値の対応を公開契約にする。GPU描画のfloat結果をSimulationへ直接戻さず、風・時刻・個体・cell状態は保存／Replay可能な入力・時計・seedから供給する。
- 未読込cell、GPU upload失敗、破損Asset、古い候補、cell退避／origin移動時に、受理済みScene・camera・保存状態とGPU寿命を保つ。再訪で個体や音が増殖しないことを確認する。

## 6. 既存ロードマップへの反映と次の着手

| 既存の目標 | 今回の優先付け |
|---|---|
| UE相当の能力対応表 | 長期の機能範囲・比較版を維持。R25／R26／A09、R08／R18／R19、E05／E06／E09／E12を自然環境の工程へ対応付ける |
| G1〜G8／49カテゴリ | IDと達成状態を維持。P1-39、P2-06、動物に必要なP2-01／02等は、この代表課題の実装順では前へ出す。一般カテゴリのP2という元分類は消さない |
| SSGI／材質／影 | 受信面フィルターまでの成果を再利用。葉・風・接地・遠景に必要な不足を先に取り、局所MSEの微調整だけを次工程の既定にはしない |
| 海・沿岸制作 | 成果と未達を保持。最初の自然環境では湖・河川・水際を優先し、砕波・泡の細部は必要な場面の品質工程へ置く |
| LLM制作・汎用エンジン | 地形・植生・生物・環境を公開C#の再利用部品として作る。固定の森Sampleや専用Backendだけで済ませず、別ゲームから生成・変更・診断・保存・配布できる入口を残す |
| 追加ジャンル・高度方式 | vehicle／XR／network、映画・VP、完全な毛髪／RT／virtual geometry等は長期表に残し、作品の必要性・計測した不足から着手順を選ぶ |

**次の実装候補はN2の草proxy／植生素材とsubpixel時間品質。** [性能工程](nature-grass-performance-progress.md)でPopulation v6の近景8刃影・12〜18m fade／遠景caster除外と可視bit再利用を採用し、v4の被覆・区域・色のMesh／LODを保持した。固定条件のChrome stageはv2近14.746／遠12.780、v4近13.369／遠12.124、今回11.076／8.847ms。通常検証値18.481／21.365msとCoreCLRの遅い原本、clock条件差を残す。写実・全frame60FPSは受理しない。[草品質v4](nature-grass-quality-progress.md#v4-修正工程2026-10-25)までの近景被覆・乾いた斜面の成果と旧互換を維持し、低ポリproxyの三角形・根元反復・樹木カードの縞・coverage mip／subpixel・風Motion／Temporalを次へ残す。Hi-Zは今回実装せず、遮蔽率と段別費用を測って採否を決める。
N0の初回profileとN1の限定範囲は[実装・受入記録](nature-terrain-progress.md)を参照する。
次は樹木カードの縞、草proxyの形状と葉の透過／coverage mip・subpixel時間品質を同じ歩行シーンで改善する。計測前CPU負荷／clock条件とGPU stageを分け、遠景raster費用も継続する。世界固定windowはN2の限定対応で、N4のcell／streaming全体の完成とはしない。Hi-Zは遮蔽率と段別費用を測って選び、現状のstage時間だけで必須とはしない。
N2全体の完了とは区別し、N3以後の計画と、写実品質・全frame性能の未達を維持する。
