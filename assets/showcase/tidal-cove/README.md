2026-10-16：[連続座標場による沿岸泡の改善](../../../plans/tidal-foam-shape-flow-progress.md)／[制作契約](../../../spec/tidal-foam-shape-flow-v1.md)。統合済み26runtimeを同byte再利用、EngineBuild0。最終v12はC=0でも二つのraw qを流送し、重み0の側だけを全域共通epochで更新。丸孔・共有辺支持点・同水面のNormal／接触検査を接続。近375＋遠375＋距離250の実1080p連番、5History完了・通常表示画像転送0・終了3run全回収、近遠の最終Atlas／Geometry同byte。広い白板の多孔化と丸孔だけ局所改善を認め、薄いレース網・青灰面／細いfin・自然破断／引き波・参考品質は未達。NoProfileでGPU時間／60FPS未認証。v8数値失敗、v9薄化、v10式上限、v11白面残存を不採用として保持。実GIF・保存点・操作は専用進捗へ。以下は履歴。

2026-10-15：[採用エンジン統合・海デモ](../../../plans/engine-adopted-integration-progress.md)。別セッションの採用済みMesh hash／法線・描画準備・WebGPU／CLI／SDKとLive.Contracts分離を統合し、rootの新しい泡APIを保持。本rootの6project閉包をCoreCLRで再Build、最終46.80秒・警告0error0、新runtime26file。泡の32入力を変更せず、近景375＋遠景375の実1080p PNG・最終場／Geometryが旧v8と全byte一致、通常表示画像転送0・終了2run全回収。新DLLの操作可能windowを実Presentで確認。泡の画質未受理とNoProfile／60FPS未認証は継承。次の制作はartifacts/engine-adopted-integration-20261015/candidate-engine-v2と26製品対応run.ps1を使用し、旧23製品へ戻さない。保存点・実GIF・統合境界は専用進捗へ。以下は履歴。

2026-10-15：[流送泡の多孔性・共有厚み](../../../plans/tidal-foam-porosity-progress.md)／[制作契約](../../../spec/tidal-foam-porosity-v1.md)。出生の密度目標・薄部排水、同Historyの流送chart、新生／残留の座標結合、共有midpoint4面とpixel孔を制作。chart歪みを特異値でfilterし、伸びる網を平均coverageへ戻す。最終v8の32入力／23runtime一致、限定Rendering＋Vulkan Build2（4.171／7.726秒・警告0error0）／19runtime再利用。明示LayeredRows512×256×3、旧固定上限維持、論理payload+6MiB・新Pass／History数0。近375＋遠375＋距離250Present・5History完了・通常画像転送0・終了3run全回収。v9のprimitive guard撤去は175frameの大きいfinで画質不採用、v8同byteへ復元。白V筋・青灰面／角壁・孤立cell網／薄片・自然破断／全水際の参考品質は未達、画質未受理。NoProfileでGPU時間／60FPS未認証。v5の初回Geometry失敗とv7容量拒否を保持。実GIF・比較・保存点は専用進捗へ。以下は履歴。

2026-10-15：[world流送場から生成する沿岸泡](../../../plans/tidal-foam-eulerian-progress.md)／[実装契約](../../../spec/tidal-foam-temporal-quality-v1.md)。固定成熟sheetの前線再配置を外し、標準C#で密度C・体積M・年齢momentと速度をGPU保持／流送し、現在場から局所Geometryを生成。v16は前線速度式を撤去し、保存速度の移流＋水面勾配の圧力＋指数摩擦へ変更。atlas上半(C,M,ageM,clock)／下半(seatY,depth,uX,uZ)、1History、6tile各64,512V／193,536I。共通の連続Hから高さ・Normal・透過を作り、浅水適用域と局所fanの反転を検査。限定Vulkan Build1／7.825秒・21runtime再利用。近遠の連続実映像・GPU数値・回収は専用進捗へ。広い白板／粗い孔縁・細片と全水際の見た目は未達、画質・自然な時間品質／60FPSは未受理。原本・不採用v1〜v15・保存点を保持。以下は履歴。

2026-10-15：[統合泡の時間品質・不採用試作](../../../plans/tidal-foam-temporal-quality-progress.md)／[次方式と受理条件](../../../spec/tidal-foam-temporal-quality-v1.md)。固定3.8秒の成熟sheetを現在前線へ再配置し、後方も牽引する構造を確認。fresh＋2残留cohortのv4〜v6は実GPU終了しても針／fin／wire／後方欠落で画質不採用。5作者fileをrim-v2へ復元、全32入力／23runtime同byte・EngineBuild0。CPU14case46条件は凍結試作限定、GPU独立検査scriptは未実行。次はworldの密度・厚み・年齢を流送→現在場からGeometry生成（未実装）。現行も時間品質未受理。固定Cameraで進入→着水→引き波→残留／切断を連続観察し、疎なGIFだけで認証しない。実失敗画像・復元receipt・保存点は専用進捗へ。以下は履歴。

2026-10-15：[統合泡の白帯・薄片の形態修正](../../../plans/tidal-foam-body-morphology-progress.md)／[CoastalBody契約](../../../spec/tidal-foam-body-morphology-v1.md)。共通H／rhoの低い供給・排水と2D適応抽出へ変更し、凝集rimの厚みを不均等化。open-bottomの下端を実水／地形seat−0.2mmへ接続、39,449V／189,999I・64m配置を維持。最終rim-v2の32入力／23runtime一致、EngineBuild0。実近景4＋遠景4＋距離移動140Present・通常転送0・終了3run全回収。tile1 H／rho bit一致・contact257限定検査、CPU供給801/801。太い白帯・角片は局所弱化したが白面の平板感／細長い薄片／青縁は残り画質未受理。3.8秒固定形状・4.722m岸線jump・残る3stream／自然破断／60FPSは未認証。実GIF・native近遠・操作・不採用Atlasと途中失敗は専用進捗へ。以下は履歴。

2026-10-15：[近景・遠景の泡レビュー](../../../plans/tidal-foam-distance-review-progress.md)。約1mの実Camera・1920×1080等倍で、白い布状の先端／角張った薄片／濃青の接触縁を確認し、画質は未受理。同一Source・runtime・clock3.8・4History各4の近遠Captureを保存。Close Cameraだけを寄せ、泡の描画は未修正。AGENTS.md先頭の近景・遠景・距離移動の品質ルールを今後適用する。以下は履歴。

2026-10-15：[ShoreFoamLabのCoastSun統合](../../../plans/tidal-shore-foam-integration-progress.md)／[接続契約](../../../spec/tidal-shore-foam-integration-v1.md)。ユーザーの明示依頼で、砂浜・海・太陽の既存Sceneへ共有Lab形状を統合。16m×4をカメラ非依存の沿岸64mへ配置し、現在の実GPU水面とsigned接触を使用。動作時のZ16範囲外を実水面・地形・WetnessのZ24延長で修正、FFT周期保持。最終v7の31入力／23runtime一致・EngineBuild0、Scene100＋全幅／左右各4Present、29Pass／4History完了・通常画像転送0・終了4run全回収。全4GPU stream有限・H/rho bit一致、実X投影3201/3201支持。接触枝の最大4.72m差、chart継ぎ目、固定3.8秒形状の成長／切断・MaskedとLab半透明の差は残務。全水際の連続被覆・参考品質／60FPSは未認証。実GIF／デモ操作と次の優先は専用進捗へ。以下は履歴。

2026-10-14：[泡層の表面・水面接続](../../../plans/coastal-foam-layer-surface-quality-progress.md)／[制作契約](../../../spec/coastal-foam-layer-surface-quality-v1.md)。洗い波を実水面と同じ169×193 indexed sheetへ接続し、9tap共通Hと近傍勾配のsmooth Normal、bounded Micro差分、薄部roughness／Filmと砂残留を制作。旧CPU Auto重複とlate閉cellを整理。水／Sheetの前成功位置を同Historyへ格納、rawclock／cold−1でPause丸めを修正。公開SurfaceVisibilityで既存depth maskをexact水IDで限定。最終v17同Sourceの近景288＋全景288Present・6History各288・通常画像転送0・全回収、実GPU Field／pair11条件。限定Vulkan Build10.258秒・警告0error0、256凍結入力の2変更／21runtimefile再利用、CPU旧4／新24・Null7byte比較一致。30Pass／6History、Sheet32,617頂点／193,536index、既存閉泡33,408頂点維持。旧広白面／縦線／濃青縁の弱化だけ局所差を認め、薄板・横band・広い灰Film／wet一体化・自然破断／参考品質は未達。NoProfileでGPU速度／60FPS未認証。v4/v5予算拒否、v7型不備、v12stage拒否、v15入力重複・微細材質off診断は専用進捗。以下は履歴。

2026-10-14：[共通密度・厚みの低い泡層](../../../plans/coastal-foam-density-layer-progress.md)／[制作契約](../../../spec/coastal-foam-density-layer-v1.md)。同frameのCoast q／age／輸送chartからρ／H／drain／Wetを生成し、実水面追従の低いbody、Mask孔、水／砂の白さと濡れを共通A=1-exp(-220ρH)へ接続。最終v14同Sourceの近景288＋全景288・実データ204Present、通常画像転送0・6History全completed・全回収。限定Masked APIの2DLL Build・他19runtime再利用、CPU64・旧Opaque3family hash一致。28Pass／6History・464shell／33,408頂点、Field1MiB。MaterialNormalは現在水面3corner＋同Hから生成。連結・孔・観察patchの開口薄化だけ局所受理、広い紙状白面／灰Film・細い継ぎ目・wet一体化・自然厚薄／細泡／破断・参考品質は未達。Masked Shadow非対応のためbreaker全体CastShadow=false、拒否branchはSource監査のみ。NoProfileでGPU時間／60FPS未認証。次は共通場を維持し、平板感・孔縁／継ぎ目・wet照明→近景小泡。実GIF・製品・試作は専用進捗へ。以下は履歴。

2026-10-14：[洗い波の丸い小cap](../../../plans/breaker-foam-round-cells-progress.md)／[制作契約](../../../spec/breaker-foam-round-cells-v1.md)。Washを一つの滑らかな断面へ替え、既存枠を四つの小cap＋local bridge＋peerへ配分、厳密du／daと低い座面を保持。長さ／幅／高さ.48／.72／.60・angular.12、閉泡Material wrap1.05。最終v5へbyte復元し、同Sourceで近景288＋全景288・実データ204Present、通常画像転送0・6History全completed・全回収。現在World／Field有限、候補最大6（上限14）、512投影不一致0。Geometry3038／25／5、Signal4017／32／8、30Pass／6History・464shell／33,408頂点維持、Engine Build0／23runtime同hash。独立math18条件はv5 Source限定。微細texture v3／v4は溝・装飾、原点補正v6は直線bridge／梯子網の露出で画質不採用。丸小capだけ局所受理、密な接触網・群gap・灰Film／暗い下面・自然破断・参考品質は未達。次は群内／群間の低い接触bodyとpeer接触の寿命整合。NoProfileでGPU時間／60FPS未認証。実GIF・試作・製品・保存点は専用進捗へ。以下は履歴。

2026-10-14：[閉泡の低い座面・短い外縁](../../../plans/breaker-foam-contact-seat-progress.md)／[制作契約](../../../spec/breaker-foam-contact-seat-v1.md)。現在Atlasの9近傍からworld10mm以内の短い外縁を作り、binary対向4pairで孔・溝を保護、小残片の縁を密度で弱めた。現在Washの接触を独立合成し、実泡座面を.001+.70Hへ下げduも同gain、Motionは実頂点を使用。通常追加Pass／buffer0、30Pass／6History・464shell維持、Engine Build0／23runtime同hash。最終v5同Sourceで近景288＋全景288・実データ204Present、通常転送0・全回収。新512投影照合不一致0、World21,816record変化・Wash最大約12mm低下。旧gateの限定172支持点は段階別alpha一致で減衰仮説を裏付けず、遮蔽は未証明。Signal4017／32／8で残り79nodes。一部の低い下縁だけ局所受理、岩状cap・灰膜・自然な一体化と参考品質は未達。次は丸い密な気泡面と構成費用の整理。NoProfileでGPU時間／60FPS未認証。実GIF・途中timeout・製品・保存点は専用進捗へ。以下は履歴。

2026-10-14：[現在閉泡の局所footprint](../../../plans/breaker-foam-footprint-progress.md)／[制作契約](../../../spec/breaker-foam-footprint-v1.md)。現在Worldの実閉shell三角形から8群128×64の局所XZ占有・上下高さを作り、同worldのSignal／Filmへ短い接触支持を接続。空群と空cellの評価を省略。追加3Pass／約2.33MiB、最終30Pass／6History・464shell／33,408頂点。明示ComposedGeometryを限定Vulkan Build1（37.59秒・警告0error0）で追加し、他21runtime同byte、旧枠／owned256MiB／Shader上限保持。最終v5同Sourceの近景288＋全景288・限定データ204Present、通常転送0・全回収。実512点の独立投影照合不一致0、JSON profile28条件passed。実49PNGで空群skip前後RGB一致。局所支持だけ受理、灰膜・角片・自然な座面と参考品質は未達。次はvisible水面でのgate寄与と孔を保つ外縁／密な気泡面。NoProfileでGPU時間／60FPS未認証。実GIF・製品・拒否候補・保存点は専用進捗へ。以下は履歴。

# Tidal Cove — 公開C#で組み立てる海の統合Scene


2026-10-14：[泡body・孔縁・水膜の共通支持](../../../plans/breaker-foam-shared-support-progress.md)／[制作契約](../../../spec/breaker-foam-shared-support-v1.md)。既存current Coastの接触・残留qを閉泡own／peer LifeとMotionへ一度接続し、Signalの同q gateとcoarse W、Colorの公開foam係数から浅水Filmへ接続。粗い.50×.4375m envelopeで、REST／world座標と細孔の完全一致ではない。27Pass／6History・464shell／33,408頂点を保持、新Pass／History／buffer0、Engine Build0／23runtime再利用。最終v3同Sourceで近景288＋全景288Present、限定Motion204・通常転送0・全回収。Geometry3027／25／5、Motion858／22／6、Signal3201／32／8、Color1447／32／8。実204の64活動neck・World／Previous有限、短clockのv2／v3実49PNG同byte。共通支持の接続のみ受理、見た目は小変化で灰膜・角片・wet seat一体化と参考品質は未達。v1 CS8126原本保持、初回新Cook／GPU準備の待ち時間は残る。NoProfileでGPU速度／60FPS未認証。次は同座標の局所footprintと密な気泡面・孔縁の接続。実GIF・製品・保存点は専用進捗へ。以下は履歴。

2026-10-14：[小泡の接触網と不均等な消散](../../../plans/breaker-foam-contact-net-progress.md)／[制作契約](../../../spec/breaker-foam-contact-net-v1.md)。保存した実水接触chartの間へ二列の不等siteを配置し、現在GPU水面を読むpeerへ低い閉neckを接続。接続が先に細り小群・残片へ縮む段階を制作。Washの沈み込みを除き、薄片化したv8を不採用としてv9で厚みを戻した。同GraphのState共有でBodyWash load24→12。固定464shell枠／33,408頂点、27Pass／6History、Engine Build0／23runtime再利用。最終v9同Sourceの近景288＋全景288Present、通常画像転送0・全回収。Geometry2959／21／4、Motion790／18／5。限定GPU204で64活動neck・World／Previous有限・現在XZ Bounds内。低い輪・枝と段階的縮小だけ局所受理、角張った薄片・灰色斑点・Film分離・自然連続破断と参考品質は未達。v4 Cook timeout、v5／6 DeviceLostの原本を保持。NoProfileでGPU速度／60FPS未認証。次はbody・孔縁・水膜の共通支持。実GIF・凍結Source／製品・保存点は専用進捗へ。以下は履歴。

2026-10-13：[小泡の接続・着水後の立体Wash](../../../plans/breaker-foam-network-wash-progress.md)／[制作契約](../../../spec/breaker-foam-network-wash-v1.md)。2／3／4cap＋部分接続で三つ葉loopを削減。着水片を丸め、若い水泡bodyを局所R支持へ限定。退役body枠を保存UVから現在実水面へ再利用し、site別退役と整数modeの前成功Motionを共有。固定464shell枠／33,408頂点、27Pass／6History、Engine Build0／23runtime再利用。最終v3の同Sourceで近景288＋全景288Present、1080p producer／1440×810共有、通常画像転送0・全回収。新Geometry2107／19／3・Motion401／17／5、Signal2695／32／8再利用。実204FrameのWash World／Previous有限・現在XZ Bounds内を限定確認。接続とlate局所体積のみ受理、薄いchild・膜・球の反復・群間接触網・持続白帯と参考品質は未達。v1白板候補は画質不採用。NoProfileでGPU速度／60FPS未認証。実GIF・凍結製品・残務は専用進捗へ。以下は履歴。

2026-10-13：[小泡・実孔と着水から洗い波への接続](../../../plans/breaker-foam-bubbles-wash-progress.md)／[制作仕様](../../../spec/breaker-foam-bubbles-wash-v1.md)。旧plate siteを3不等cap＋3短bridgeへ替え、464閉shell／33,408頂点へ。着水childは拡幅を減らした丸い2lobeと細るneck、主波閉泡だけNormal wrap.55。前成功Landing Historyの16接触を明示1frame遅延でCoastのsource／wet proxy／Flowへ渡し、2.1秒の拡幅とbounded unionを制作。最終v5の同Sourceで近景240＋全景240Present、1080p producer／1440×810共有、通常画像転送0・6History240completed・全回収。State16水接触、実Field有限・足元q.817〜.929。Engine Build0／23runtime再利用、27Pass／6History維持。新Coast3468／31／6・Geometry1966／18／3、Signal2782／32／8を同byte再利用。小泡・実孔とplate削減だけ局所受理、3cap反復・薄い片・広い持続白帯・自然破断と参考品質は未達。NoProfileでGPU速度／60FPS未認証。失敗候補と実GIF、凍結入力は専用進捗へ。以下は履歴。

2026-10-13：[主波の白幕・閉泡群と実水面への着水](../../../plans/breaker-foam-landing-progress.md)／[制作仕様](../../../spec/breaker-foam-landing-v1.md)。104閉shellへ密度を増やし、同出生REST支持と単層coverageで広い白幕を削減。実水面638三角形／静的地形への接触・ParameterUv保存と現在水面追従、低いbody断面と着水後の横拡大・消散を制作。最終v7の同Sourceで実1080p近景240＋全景240Present・通常画像転送0・6History240completed・全回収。16childすべて水面接触、同helperの限定GPU33確認。今回Engine Build0／23runtime再利用、27Pass／6History・State8×12。NoProfileでGPU速度／60FPS未認証。局所改善を受理、似た低い泡片・小泡の接触網／孔・広い着水輸送と参考品質は残務。途中v1〜v4の括弧不足、v5の接触後の浮きと対象製品は専用進捗へ。以下は履歴。

2026-10-13：[実波面追従の泡Geometry・厚みと離脱](../../../plans/breaker-foam-geometry-progress.md)／[C#制作契約](../../../spec/breaker-foam-geometry-v1.md)。採用GPU foam v9は最終水面の三角形へ40閉shell／2,880頂点を接続し、付着・短neck・snapshot離脱・重力落下と前成功GPU Motionを制作。長い薄片v8を短く厚い断面へ調整。最終同Sourceの近景240＋全景240Present・通常画像転送0・全回収、27作者Pass／6History。新旧枠と任意indexed Motionの限定39条件passed。新明示profileだけbackend128資源／64Pass、旧profileとbyte予算保持、検証receipt集約・Live32ファイル／合計16MiB・診断64KiB内の空白省略を追加。参考画質／旧主波の大きい白幕・枕輪郭と自然な着水は未達。NoProfileでGPU高速化・60FPS未認証。次は主波白bodyと閉Geometryの輪郭／密度接続→実落下先から着水泡。原本・途中拒否・製品・実GIFは専用進捗へ。以下は履歴。

2026-10-13：[活動中の巻き波の泡・貼り付け模様の削減](../../../plans/active-breaker-foam-progress.md)／[C#制作契約](../../../spec/active-breaker-foam-v1.md)。採用v48は同packetの有限CrestFoamへFoldの活動時間／Collapseを接続し、freshから大きなR排水孔を除去、保存泡の水平模様は急な戻り面へ載せない。白い波頭は単調な光学厚みで保ち、条件付きC1場を泡専用の照明Normalへ接続。水の光学Normal・Geometry／source／Historyは保持。実1080p近景360＋全景240Present、同Source／23runtime再利用／Build0、24Pass4History・通常画像転送0・全回収。Signal1799／30／8、Color1570／32／8、NoProfileで新GPU時間／60FPSは未認証。二重q制限のv46は白波消失のため不採用。主波の棒／枕状輪郭、実泡体積／自然破断・参考品質は未達。次は同frame GPU波面に接続する泡Geometryと着水／分裂。別の反復texture調整で完成扱いにしない。実GIF・凍結入力／使用製品・診断と保存点は専用進捗から参照。以下は履歴。

2026-10-13：[灰白い面と規則的な泡筋の改善](../../../plans/coastal-foam-irregularity-progress.md)／[C#制作契約](../../../spec/coastal-foam-irregularity-v1.md)。採用v45は同形Y字を不均一なfan／loop／斜めribbon／片側分岐へ変更し、低い泡片の排水とcoarse crownによる細孔の埋め戻しを修正。実画面の大きなgrey-white plateと同形反復は弱まったが、主波の白幕・疎らな細筋・密集細泡／体積と参考品質は未達。Engine Build0／23runtime再利用、CPU27／5clockは4入力同byteのv33から限定継承。最終同Sourceの実1080p近景640＋全景360Present、24Pass4History・通常画像転送0・全回収。Signal1680／30／8、採用v36との実Capture55枚RGB一致、NoProfileで新GPU時間／60FPSは主張しない。失敗したtexture／共通Normal／照明試作は復元。次は水の光学を保つ泡専用Normal／cavityと密なbody支持。工程1を継続し、実GIF・凍結入力／製品・途中失敗は専用進捗とlatest-checkpoint.jsonへ。以下は履歴。

2026-10-13：[泡片と枝の接続・引き波・水膜](../../../plans/coastal-foam-connection-progress.md)／[C#制作契約](../../../spec/coastal-foam-connection-v1.md)。候補v27は実branch三角形へretained128を接続し、幅縮小と寿命を分離、cap最大+1mmと遅いneck分裂へ調整。水面側輸送隆起をbody4mm／rim8mm、浅い後方残留Filmを明示光学proxyへ。今回Engine Build0／23runtime再利用、Carrier18／5clockはv26同Scene・fixtureから限定継承。最終同Sourceの実近景640＋全景360Present、24Pass4History・通常画像転送0・全回収。Geometry4077／32／5、Color1397／31／8で上限維持。局所形状と水膜reliefだけ受理し、広いgray Film／青い下面／tube状枝と参考品質・自然な破断・60FPSは未達。NoProfileで旧GPU値を付替えない。工程1継続、実GIF・凍結Source／製品・途中失敗・比較条件unknownは専用進捗とlatest-checkpoint.jsonへ。以下は履歴。

2026-10-13：[波打ち際の最新保存点final-v22](../../../plans/coastal-quality-authoring-progress.md)。低い白bodyと後方のY枝へ復旧し、泡の独立coverageとContinuous限定WetSand roughness `.50`を保持した。太い接合部v21／Film `.080`は画質不採用。[最終近景の実GIF](../../../artifacts/shoreline-quality-20261012/quality-final-v22-close/recording/shoreline.gif)／[最終全景の実GIF](../../../artifacts/shoreline-quality-20261012/quality-final-v22-scene/recording/shoreline.gif)。同Sourceの640＋360Present・24Pass／4History・通常表示画像転送0・全回収。GPU中央値24.332ms、安定60未達。円pad／節状tube・枝の先行消散・gray Filmと白幕が残り、参考品質は未達。画質受理→沿岸部品→画像比較・自動修正の順を維持し、現状は工程1。実行入力・製品・CPU継承と不採用候補は[最新索引](../../../artifacts/shoreline-quality-20261012/latest-checkpoint.json)を参照する。GIFは作者clockの実Capture previewで、表示FPS測定ではない。以下は履歴。

2026-10-13：[波打ち際の最新進捗](../../../plans/coastal-quality-authoring-progress.md)。主波の高い白幕・縦孔を低い泡帯へ抑え、残留泡を絶対出生年齢で縮小・消散させた。[最終近景の実GIF](../../../artifacts/shoreline-quality-20261012/quality-final-v15-close/recording/shoreline.gif)／[v13全景の実GIF](../../../artifacts/shoreline-quality-20261012/quality-v13-scene/recording/shoreline.gif)。`run.ps1 -FoamLifecycle Cohort`または`-FoamLifecycle Legacy`で選択し、既定Cohortは残留128小泡／36筋、Legacyは旧phase消散。v14の杯形は画質不受理として元に戻した。最終640Present・通常画像転送0・全回収、GPU中央値24.325msで安定60は未達。参考品質も未達で、次は白密部・枝・孔・Filmの共通支持。画質受理→沿岸部品→自動修正の順を維持する。動画は作者clock previewで表示FPSの測定ではない。以下は履歴。

2026-10-13：[波打ち際の画質制作](../../../plans/coastal-quality-authoring-progress.md)。中央6.8mの不規則な密集泡、標準C#のexact-ID多孔体照明、同packetの光学body／水孔を調整した。[近景の実GIF](../../../artifacts/shoreline-quality-20261012/quality-v8-close/recording/shoreline.gif)／[空・海岸の実GIF](../../../artifacts/shoreline-quality-20261012/quality-v8-scene/recording/shoreline.gif)。参考品質は未達。`TIDAL_SHORE_VIEW=Close`はSurface／CoastSunで中央水際のCamera、未指定／Sceneは通常Camera。`run.ps1 -PipelineCacheDirectory <directory>`で海用driver cache、画質作業の`-NoFrameTimings`で毎frame計測列を明示的に止められる。通常の計測既定は維持する。沿岸部品化と自動修正Sessionは、形状と時間品質を受理した後に進める。

2026-10-12：[Live比較UIと世代receipt](../../../plans/live-comparison-ui-generation-progress.md)を追加。Live Game Viewで**Kキー**を押すとPause／Seek／Bookmark／Capture A・B／Compareを操作できる。UIと`eng/render-session.ps1`は同じ命令検査を使い、PauseとFreeCamera入力も同期する。Captureのreceiptはcold開始と実Draw完了のclock・sequence・History layout／generation／framesを保持し、途中resetや片方だけ新snapshotの比較を拒否する。[Kキー・操作契約](../../../spec/live-comparison-ui-v1.md)／[clockと世代の契約](../../../spec/live-session-generation-v1.md)。実GPU結果・対象製品・確認範囲は専用進捗を参照する。次はSessionの永続復元→実LLM制作評価。海の参考画質・GPU負荷・60FPSの残務は保持する。以下は履歴。

2026-10-12：[resource付き泡部品とLive診断](../../../plans/ocean-resource-components-inspection-progress.md)。周期泡Textureとmaterial coverageを公開C#の2factoryへ接続した。Live Game Viewで**Iキー**を押すと受理済みShaderのtyped port・実resource接続・C#呼出し行と、最新候補の失敗診断を確認できる。`eng/render-components.ps1 -OutputDirectory <Live出力> -Json`でも取得する。[操作契約](../../../spec/shader-component-inspection-v1.md)。参考画質と60FPSの残務は保持する。

2026-10-12：浅水包絡、泡coverage、残余Normal、集光用の仮想光学面を[公開OceanShaderComponents](../../../spec/ocean-shader-components-v1.md)の4 factoryへ移した。型付きC#部品を交換・再利用でき、既存の波／History／footprintを呼出し側から明示接続する。[固定製品と新CPU／GPU確認](../../../plans/ocean-shader-component-library-progress.md)。1080p producer／共有608Present・Camera607、候補拒否／旧版保持／同Source復旧・回収を確認。参考画質・新GPU時間・安定60は未認証。

2026-10-12：海面・接触・光学の制作データを[共通C#契約](../../../spec/ocean-surface-data-v1.md)へ接続し、集光の残余計算を[型付きShader部品](../../../spec/shader-components-v1.md)へ分離した。連続作者波面・実Triangle・rasterを区別し、未提供channelや不整合なportを明示拒否する。[対象製品と統合確認](../../../plans/ocean-surface-components-progress.md)を参照する。

2026-10-11：[近景の小泡群・分岐と孔縁](../../../plans/ocean-foam-micro-clusters-progress.md)／[C#制作契約](../../../spec/ocean-foam-micro-clusters-v1.md)。128大lobeを64clusterの256小泡、12rootの36細forkへ配分。中央REST X18m／16.07cmと同openingのCrown gateへ接続。初回小泡の水膜下隠れを画質不受理とし、最終v2でfresh relief3cm・支持付き作者wash座面3cmへ整合。Engine Build0／部分水没v5の25runtime再利用、同最終SourceのCPU14clock75確認、1080p共有600Present／Camera599・通常画像転送0・全回収。24Pass／4History・上限維持、閉泡19424頂点／113040indices・論理53248bytes減、tracked66624bytes減。最終Geometry4037／32／5の1Cook、初回Signal1770／29／8等を再利用。GPU中央値24.974ms／Draw30.941msで安定60未達。[実GIF](../../../artifacts/ocean-foam-micro-clusters/recording-final-v2/foam-close.gif)。太い泡塊は小群へ替わったが密集は細い列、分岐は控えめ。孤立粒・灰膜・多角形・参照品質が残る。次は複数列への密集と群・短枝の接触／年齢配置。以下は履歴。

2026-10-11：[輸送泡の白面・孔縁と泡筋の崩れ](../../../plans/ocean-foam-tail-shape-progress.md)／[C#制作契約](../../../spec/ocean-foam-tail-shape-v1.md)。平らな輸送内部は実密度、隆起rimだけR6光路へ分け、同frame field v3 YのCrownとMaxでW支持内へ接続。四tap C1勾配とcoarse遷移幅.12593、閉筋の低周波輪郭・広いneck・先端からの消散を制作。Engine Build0／部分水没v5の25runtime再利用、最終stage-v4の1080p共有600Present／Camera599・通常画像転送0・全回収。Scene同byteのCPU14clock70確認、独立double fixtureと実画面を区別。24Pass／4History・Mesh数／容量／上限維持、Geometry4037／32／5・Signal1763／29／8。GPU中央値25.130ms／Draw32.015msで安定60未達。[実GIF](../../../artifacts/ocean-foam-tail-shape/recording-final/foam-tail-shape.gif)。旧白plateと黒い四角い孔縁は弱まったが、灰白い薄層・部分的多角形・大きな泡塊と参照品質は残る。次は近景輪郭の解像度予算・小さい泡の密集と分岐。以下は履歴。

2026-10-11：[水際Edge・孔縁の陰影と時間応答](../../../plans/ocean-foam-edge-time-progress.md)／[C#制作契約](../../../spec/ocean-foam-edge-time-v1.md)。同frame fresh高さでdense Edgeを高capへ限定し、低skirtは輸送孔を保持。world固定bubble陰影を除去し、閉泡のattached A Normal gain2.0・G cavityとC1 mipfadeを調整。閉泡exact-IDだけstrict HDR色差とconfidence上限.55、通常HistoryWeightとの積最大.308へ。Engine Build0／部分水没v5の25runtime再利用、stage-v1の1080p共有600Present／Camera599、説明文字列だけ修正した最終stage-v2は64Present／Camera63。通常画像転送0・全回収。24Pass／4History・Mesh・tracked容量と上限を維持。Signal1746／29／8、Color1174／31／8、Temporal356／31／7。GPU中央値25.578ms／Draw33.306msで安定60未達。[実GIF](../../../artifacts/ocean-foam-edge-time/recording/foam-edge-time.gif)。改善は限定的で、輸送泡の広い白面・大塊・角張った孔・参照品質は残る。次は輸送白面と細い孔縁の解像度・自然な崩れ。以下は履歴。

2026-10-11：[fresh・輸送coverage・Filmと孔縁の形状接続](../../../plans/ocean-foam-source-rim-progress.md)／[C#制作契約](../../../spec/ocean-foam-source-rim-v1.md)。同SignalのFresh／Transported／Edge診断とraw Filmを個別表示し、coarse body-or-rim支持を既存頂点field.wへ公開。同支持でground holdとfine coverageを制限し、孔内の不要な残留水膜を弱めた。Fold後worldとFold前restの積微分を分離。Engine Build0／部分水没v5の25runtimeファイル再利用、stage-v3のgame4入力。独立double36case550確認、実1080p共有600Present／Camera599・通常画像転送0・全回収。診断前後5run各360／19Pass1Historyを通常24Pass4Historyと区別。Geometry3971／32／5、既存上限・Mesh・tracked容量を維持。GPU25.150ms／Draw30.948ms、安定60未達。[実GIF](../../../artifacts/ocean-foam-source-rim/recording/foam-source-rim.gif)。広い白面と大きな隆起は残り、2cm全孔の閉Geometry・参照品質は未達。次は水際Edgeのdense帯と白面、細い筋の解像度・陰影と時間品質。以下は履歴。

2026-10-11：[泡の輪郭・孔縁と段階的な崩れ](../../../plans/ocean-foam-edge-quality-progress.md)／[C#制作契約](../../../spec/ocean-foam-edge-quality-v1.md)。閉泡18side×6ring／strand12sideと独立二段neck、既存Data atlas Aのpore-rim Normal、同輸送座標・年齢から局所排水と孔縁高さを調整。Engine Build0／部分水没v5の25runtimeファイル再利用、stage-v1の描画4入力＋CPU説明1入力。CPU14clock70確認、実1080p共有600Present／Camera599・通常画像転送0・全回収。24Pass／4History・既存上限保持、Geometry3922／32／5、Mesh20,260頂点／119,664indices・論理401,184bytes増。GPU25.445ms／Draw31.293ms・tracked515,808bytes増、安定60未達。[実GIF](../../../artifacts/ocean-foam-edge-quality/recording/foam-edge-quality.gif)。角ばりは弱まるが広い膜と大きな隆起、細孔のGeometry一致・参照品質は残る。次はfresh／輸送coverage／Filmの寄与切分けと細い孔縁の形状接続。以下は履歴。

2026-10-11：[動く実波面と閉泡の部分水没](../../../plans/ocean-foam-submersion-progress.md)／[公開Depth・exact Identity](../../../spec/deferred-layer-identity-v1.md)。同frameの水／背景rasterと泡IDを既存光路・Film coverageへ接続し、露出泡はopaqueを保持。新image／Pass／History0、24Pass／4History・既存上限維持。GPU測定v4は343凍結Sourceの32変更、Rendering3.80／Vulkan7.17秒・警告0error0、他21runtimeファイル再利用。最終v5は旧Layerログ表示の互換だけをCPU確認。CPU旧4／新12の3構成IR・Source・Uniform一致と最終小GPU36、owned cold・不正候補の旧状態保持・回収を確認。stage-v2の実1080p共有600Present／Camera599・通常画像転送0・全回収、Color1307nodes／Native32／resources8。GPU25.003ms／Draw30.439ms・native同量、安定60未達。[実GIF](../../../artifacts/ocean-foam-submersion/recording/foam-submersion.gif)。次の画質は粗い輪郭・孔縁と自然な崩れ、水際の時間品質。Camera水没／裏側・隠れたfirst-hit、参照品質／owned8MiB／全root・SDK・AOT・他Targetは残務。以下は履歴。

2026-10-11：[CPU閉泡の前成功形状Motion](../../../plans/ocean-foam-motion-progress.md)／[公開C#・容量契約](../../../spec/cpu-deformation-motion-v1.md)。固定indexの旧World頂点を現在三角形でperspective補間し、既存Motion ComputeとTemporalへ接続。旧UV/32byte頂点・24Pass/4History・上限維持。公開Layer別layout/products・schema5/Plan29、明示ReleaseCookCacheで32製品/64MiB保持、共有Material Shadowのowner計上を修正。最終v6はRendering105/Vulkan236入力の25変更・他21runtimeファイル再利用、Build3.96/7.57秒・警告0error0。CPU49は同4Sourceのv3、小GPU59は最終v6を区別し、重複UV/移動/失敗旧baseline/owned cold/独立Draw拒否・回収を確認。stage-v3/moving-v4の実1080p共有600Present・Camera599・通常画像転送0・全回収、owner論理253.382MiBで256MiB内。GPU25.023ms/Draw30.452ms・tracked+17.57MiB・初回57.07秒、安定60未達。[実GIF](../../../artifacts/ocean-foam-motion/recording/foam-motion.gif)。次は動く実波面との部分水没。細い泡形状/参考品質、snapshot/upload/退役stream、owned8MiB・全root/SDK/AOT/他Targetは残務。以下は履歴。


2026-10-11：[輸送泡の孔縁Geometry・年齢追従と固定Mesh再利用](../../../plans/ocean-foam-cohort-geometry-progress.md)／[C#契約](../../../spec/ocean-foam-cohort-geometry-v1.md)。Continuousの同clock meta/moment4cellから出生座標・age・商微分を読み、fold後の実worldXZへ最大9.5cmの後方孔縁を追加。負/垂直Jではground holdを実接線へ直接微分する。最終stage-v5／moving-final-v5、16game入力、Geometry3914／Native32／resources5、24Pass／4History・既存上限を維持。受理済み234 Vulkan入力の2helperだけをBuild20.21秒／警告0error0、他23runtimeファイル再利用。CPU Meshは不変template＋normal scratch pool、14clock48確認・全頂点bits同一、生成3.412→2.800ms／157,176bytes割当減。実GPU32確認で両buffer再利用・topology変更・旧attachment bits／不正候補保持／回収を確認。1080p producer／共有1440×810の600Present・Camera599・通常画像転送0・全回収、GPU25.005ms／Draw30.395ms、安定60未達。[実GIF](../../../artifacts/ocean-foam-cohort/recording/foam-cohort.gif)／[completion](../../../artifacts/ocean-foam-cohort/completion.json)。細い孔縁・薄膜と参照品質は未達。次は任意topologyのCPU閉泡Motion→動く波面との部分水没。未対応の閉泡History拒否を維持し、GPU1 Fence・hash/copy/vertex upload、owned8MiB・SDK／Native／他Target／全rootは残務。以下は履歴。

2026-10-11：[泡筋の立体的な崩れ・輪郭](../../../plans/ocean-foam-strand-geometry-progress.md)／[C#制作契約](../../../spec/ocean-foam-strand-geometry-v1.md)。前128閉lobeを12side×5ring、岸棚の沿岸方向へ出生位置を固定した30閉strandの節・neck分離・消散を同1Meshへ追加。Continuousの14cm rimをfresh Wash Leadingへ限定し、水面169×193・中央横21.43cmへ細分化。最終stage-v3／candidate-v3、16game入力・Engine Build0／runtime-v4再利用、CPU70／14clock、1080p共有600／Camera599・通常画像転送0・全回収。24Pass／4History・nodes4096／Native32／resources8維持。GPU24.892ms／Draw31.032ms、CPU生成Inspect中央値7.400ms、安定60未達。[実GIF](../../../artifacts/ocean-foam-strands/recording/foam-strands.gif)／[completion](../../../artifacts/ocean-foam-strands/completion.json)。初期v1/v2の海側筋は主波に隠れ最終画質不受理。最終は実節・残片が見えるが、広い膜の孔縁全体とGeometryの一致、CPU常駐化・変形Motion、参照品質／全root／SDK／Native／他Targetは残務。以下は履歴。



2026-10-11：[最新の後方泡・孔成長と裂ける筋](../../../plans/ocean-foam-tail-fracture-progress.md)／[C#制作契約](../../../spec/ocean-foam-tail-fracture-v1.md)。Reference＋Continuousで同輸送座標・mean age／strainから大小孔を広げ、細いbridgeを裂く。既存atlasのBを使い、厚い前縁とR/G細泡は保持する。stage-v16は19製品再利用、1080p共有900／通常画像転送0／回収、24Pass／4History。[実GIF](../../../artifacts/ocean-waterline-volume/recording-rear-v1/rear-foam.gif)。GPU24.747ms・安定60未達。水Filmは残り、泡筋の立体破断・粗い輪郭・参照品質は残務。以下は履歴。
2026-10-11：[最新の厚い水際泡](../../../plans/ocean-waterline-clumps-progress.md)／[実写とC#制作契約](../../../spec/ocean-waterline-clumps-v1.md)。`-WaterlineClumps Auto|On|Off`でContinuousの不透明な先端Meshを選ぶ。水面relief14cm、閉Mesh上端は局所地表から約23cm、付着細泡と同Sun／Sky／Shadow。stage-v15は既存19製品再利用、1080p共有900・通常画像転送0・全回収。[実GIF](../../../artifacts/ocean-waterline-volume/recording-clumps-v8/clump-edge.gif)。GPU約25ms、安定60／参照品質全体は未達。以下は履歴。

2026-10-11：[現在の水際の先端泡](../../../plans/ocean-waterline-edge-progress.md)／[制作仕様](../../../spec/ocean-waterline-edge-v1.md)。前工程の砂上残留泡は先端泡を表していなかった。同描画water−terrain depthの2〜26mm帯、専用のporous coverageとFilm合成補強で水際へ接続。既存atlasを2回追加で読み、Native／resource／Pass／History追加0・24Pass／4Historyを維持。最終stage-v3／coastsun-v3、3game入力変更・Engine／Live19製品再利用、Inspect1.569秒／Live Compile1.570秒、実1080p共有480／Camera479・通常転送0・全回収。Signal1512nodes／Native32／resource7、Color1023／32／8。GPU中央値24.187ms／Draw28.605ms、native同量・初回Present78.509秒・安定60未達。[実水際拡大](../../../artifacts/ocean-waterline-edge/recording-v3/waterline-focus.gif)。欠けた白い先端帯を確認したが、平たいpatch・泡の厚み／細かい気泡と参照品質は未達。均一線v1／灰色断片v2の原本を保持。次も先端の厚み・気泡陰影と自然分裂を優先する。以下は履歴。


2026-10-11：[砂浜へ進む洗い波と残留泡](../../../plans/ocean-shore-wash-progress.md)／[制作仕様](../../../spec/ocean-shore-wash-v1.md)。同clockの地表に沿う水の前線と実wet出生、同保持泡を砂Materialへ接続し、既存泡atlasを輸送出生座標・平均年齢で読む。[8秒実録画](../../../artifacts/ocean-shore-wash/recording-v5/preview.gif)。stage-v5／coastsun-v5、1080p共有480／Camera479・通常転送0・回収、24Pass／4History・Engine19製品再利用。砂上の泡表示は改善、平たい筋・粗い輪郭と自然分裂／参考品質は未達。GPU23.000ms／Draw27.164ms・安定60未達。前工程の支持拡幅だけでは砂上表示が不十分だったことを記録し、次も薄い岸泡の輪郭と波頭からの連続性を優先する。以下は履歴。


2026-10-11：[白波の細部・内部陰影と岸への着水泡](../../../plans/ocean-whitewater-shore-progress.md)／[制作仕様](../../../spec/ocean-whitewater-shore-v1.md)。明示Continuous＋CoastalParametric＋Virtualでfresh孔・密度と泡の局所cavity照明を調整し、薄wetのImpact源を岸側3m／patch後2.3秒まで広げる。旧モードと24Pass／4History・既存上限を保持。[8秒実録画](../../../artifacts/ocean-whitewater-shore/recording-v4/preview.gif)は凍結v4の実1080p共有480／Camera479・通常画像転送0・回収。公開v5は旧モードliteral復元と短い8Presentを別確認。GPU22.490ms、広い白い面・筋・塊状輪郭と参考品質／安定60は残る。再現は専用進捗の凍結Source・製品を使う。以下は履歴。

2026-10-11：[波頭の不規則な崩れと着水泡](../../../plans/ocean-crest-breakup-progress.md)／[制作仕様](../../../spec/ocean-crest-breakup-v1.md)。同 `-SurfPacket Continuous -GeometryGrid CoastalParametric -GeometryDetail Virtual` で四patchの高さ・lip・fresh支持を順に下げ、遅いImpact出生を既存泡History／flowへ接続する。[8秒実録画](../../../artifacts/ocean-crest-breakup/recording-v2/preview.gif)。最終stage-v3／coastsun-v2、実1080p共有480・通常転送0・回収、24Pass／4History・native同量。不要式を除きGPU26.043→22.412ms、代表4画面RGBA一致。白い面／筋・着水泡の広がり、参考品質・安定60は残る。旧Off／Curved／Breakingを保持し、再現には専用進捗の凍結Sourceと同製品を使う。以下は履歴。

2026-10-11：[波頭断面と泡UVの更新](../../../plans/ocean-crest-roll-progress.md)／[制作仕様](../../../spec/ocean-crest-roll-v1.md)。同じ `-SurfPacket Continuous -GeometryGrid CoastalParametric -GeometryDetail Virtual` でY/Z別のC2肩・内側lipとfresh poreのrest座標を使用する。最大水平.88m／追加高さ.24m、同surface接線・Bounds・前成功Motion、同Sun／Sky照明を保持。[実録画](../../../artifacts/ocean-crest-roll/recording-v1/preview.gif)。1080p共有480／Camera479・通常転送0・回収、24Pass／4History・memory同量。白い壁状の面／筋・自然破断／着水泡・内部遮蔽は残り、参考品質と安定60は未達。旧Off／Curved／Breakingの制作を保持する。以下は履歴。

2026-10-11：[同frame海面へ接続する連続波頭](../../../plans/ocean-continuous-crest-progress.md)／[制作契約](../../../spec/ocean-continuous-crest-v1.md)。明示 `-SurfPacket Continuous -GeometryGrid CoastalParametric -GeometryDetail Virtual` で、固定した97×193 GPU海面の波頭と泡を同packetから制作する。最終stage-v9は1080p／共有480Present・通常画像転送0・正常回収を確認。[実録画](../../../artifacts/ocean-continuous-crest/recording-v9/preview.gif)。24Pass／4Historyを維持。薄い面・縦筋、自然破断・着水泡は残り、参考品質と安定60FPSは未達。ContinuousのGrid細波は具体的に拒否し、旧Off／Curved／Breaking経路を保持する。再現条件は専用進捗へ。以下は履歴。

2026-10-11、10.99後の[局所白波試作](../../../plans/ocean-breaking-crest-progress.md)／[制作契約](../../../spec/ocean-breaking-crest-v1.md)。`-SurfPacket Breaking`をReference／Spectral／Material泡の通常Surface表示で明示すると、同7.5秒packet clockの固定curl32断面と48小片が前傾・落下する。公開Mesh／Instance／Material、roughness.95・Emission0、同Sun／Skyとgeometry Shadowへ接続。新Pass／History／Backendを加えず、既定OffとCurvedは保持。[15秒の実録画](../../../artifacts/ocean-breaking-crest/recording-v7/preview.gif)は最終stage-v7／coastsun-v7、実1080p共有900／Camera899・通常転送0・回収。硬い分節・実波面接触差・自然破断は未達で、参考品質の完成見本ではない。GPU21.074ms／Draw34.469ms・安定60未達。再現は専用進捗の凍結Sourceと製品を使う。以下は履歴。

2026-10-10の海制作10.99：[泡の崩れる輪郭・立体感と砂浜へ残る尾部](../../../plans/ocean-surf-foam-finish-progress.md)／[C#制作契約](../../../spec/ocean-surf-foam-finish-v1.md)。`-SurfPacket Curved`の同qへ6 lobeと最大16cm roller、既存coverage／年齢／物質座標から地表に沿うwet residueを接続。source／表示の支持と絶対History clockを保つ。実1080p共有900・2周期・通常画像転送0・回収、24作者Pass／4History・受理済みEngine／Live19製品再利用。[15秒の実録画](../../../artifacts/ocean-surf-foam-finish/recording-v4/preview.gif)。GPU22.019ms、粗格子の筋・平らな泡片・自然な巻き崩れと安定60は残務。再現は専用進捗の最終stage-v4を使う。以下は履歴。

2026-10-10の海制作10.98：[曲線状の沿岸波一本と同じ泡帯](../../../plans/ocean-surf-packet-progress.md)／[制作契約](../../../spec/ocean-surf-packet-v1.md)。`-SurfPacket Curved`を明示し、同phaseのGeometry・接触・泡源を制作する。Surface／Reference／Spectral／Material・通常表示で使い、CoastSunの低いCameraから海岸・波・青空・Sunを映す。既定Offは従来制作を保持する。再現設定と実録画は専用進捗を参照する。

10.97：[太陽反射と解析bridge](../../../plans/ocean-solar-glint-quality-progress.md)／[公開C#契約](../../../spec/ocean-solar-glint-quality-v1.md)。`-SolarReflection Auto|Legacy|Microfacet`を追加。AutoはReference Surfaceへhalf-angle Fresnel補償を接続し、Bands＋CameraLodでは同8modeの3.2m波を全readerへ共有する。旧Sun／Fixed等のbandを保持。24Pass／4History・Engine19製品再利用、実1080p共有720・通常画像転送0・回収。GPU約18.69ms、遠景白帯は弱まるが近景の白い峰・規則輝点と安定60は残務。[旧新6秒比較](../../../artifacts/ocean-solar-glint-quality/comparison-v3/comparison.gif)／[12秒実録画](../../../artifacts/ocean-solar-glint-quality/summary-v3/preview.gif)。

2026-10-10、10.96：[雲照明のC1再構成とbody帯域](../../../plans/ocean-cloud-reconstruction-progress.md)／[制作契約](../../../spec/ocean-cloud-reconstruction-v1.md)。`-CloudReconstruction Auto|Linear|Smooth`のAutoはCumulusでSmooth、LegacyでLinear。公開Shader／Bufferから同8tap・5Nativeのreaderを制作し、View／Reflection／fallbackへ共有する。Affine再現性と解像度向上はなく、固定16/8の帯は残る。受理済み19製品・24Pass／4Historyを維持、最終stage-v2の1080p共有720／Camera719・通常転送0・回収。可視雲1.536064ms、全GPU17.522976ms／Draw26.5483msで安定60未達。[実比較](../../../artifacts/ocean-cloud-reconstruction/comparison-v2/comparison.gif)は左10.95／右10.96。再現は専用進捗の凍結SourceとProductを使う。次の主制作は太陽反射へ、雲の時間品質・raw異常tap GPU・fallback／他Sun／SDK／他Targetは残務。

10.95：[雲body・輪郭とSun照明](../../../plans/ocean-cloud-edge-quality-progress.md)／[C#制作契約](../../../spec/ocean-cloud-edge-quality-v1.md)。CloudAppearance Auto／Legacy／Cumulus、CloudQuality Balanced16/8／VisibleHigh32/8／High32/16。共通密度と同Sun／Skyを使い、通常16/8の可視雲GPU中央値1.588912ms・全GPU19.227648ms。24Pass／4History・19製品再利用・1080p共有720／通常転送0／回収。雲の横帯・LUT内部陰影・参考品質と60FPSは残務。[実雲比較](../../../artifacts/ocean-cloud-edge-quality/comparison-v2/comparison.gif)／[全景12秒](../../../artifacts/ocean-cloud-edge-quality/summary-v8/preview.gif)。実GPU原本はstage-v8、workspaceはPipeline改行だけ復元した同本文のstage-v9。再現はworkspace run.ps1へstage-v9/sourceと最終run条件を指定する。以下は履歴。

10.94：[白板の層診断と輸送泡の表示密度](../../../plans/ocean-shore-layer-quality-progress.md)／[制作契約](../../../spec/ocean-shore-layer-quality-v1.md)。同clockの公開Color診断を追加し、stored泡の表示をGeometryと共通の年齢付き密度へ合わせた。[12秒の実比較](../../../artifacts/ocean-shore-layer-quality/comparison-v1/comparison.gif)は左10.93／右10.94。通常720共有Present・通常転送0・回収、受理済み19製品・24Pass／4History維持。再現はworkspace run.ps1にSourceDirectory=artifacts/ocean-shore-layer-quality/stage-v4/sourceと専用run条件を指定。`-ShoreLayerDiagnostic Layers`はMotion前の泡／Film／反射表示で、別構成19Pass／2History。自然な破断・Film筋と参考品質は残務。次は空・雲の輪郭と縁照明。以下は履歴。

10.93：[薄い水際の支持・厚み・実Normal](../../../plans/ocean-foam-relief-progress.md)／[制作契約](../../../spec/ocean-shore-foam-relief-v1.md)。同contactと地形による浅水tail・実接線、実水深の表示応答、岸寄りCameraLodと実格子cornerの遠景接続を制作。[18秒の実比較](../../../artifacts/ocean-foam-relief/comparison-v1/comparison.gif)は左10.92／右10.93。最終stage-v2、Shore1080／CoastSun360共有Present・通常画像転送0・回収、Engine／Live19製品再利用・24Pass／4History維持。GPU20.166432ms・安定60未達、白板とFilm筋・自然な崩れは残る。再現はworkspace run.ps1へSourceDirectory=artifacts/ocean-foam-relief/stage-v2/source、ProductDirectory=artifacts/ocean-lod-filter/build/product-live-v2と専用条件を指定する。以下は履歴。

10.92：[泡密度・年齢応答の初回改修](../../../plans/ocean-foam-appearance-progress.md)／[制作契約](../../../spec/ocean-foam-appearance-v1.md)。Referenceの規則網を不規則な密度atlasへ交換し、freshと輸送済み平均年齢の応答、符号付きflow sourceを調整した。[旧→新の実比較](../../../artifacts/ocean-foam-appearance/comparison-v1/comparison.gif)は左10.91／右10.92。全景720・低いShore1080共有Present／通常転送0・回収を確認、Engine／Live19製品・24Pass／4History・native量を維持。GPU約20ms・安定60と参考品質は未達。次は薄い水際の厚み・Normal・崩れる輪郭、その後空・雲。再現はworkspace run.ps1へ`ProductDirectory=artifacts/ocean-lod-filter/build/product-live-v2`、`SourceDirectory=artifacts/ocean-foam-appearance/stage-v2/source`と専用run条件を指定する。

2026-10-10、10.91後の参照画質見直し：[泡・空・雲・太陽反射の制作順](../../../plans/ocean-reference-appearance-plan.md)。指定Xの約5秒の画面と最新の実1080pを再比較し、固定周期の泡網、雲の積分帯と弱い縁照明、白い反射帯を未達として確認した。次の主工程は白波と泡の段階別制作→空・雲の輪郭と照明→太陽反射・広い光学応答→全景の仕上げ。局所FFT2〜4mは反射の制作へ接続し、一般LODの拡張は画質上の必要性から進める。今回は調査と計画更新で、描画実装現在地10.91、製品と実行証拠、24作者Pass／4History等の制限を維持する。以下の過去の「次」は履歴として読む。

2026-10-10の海制作10.91：[局所波面フィルターと格子移動の連続補間](../../../plans/ocean-lod-filter-progress.md)／[公開C#契約](../../../spec/ocean-lod-local-filter-v1.md)。CameraLodの近景3・中景1・遠景0の解析波を、現在の実格子cornerを中心とするC2 windowで接続した。高さと積微分、Normal・集光のsigned残余を共有し、公開SmoothCellで格子配置をC1連続にした。単一97×97矩形・FFT4〜24mを維持し、clipmap topologyのmorphは別工程。233凍結入力のhelper1本を変更し17製品を再利用、Build43.45秒・警告0・error0。CPU19／小GPU18、最終stage-v3・Product-v2の1080p producer／共有360Present・Camera359変更・通常画像転送0・正常回収を確認。24作者Pass／4History世代1・Native32／nodes4096／resources8を維持した。GPU stage中央値18.998432ms／Draw22.4378msはCapture近傍を含み、安定60未達。次は局所FFT2〜4mと遠景Depth／Motionの接続を検討する。泡・Filmの時間品質、参考品質、owned8MiB、初回Cook待ち、SDK／Native／他Targetは残務。失敗原本・製品照合・6秒の実録画は専用進捗へ。以下は各時点の履歴。

2026-10-10の海制作10.90：[Camera追従の三段密度LOD](../../../plans/ocean-lod-progress.md)／[公開C#契約](../../../spec/camera-heightfield-multiresolution-v1.md)。単一97×97矩形のセル幅を近.333×.292m／中.667×.583m／遠1.333×1.167mへ配分し、共有頂点・同world三角読取と前成功Motionを接続した。64×56m・HeightOnlyを保つ明示CameraLodで、独立ring stitchではない。FFT4m cutoffとVirtual細波を選び、泡clockによる誤高さ加算を修正した。233凍結Sourceのhelper1変更・232再利用、17製品再利用、Build24.37秒／警告0／error0。CPU15／小GPU17、旧null IR／生成Source一致、最終stage-v3／live-v4の1080p producer・共有720Present／Camera719変更・通常転送0・正常回収を確認。24Pass／4History世代1・Native32／nodes4096／resources8維持。GPU stage中央値18.795984ms／Draw22.41445msはCapture近傍を含み安定60未達。次は局所波面filter・近景heightとsigned残余の復活、snap morph、その後広域choppyと遠景Depth／Motion。参考品質／owned8MiB／SDK・Native・他Targetは残務。描画後のInspect metadataだけstage-v5へCPU修正し、描画Sourceと実runは固定。失敗原本と実録画は専用進捗へ。以下は各時点の履歴。

2026-10-10の海制作10.89：[泡尾部・水膜とCamera追従格子](../../../plans/ocean-followthrough-progress.md)。公開Coast reliefで輸送済み泡を最大3.5cm持上げ、固定周期の曲がった細部・共通Film・既存Air内の8小型Sprayを制作した。B4は明示HeightOnly矩形、前成功world対応Motion・新strip無効化・world座標の集光まで接続。受理済み231Source＋2新helper、17製品再利用、最終24game入力／16C#。限定Relief30（CPU18含む）／Lattice CPU26・GPU12、同stage-v6の固定1080p共有1800／Camera格子480Present・通常画像転送0・回収を確認し、24Pass／4Historyと既存上限を維持した。固定GPU中央値19.08096ms／Draw22.96465ms、安定60未達。初回の直線network品質を未受理とし曲率・縮小を追加。次はB4の多段格子・stitch／morph・遠景Depth／Motion。泡の自然さ・Film三角筋・小型Spray時間品質／参考品質／owned8MiB／SDK・Native・他Targetは残る。原本・実録画は専用進捗へ。以下は各時点の履歴。

2026-10-10、10.87で[波頭透過光・水散乱・白波形状](../../../plans/ocean-water-lighting-progress.md)を追加。公開ScatteringRadiance／TransmissionRadianceから同Sun／Sky／Shadowと明示厚さを組み立てる。`-WaterLighting Auto|Legacy|SunSky`のAutoはReference SurfaceでSunSky、明示SunSkyのUnderwaterは拒否する。Reference Spectralの白波Geometryは最大8cm、水深8cm以下のFilmへは加えない。`-View CoastSun -LightingPreset CoastalDay -ReferenceView Scene`で海岸・海・青空・太陽を同時に映す。[公開API](../../../spec/ocean-water-lighting-v1.md)／[実録画5fps](../../../artifacts/ocean-water-lighting/recording-summary-v6/preview.gif)。専用`artifacts/ocean-water-lighting/build/product-live-v1`と凍結`stage-v6/source`、進捗内のrun条件を使う。最終1080p共有360・通常転送0・回収を確認したが、Film境界の筋と白波volume、安定60は残務。

2026-10-10、10.86で[方向付き波頭と泡の照明](../../../plans/ocean-crest-lighting-progress.md)を追加。Reference＋Spectralは沖側.75mの同clock FFTも読み、高さ・勾配・rateを共有する。`-FoamLighting Auto|Legacy|SunSky`は公開`FoamRadiance`から同Sun／Sky／geometry Shadowを泡へ接続し、Legacyで固定色へ戻せる。新APIには専用の受理済みProduct-live-v1が必要で、再現設定は進捗のrun条件を使う。[APIと最小例](../../../spec/ocean-crest-lighting-v1.md)／[低いShore視点の実録画](../../../artifacts/ocean-crest-lighting/recording-summary-v2/preview.gif)。広いRunupの位置は保持した。水平前傾／overturning、波頭透過光、参照品質・安定60の完成とは区別する。

2026-10-10、10.85で[水平線・沿岸波頭・波頭泡](../../../plans/ocean-reference-production-progress.md)を制作した。`-CoastalQuality Reference`はSurfaceの既定で、遠景海と岬、滑らかな非対称crest、局所泡源と細部を選ぶ。`Legacy`で従来recipeへ戻せる。Underwaterは既存構成を使う。最終確認の明示設定と[実録画](../../../artifacts/ocean-reference-production/recording-summary-v10/preview.gif)は専用進捗へ保存した。遠景はclear背景の近似で、一般Depth／Motion／広域LODではない。[制作契約とInspect項目](../../../spec/ocean-reference-production-v1.md)を参照する。

2026-10-10、10.84で[泡の伸長・分裂とmaterial footprint](../../../plans/foam-material-deformation-progress.md)を追加。`-FoamDeformation Auto`はMaterial泡で`Gradient`を選び、`Mean`で10.83のdetailへ戻せる。現在Fieldの物質座標mapから局所微分と信頼度を読み、伸長と年齢で穴を広げ、最大map特異値で細部Mipを選ぶ。蓄積量とHistoryは変えない。明示GradientをLegacy transportへ指定した場合は拒否する。[公開APIと最小例](../../../spec/foam-material-deformation-v1.md)。広いCameraと青空を維持する。

2026-10-10、10.83で[泡年齢・物質座標](../../../plans/foam-material-transport-progress.md)を追加。`-FoamTransport Auto`はSurface＋SpectralでMaterialを選ぶ。`Material`は同じdonorからcoverage／平均年齢／出生地点を運び、細部を過去の流れに合わせる。`Legacy`で現在flow／周期timeの旧方式を選べる。明示Materialを非対応構成へ指定した場合は拒否する。[公開C#／最小例](../../../spec/foam-material-transport-v1.md)。初回はClear領域、strain／自然な伸長・分裂／物質座標の勾配filterは次工程。

2026-10-09、[同clockの時間微分・沿岸result](../../../plans/ocean-surface-temporal-progress.md)を追加。`run.ps1 -SurfaceTimeModel Auto`はSurface＋Rendered集光で`Spectral`を選び、`-SurfaceTimeModel Proxy`で旧方式を比較できる。明示SpectralはUnderwater／Legacy集光を具体的に拒否する。FFT/event atlasの同時刻rateを岸・runup・film・泡のcontact/flowへ渡すが、水粒子の物理速度ではない。近景Gridのrateも同式で構成し、24Pass/4History・既存上限を維持する。[公開APIと最小例](../../../spec/ocean-surface-temporal-v1.md)。確認製品は専用進捗の凍結Product/Sourceを使う。

2026-10-09、通常Sceneの既定を青い昼空の`ClearDay`へ調整した。太陽高度55°と澄んだ物理大気に、明示的な昼空の色調整を加え、表示と反射・IBLへ同じHDR Cubeを使う。[実画面](../../../artifacts/ocean-clear-day/coast-preview-v3/consumer/aureole-120.png)／[実装・確認](../../../plans/ocean-geometry-detail-progress.md#2026-10-09の青い昼空への調整)。`-LightingPreset GoldenHour`で従来Scene、`-ReferenceView Clearwater`は比較用の従来設定を保つ。

`-View Runup -ReferenceView Scene`は高さ6m・俯角約16°から海岸を斜めに見下ろす構図。前の配置から6.5m後ろへ引き、FOV54.43°を維持して岩・桟橋・海岸を広く映す。[実画面](../../../artifacts/foam-material-transport/scene-v3/consumer/aureole-120.png)。青空と海を同時に映す。現在は固定水面の外周も見えるため広域LODは後続。`-CameraMotion Static`でカメラだけを固定できる。Clearwaterは既存の比較用カメラを優先する。Inspectの`cameraPitchDegrees`は下向きを正とする俯角。

10.81では近景Geometryの高さと残余Normalを分離した。[実装・確認](../../../plans/ocean-geometry-detail-progress.md)／[C#の制作契約](../../../spec/ocean-geometry-detail-v1.md)。現97格子が解像する1.85m波だけをFilm後のGeometryへ移し、Normal・集光はsigned残余を評価する。GridのTemporalも既存同画素Normal／Footprintを共有する。`-GeometryDetail Virtual`で従来の仮想細波を比較できる。

10.80の中間波長・細波では`FineWaveQuality Bands`を追加した。[実装と確認](../../../plans/ocean-wave-bands-progress.md)／[帯域・filter・時間の契約](../../../spec/ocean-wave-bands-v1.md)。同じ8slotと勾配powerを保ち、1.85m〜6.5cmをNormal・反射・集光へ共有する。この時点ではGeometryの細波heightを変更していない。

`eng/engine.ps1 render showcase --inspect-source --live-source assets/showcase/tidal-cove/live-shallows.json --output artifacts/<新しい名前>.json`で帯域・filter・時間の数値を取得できる。GPUを使わず係数・微分・分散の契約を調べる専用入口は`check-wave-bands.json`、Geometry分離・岸product rule・相関分散は`check-geometry-detail.json`（Bands指定）。どちらも16 C# Source上限内で、通常wrapperを専用CPU moduleへ置換する。環境変数`TIDAL_FINE_WAVE_QUALITY`でBands／Coherent／Legacyを明示選択できる。

10.79では[B1の共通海面・集光参照](../../../plans/ocean-surface-consistency-progress.md)を追加した。`CausticSurfaceRecipe.cs`の新経路は公開頂点samplerと型付きC#演算を使い、現在描く三角形のPosition／補間NormalへCoarse／Near集光を接続する。[公開APIと近似範囲](../../../spec/ocean-surface-consistency-v1.md)。

現在の起動設定は次のとおり。`run.ps1`のwrapper既定と、環境変数を指定せず直接Sceneを制作するときの既定を区別する。設定変更は新Sceneの完全候補Compile／検査／交換で反映する。結果・性能・映像は各進捗に記録し、以下の過去の数値へ合算しない。

| 起動引数 | wrapper既定 | 選択と範囲 |
| --- | --- | --- |
| `-FoamTransport`／`-FoamDeformation` | `Auto`／`Auto` | Surface＋SpectralはMaterial transport、そのdetailはGradientを選ぶ。`Mean`は10.83の年齢・出生座標方式、`Legacy` transportは旧周期flow方式。Gradientは現在4tapの商微分・支持confidenceから穴とMipを選び、蓄積量やHistoryを変更しない。明示非対応構成は拒否。受理済みProduct／Source・実画像は[10.84進捗](../../../plans/foam-material-deformation-progress.md)。 |
| `-CausticSurface` | `Rendered` | 同frameの生成頂点を参照し、choppy・岸・runup・film・eventを集光へ共有する。仮想細波は変形後world点でfilterする。`Legacy`は旧独立FFT-height patch。Scene直接制作時もRenderedが既定。追加Buffer／Pass／Historyなし。 |
| `-GeometryGrid` | `Fixed` | `CameraHeightfield`は一様HeightOnly格子、`CameraLod`は同extent・近／中／遠の三段密度格子。両Camera構成はReference Surface＋Spectralを要求。CameraLodのFFTは全域4m cutoff、局所解析波は近3／中1／遠0。 |
| `-GeometryDetail` | `Auto` | Surface＋Bands＋Renderedで`Grid`、残りは`Virtual`。CameraLodでは近3／中1／遠0の局所filterと岸fade、従来の一様格子では1.85mの1波をGeometryへ移し、同成分をNormal・集光から符号付きで引く。明示Gridは不足条件を拒否。選択は完全候補で変更する。 |
| `-GeometryTracking` | `Auto` | CameraLodは`SmoothCell`、他は`Snapped`。SmoothCellは最小cell境界をC1連続に補間する。明示Snappedで旧整数配置を比較できる。Fixed＋SmoothCellは拒否。 |
| `-FineWaveQuality` | `Bands` | 8本の固定phase、1.85m〜6.5cmの帯域、同風方向の広がり、宣言した1/60秒の露光、footprintと除去分散の反射roughness補正。集光は1.25のNyquist余裕。`Coherent`は10.79、`Legacy`はさらに前の細波を比較する。Scene直接制作時もBandsが既定。 |
| `-LensMode`／`-LensQuality` | `Psf`／`Low` | 全HDR輝点に有限PSFを適用。Low25／Balanced49／High57 taps。`-LensMode Legacy`は旧Bloom／太陽周辺応答。Sceneを直接制作する環境未指定の既定はLegacy、Psf選択時のquality未指定はBalanced。 |
| `-RefractionHeight` | `Exact` | exact三角地形＋既存stone-height lookupを使用。`Baked`は128²の近似高さを屈折fallbackだけに使う。固定比較のWaterColor約21.7%減／全GPU約2%減でも石edgeの列挙点高さ差最大約6.1cmがあるため、標準はExactを保つ。 |
| `-ReferenceView` | `Scene` | `Clearwater`は既存地形上でSun31°／azimuth6°、Eye1.55m、pitch-.72rad、縦FOV64°、中心mean Ground depth1.6mへ構図を合わせる。素材・主波・露光・完全光学の再現ではない。 |
| `-LightingPreset` | `ClearDay` | 通常Sceneは太陽高度55°・少ないMie散乱の昼空。物理大気の上半球へ明示的な青の色調70%・radiance gain1.35を施し、表示・海面反射・IBL・雲ambient・水底環境光へ同じHDR Cubeを使う。白い直射Sunと空気の輸送は物理大気を使い、純物理の散乱結果と色調整を区別する。`GoldenHour`は従来のSunと大気（Shallowsは従来の高いSun）。`ReferenceView Clearwater`は比較用Sun31°と従来の未調整大気を優先する。解決結果をInspectとrun条件へ記録。直接Scene制作時もClearDayが既定。 |
| `-CameraMotion` | `Moving` | `Static`はCameraだけを固定し、波／event／泡／causticのclockは継続する。 |
| `-OpticalReuse`／`-GridCoordinateReuse` | `Legacy`／`Legacy` | `Shared`でそれぞれの再利用候補を明示する。今回の比較で高速化を確認できていないため既定へ採用しない。 |
| `-CausticQuality` | Shallows通常表示は`Sharp`、他は`Legacy` | 非負・mass保存の二次Filter、36.08mm幅と解像できる源帯域を選ぶ。12.5cm格子で細い集光線を再現したとはしない。 |
| `-RefractionBoundary` | Shallows通常表示は`SurfaceMatched`、他は`Legacy` | 同水底の広域fieldとscreen donorを照合する。上面fieldで側面を判定できない5岩の近傍は既存strict donor検査を使う。`DonorOnly`／`WorldOnly`で切り分け可能。 |
| `-FoamSubmersion` | `Auto` | 閉泡ありで`Raster`、なしで`Legacy`。新接続は`SurfaceMatched`のみで、同frameの背景Depth／exact ObjectIdへ既存光路とFilm coverageを接続する。露出した泡はopaque表示を保つ。明示Rasterで閉泡なしは拒否。Camera水没／裏側・隠れたfirst-hitは後続。 |
| `-WaterTemporal` | Shallows通常表示は`FineWave`、他は`Legacy` | 既存Historyへ細波Normalを保存し、変化時に過去色を弱める。Depth／ID／Motion・4Historyを維持する。 |
| `-CausticNativeOutlining` | `FunctionCalls` | 広域fieldを使うmappingだけ、選択した3純式Nativeの呼出しを保持する。`Legacy`は従来inlineで、現rich構成はSPIR-V1MiB超過となりうる。 |

Shallowsの新既定はSurface／通常表示で、明示した選択はそのまま使う。診断・Underwater・他Viewの既定、直接Scene制作で環境未指定の旧既定は保つ。解決後の設定は`run-conditions.json`へ保存する。

```powershell
# 新構成の浅瀬。波とCameraを動かす。
pwsh -File assets/showcase/tidal-cove/run.ps1 -View Shallows -ReferenceView Clearwater -Frames 120 -AnimationStep 0.016666667
# 同じ制作で旧3設定を明示選択する。
pwsh -File assets/showcase/tidal-cove/run.ps1 -View Shallows -ReferenceView Clearwater -CausticQuality Legacy -RefractionBoundary Legacy -WaterTemporal Legacy -Frames 120 -AnimationStep 0.016666667
```

[10.77の結果・容量・Source／Product](../../../plans/ocean-quality-stability-progress.md)に限定397確認と同条件固定GPU pairを記録した。全GPU20.081→19.997msはほぼ維持、WaterColorは1.391→1.620msへ増えた。[実GPU比較GIF](../../../artifacts/ocean-quality-stability/temporal-comparison/moving-temporal-comparison.gif)は左従来Temporal／右FineWave、他の制作設定は共通。60samples/sのシミュレーションを毎frame Captureし、偶数frameを平均30fpsで再生する。実機60FPS／一般flicker解消の証拠とはしない。細い集光、一般first-hitと動的fallback、完全owned保存の容量、長期60は残務。

時間品質の比較は`-FixedTime`を指定せず、`-AnimationStep 0.016666667`で波を進める。`-FixedTime`はAnimationStepより優先してclockも固定するので、Camera Staticとの区別が必要。

```powershell
pwsh -File assets/showcase/tidal-cove/run.ps1 -View Shallows -ReferenceView Clearwater -CameraMotion Static -Frames 180 -AnimationStep 0.016666667
pwsh -File assets/showcase/tidal-cove/run.ps1 -View Shallows -ReferenceView Clearwater -CameraMotion Static -FineWaveQuality Legacy -LensMode Legacy -Frames 180 -AnimationStep 0.016666667
```

[細波の時間品質契約](../../../spec/fine-wave-time-quality-v1.md)は同じheight／gradient／Hessianとclockを使う有限制作preset。実frame intervalのshutter、未解像な全細波のGeometry／Motion、時間品質の認証とは区別する。[公開Lens PSF](../../../spec/lens-psf-v1.md)の`LensPsfKernel.FromPupil`はCPUの有限polygon pupil Fraunhofer DFTからkernelを作り、`LensPsfAuthoring.Build/Convolve`が画像を直接畳み込む。Lowの支持域は各軸±3pixelで、各水面輝点にも応答するが、Clearwaterの広いPSF／scratch／dustや画像全体のFFT畳込みは実装していない。[Exact／Baked屈折契約](../../../spec/seabed-refraction-boundary-v1.md)は近似範囲・domain境界・所有・失敗旧版保持を明示する。

以下は各時点の実装・検証履歴として読む。

2026-10-09、10.76：[細波・PSF・同条件比較の結果](../../../plans/ocean-time-glare-progress.md)。[実GPU比較GIF](../../../artifacts/ocean-time-glare/video-comparison.gif)は左Legacy／右Coherent＋PSF Low、上Static Camera／下Moving Camera。各240Frame・1/60 clock・CaptureEvery4、Sun31°／azimuth6°と平均中心Ground水深1.6mを共通にした。細いcaustic焦線、広いimage FFT Glare、一般flicker／ghosting品質は残る。限定400確認・全回収と製品の追跡を保存し、完全owned8MiBと安定60の残務を維持する。

2026-10-09、10.75（代表GPU・固定／移動共有表示確認済み）。[前方投影caustics→屈折境界→水底素材](../../../plans/forward-caustics-seabed-progress.md)を接続した。公開`GridSplatAuthoring`／`WaterForwardCausticsAuthoring`で同clock／波面／Sunから有限receiver heightfieldへ投影し、128²のscalar密度を加算する。N64の`ButterflyStagesPerPass=3`でSpectrum＋2row＋2columnの5Computeにし、空く2Passをmapping／densityに使う。旧default0の入口とseedは維持する。

`RefractionRecipe.cs`は`TidalCoveScene.SeabedStones`の53石の同実mesh／Worldと`AppearanceAssets.SampleGroundAlbedo`から静的上面／放射lookupをBakeし、画面外の同Snell ray終点へ4回の高さ補正・domain fadeで接続する。Data atlasは共通terrain97²のexact float bytesも持ち、公開BindAtlasからGeometry／Coast／光学で共有する。BindAtlasの独立28確認はpassed。初回Graph97個の拒否から現96個へ収め、通常の画像転送、別producer、追加Historyを増やさず、既存Water Colorの8 resourceとSceneのGraph予算を維持する。公開donor confidenceは同Snell終点をCameraへ投影し、画面端で既存confidenceを連続して減らす。石は7つのgravel pocketへ集め、埋まりとサイズを変え、64²素材の2尺度・world UV warp・粗さを調整した。

基盤の小GPU・FFT／Atlas対照・confidence helperのfocused計359確認、旧default nullのJSON・Source一致と、最終全7Target Catalog32,366bytesはpassed。v5下端境界をconfidenceで改善したv6 Shallows固定120と、Beach固定6秒のflat.75m中心化候補120を限定確認した。旧flat1mのBeach caustic包絡失敗は原本を保持し、productionへflat.75mを反映した。中心化は全時刻の残差包絡proofではなく、既存各軸1m guardを保持する。最終Shallows固定120とBeach120／Camera119変更・4History保持、通常画像転送0・全回収を確認。同Productの固定比較ではGPU中央値19.024→20.021ms、追加native約.80MiB。移動の全境界／色差・一般動画品質は未確定。現caustic sourceは減衰前FFTを参照し、描画水面のchoppy変位／岸taper／runupを含む完全な一致は後続。[前方投影](../../../spec/forward-grid-caustics-v1.md)はfinite scalar point tent、[屈折lookup](../../../spec/seabed-refraction-boundary-v1.md)は約4cmの静的上面・量子化された放射であり、一般ray tracing／動的画面外集光／全PBR照明の一致ではない。[素材contact](../../../spec/shallow-seabed-materials-v1.md)も美術的応答として扱う。Clearwaterの動画品質、GlareのFFT PSF、安定60、完全owned8MiB、NativeAOT／SDK／他Targetは未完了。以下は各時点の履歴として読む。

2026-10-09、10.72。[GPU費用削減と確認条件](../../../plans/gpu-conditional-performance-progress.md)。公開`When`で水面可視・反射rayの雲Box交差・密度supportに応じて計算を省き、有限literalの重複検査と細波の重複exp／sinを減らす。小Signalはinline、High32 Cloudはoutlinedを維持。同Productの固定1080p GPU中央値23.378→20.531ms、VRAM・解像度・step・24Pass／4Historyを維持し、移動CameraとHighの共有表示を確認した。60FPSと完全Saveは残務。

2026-10-09、10.71。[水面Shading共有・容量の結果](../../../plans/water-shading-sharing-progress.md)。通常の海上は公開`BuildAuthoredShared`で8細波をSignalから反射／Colorへ共有する。追加Render-size fieldは1080p31.64MiB、24Pass／4Historyを維持し、短期GPU約2.7%減。TimeはSignalの1 Clockへ更新する。`GeometricFacing`は実幾何Normalを読む旧recipeを明示選択する。`-ReflectionEncoding CompactJson`は全情報保持の別Cook recipeで保存容量を減らすが、完全Saveはなお8MiB上限を1.11MiB超える。動きの確認では`-FixedTime`を指定せず`-AnimationStep`を使う。

2026-10-09、10.70の浅瀬制作。[結果・確認条件と残務](../../../plans/shallow-water-appearance-progress.md)。`Shallows`は石53個と砂棚／砂紋、共通8本の解析細波に連動する反射・屈折・局所causticsを近景で見る。主FFTはRMS `.065`、同SourceのSunは約29°。水底Materialの集光もCoastの同frame clockとSun Shadowを使う。細波は公開Shaderで評価するvirtual shading surfaceで、6cmの実Geometry分割や保存的ray gridではない。

```powershell
pwsh -File assets/showcase/tidal-cove/run.ps1 -View Shallows
```

海上の通常表示は`GlareRecipe.cs`の公開HDR Color PassでTargetのoptional Bloomを明示置換し、24Pass／4Historyを維持する。太陽halo／streakは同Viewの投影・遮蔽Depthと既存Cloud透過を使い、Behind／画面外／Cloud donor不一致ではhaloを出さない。診断は既定Target、Underwaterは従来の構成を保つ。`Module.cs`のSource inspectionで`seabedStoneCount`／`fineWaveCount`／`fineWaveMaximumHeight`／`causticUsesCoastClock`／`lensReplacesTargetBloom`と制作契約を取得できる。GlareはFFT diffractionの完成とは区別する。完全owned保存は8MiB展開容量で未完了、通常制作／実行の確認結果と分ける。

2026-10-09、10.68の公開API・代表経路確認済み。雲の画質は改善途中。[体積雲の制作・進捗](../../../plans/cloud-volume-appearance-progress.md) / [公開C#・積分と環境光契約](../../../spec/cloud-volume-appearance-v1.md)。元から有限world volumeの3D密度を描いており、厚さ40mのBox、9つの丸いpuff、3段階value noiseと侵食した輪郭で厚みを作る。既定`Balanced`は可視ray16step／反射ray8step、明示`High`は32／16。どちらも同じ密度の16×16×32照明LUT／Sun16と、同Sky cube由来の明示ambientを使う。専用Cloud Historyは増やさない。

制作は`AtmosphereAppearance.cs`のdensity factoryと`Pipeline.cs`の公開`VolumetricCloudShader.Integrate`／低解像度authoringから行う。view積分は8／16／32、`ambientRadiance` callback／factoryはworld位置から数値RGB／Noneを返し、同じopacity・透過率を通して積分する。値は`Module.cs`のSource inspectionにある`cloudLayerHeight`／`cloudViewSteps`／`cloudReflectionSteps`／`cloudAmbientRadianceR/G/B`で確認できる。ambientは遮蔽なしのisotropic Sky近似で、多重散乱の完成とは区別する。

32step候補のcompiler終了・容量超過へ対処し、検査・divide・raw読取りの呼出し化でcompiler-onlyのSPIR-Vは1,081,936→752,388bytes、既存1MiB内へ減った。ただし同Engineでの旧Scene→High全GPU中央値は18.484448→37.576960ms。密度や照明も変わる構成全体の比較であり、呼出しだけの費用とはしない。既定をBalancedへ戻し、ambient付き8／16は通常のinline生成、32はIR23、High反射は明示呼出し化を使う。

Balanced／Highは実画面に成功したが、16stepの帯、32stepにも残る帯と滑らかすぎる輪郭は未解決。最終Balancedは180frame／Camera179変更・通常転送0と正常回収を確認。全GPU中央値18.424msは旧Scene18.493msとほぼ同じ。32対応を画質完成や安定60としない。失敗原本と確認範囲は専用進捗へ記録する。[旧／Highの実画像比較](../../../artifacts/cloud-volume-quality/comparison-clouds.png)と[Balancedの実GPU動画](../../../artifacts/cloud-volume-quality/clouds-balanced.gif)を参照する。

```powershell
pwsh -File assets/showcase/tidal-cove/run.ps1 -CloudQuality Balanced
pwsh -File assets/showcase/tidal-cove/run.ps1 -CloudQuality High
```

`-CloudQuality`は`TIDAL_CLOUD_QUALITY`で公開C#のSceneへ渡し、Source inspectionのstep数は実際の選択を返す。型付きbounded Compute loop／early exit、Blue-noise jitter／reprojection、内部ambient遮蔽・多重散乱は次の一般API・品質課題。Cloud Temporalは予算を明示し、既存4Historyを暗黙に削除しない。

海上の空気は`AirRecipe.cs`で、同Viewの最前面DepthからRGB大気輸送と低い沿岸mistを一つのHDR Color Passへ構成する。`-AirMode Off`は従来の空気なし、`Physical`は同Sky Sourceの短距離大気だけ、既定`Coastal`は明示の湿気層を加える。普通の澄んだ大気を濃く偽装せず、海面の追加mediumとして設定を区別する。太陽方向・照度・Sky由来ambientを共有する。霞の係数は`MarineExtinction`、厚みは`MarineScaleHeight`／`MarineTopStart`／`MarineTopEnd`から変更でき、Source inspectionで値を取得する。水中・影／光学の診断はこの海上Air Passを通さない。

```powershell
pwsh -File assets/showcase/tidal-cove/run.ps1 -AirMode Coastal
pwsh -File assets/showcase/tidal-cove/run.ps1 -AirMode Physical
pwsh -File assets/showcase/tidal-cove/run.ps1 -AirMode Off
pwsh -File assets/showcase/tidal-cove/run.ps1 -ShadowFilter Interpolated
pwsh -File assets/showcase/tidal-cove/run.ps1 -ShadowFilter Nearest -ShadowDiagnostic -View Runup
```

単一散乱・各8step・有限距離の制作近似。上向きの薄い層や、Camera→水面からさらに反射／屈折先へ進む光路、雲と完全同時のmedium積分は別の品質工程。

10.63は[水際・泡の時間品質とQ4光学](../../../plans/water-time-and-optics-progress.md) / [公開C#契約](../../../spec/water-time-and-optics-v1.md)。`WaterFilmAuthoring`で水膜Geometryとcoverageを連続化し、既存Temporalへ`TemporalAppearanceAuthoring`の色差confidenceを渡す。同Viewの水を除外したLayerから`WaterSceneReflectionAuthoring`のSSRを作り、Sky／雲fallbackへ混合。同じshading Normalの屈折方向をfallback光路へ渡し、砂Materialは既存FFT・地形・同Sun Shadowから`WaterCausticsAuthoring`の局所集光を読む。23Pass／4History、32 Native上限を維持。実GPUの[20秒映像](../../../artifacts/water-time-and-optics/optics-video-v4/preview.gif)。水際の固定格子、泡粒子対応、物理的な光束輸送・参照品質は後続。

10.62は[Q3の泡の伸長・分裂・細部](../../../plans/foam-detail-q3-progress.md) / [公開C#契約](../../../spec/foam-detail-v1.md)。`WaterCoastOptions.ExportFlowField`の現在flowを、owned cellular／bubble Data Textureと`WaterFoamDetailAuthoring`へ接続する。二位相移流・流れ方向のstretch、coverage低下による穴の拡大、明示footprint／Mipで近景細部と遠方平均を構成。水Colorへの明示clear背景合成で23Pass／4Historyにする。`-View Runup`で近景の泡を確認できる。実breaking／spray・水際の格子の角・参照品質は後続。

10.61は[色境界とQ2の初回接続](../../../plans/coastal-runup-progress.md) / [制作契約](../../../spec/coastal-runup-v1.md)。signed三角地形を水面／Coastで共有し、遡上・水膜・引き波・接触flowから泡と湿りを更新する。光学fallbackは海底が欠ける箇所のSky透過を明示した地面の輝度・光路近似へ置き換える。`-View Runup`で浜の出入りを近景確認でき、`-WaterDiagnostic FallbackValidity`などで光学を切り分けられる。24Pass／4Historyを維持。格子の水際・薄膜、細泡／砕波、参照映像の品質は後続。

10.60は[Q0・Q1の初回制作](../../../plans/ocean-reference-quality-foundation-progress.md)。RMS.18mの主波、mip付き素材／岩形状、共通densityの雲と代表Cameraを接続した。色境界や岸の運動などの品質残務を維持する。

標準C#のScene／Material／Shader／Pass／Resource／Historyを使うゲーム側の制作例。エンジン内部に海専用の描画分岐を追加しない。

参照動画の品質には未達。機能の有無だけで画質完成とせず、[参照品質ロードマップ](../../../plans/ocean-reference-quality-roadmap.md)の主波・沿岸運動・泡・光学・素材／景観・連続水中視点の制作と動画評価を進める。現在の設定の`MaximumAmplitude`は実際の波高ではなく安全包絡の上限である。

```powershell
pwsh -File assets/showcase/tidal-cove/run.ps1
pwsh -File assets/showcase/tidal-cove/run.ps1 -View Shore
pwsh -File assets/showcase/tidal-cove/run.ps1 -View Offshore
pwsh -File assets/showcase/tidal-cove/run.ps1 -View Runup
pwsh -File assets/showcase/tidal-cove/run.ps1 -Mode Underwater
```

Spaceで停止／再開、Cで1920×1080の明示Capture、Escで終了。C#ファイルを保存すると完全候補をCompile／検査して交換する。失敗した候補は旧Sceneを保持する。通常表示は別processのGPU共有画像を使う。ウィンドウは1440×810へ縮小表示し、Captureとproducerの描画は1920×1080。

`Scene.cs`で地形・岩・桟橋・Camera・同SourceのSky／Sunを定義し、`Pipeline.cs`でFFT、深度による波減衰、有限wake、world泡、屈折・水深の色、反射、旧頂点Motion、packed Surface／HDR Temporalを接続する。`Module.cs`が公開Live契約を実装する。

10.58はFFT64、Sky／Specular16、Diffuse8、疎密と消散のある岸泡、8方向の細波法線と太陽のきらめき、confidence付き屈折を使う。細波は反射・屈折・Fresnelで同じ関数と時刻を共用する。雲は同じ密度から作る再利用照明LUT、半解像度16stepの可視輸送、反射の8step評価。太陽の2048 Shadowを岩／桟橋等へ接続する。[公開水面制作の契約](../../../spec/water-surface-appearance-v1.md)を参照する。

10.59の海上構成は、泡と湿りを128×128の同じworld field／Historyへ保存する。`BuildCoast`の接触源から濡れを保持・乾燥し、公開Compute→Material bindingで砂の色とRoughnessを両Layerの描画前に変える。24Pass／4Historyを維持する。接触源は現在の波と解析地形の近似で、十分な遡上／引き波は後続。水中構成は従来の材質を使う。[制作契約](../../../spec/material-fields-and-coast-v1.md)と[確認結果・性能の優先順](../../../plans/material-fields-and-coast-progress.md)を参照する。

波／泡／interactionの時刻は`IRenderLiveParameters`から宣言済みPassへ更新する。IR・sample資源・HistoryClockUniform宣言を変更するには完全候補が必要。フレームごとにCookせず、SceneBuilderを保持してObjectのMotionIdentityを維持する。

海上と水中は同じSceneの別制作構成。水中はwaterを除外した同ViewのColor／Depthと平均水面のRGB輸送を使う。海上の砂Materialへ局所causticsを追加したが、変形水面の出口、TIR、水中光路の完全集光、breaking、透明spray、広域clipmapは後続。Cloud独自のTemporal Historyは追加せず、既存4History上限を維持する。

短い計測は次の入口を使う。Profileのログはこの出力directoryにだけ保存し、通常の起動ではProfilerを無効にする。

```powershell
pwsh -File assets/showcase/tidal-cove/run.ps1 -Profile -Frames 180 -AnimationStep 0.016666667
```

`live.json`に候補・Pass・History・Camera・host時間・回収、`consumer/aureole-*.png`に明示Capture、Profile時の`profiles/`にGPU時間を保存する。時間計測からCaptureフレームと初期warmupを外す。Present replyはhostが応答を読んだ時刻であり、物理scanoutや長期60FPSの保証ではない。

`-CaptureEvery 3 -Frames 180 -AnimationStep 0.016666667` は3frameごとの診断画像を出力し、波とCameraの短い映像比較に使う。既定は連続Captureなし。録画の画像転送・PNG保存を通常表示の費用と分ける。

owned宣言の保存は `-SavePipeline` の明示要求時だけ行う。保存extentは256×144で、1920×1080表示とは分ける。512KiBの旧上限を維持するため、高品質の雲等を含むScene全体はDPVへ収まらず保存要求を拒否する。受理済み構成のsourceとCook cacheからのLive起動は可能。大きなShader／Assetを所有するbundleへの保存・compiler-free復元は後続の制作基盤課題であり、保存用に通常Sceneの画質を固定しない。

開発時に既存Buildを明示使用する場合だけ`-ProductDirectory`と対応する`-ShaderDirectory`を指定する。既定起動は現在のworkspaceのエンジンを必要時Buildする。現状・結果は[統合Scene進捗](../../../plans/tidal-cove-progress.md)を参照する。

固定Sourceの比較には`-SourceDirectory <directory>`で、同じC# Sourceとview manifestを持つsnapshotを明示選択できる。条件は`run-conditions.json`、実際のSource hash・表示・回収は`live.json`へ記録する。

CPUだけの波診断は `pwsh -File assets/showcase/tidal-cove/inspect-waves.ps1 -ProductDirectory <current-product> -View Beach -OutputPath <new.json>`。同じ公開Sourceを.NET製品のCompilerで生成し、Compose／Cook／GPUなしでensemble RMS・安全包絡・単位・Source hashを取得する。PowerShell内のRoslynは使わない。未減衰RMS／4σ目安と沿岸の実測波高を区別する。

10.77の[集光・屈折境界・細波Temporal](../../../plans/ocean-quality-stability-progress.md)は `-CausticQuality Legacy|Sharp`、`-RefractionBoundary Legacy|SurfaceMatched|DonorOnly|WorldOnly`、`-WaterTemporal Legacy|FineWave`から明示選択する。Sharpは有限再構成の品質候補で、12.5cm格子未解像の波の再現や一次moment保存を保証しない。SurfaceMatchedは同Snell参照点へdonorを照合する。FineWaveは既存2Shaderに同clockの細波guideを宣言し、法線変化で履歴の重みを下げる。構造変更は完全候補のReloadとして交換する。

集光の生データが必要なときだけ `-CaptureTensors user-buffer-tidal-caustics-map,user-buffer-tidal-caustics-density` を指定する。最後のPresent queue drain後にretained fieldをf32 little endianへ取得し、`live.json.tensorCaptures`へextent／channels／bytes／hashと累積完了数・revision・readbackを残す。最大2資源／合計16MiB。通常Frameでは転送しない。診断取得を性能runや通常表示の画像転送と分ける。
2026-10-10、10.88で[泡の細かな破断・実形状と水膜境界](../../../plans/ocean-whitewater-refinement-progress.md)を制作した。Referenceの発生直後／輸送済み泡を細部処理してからunionし、3方向の最大8cm lobesと空洞照明近似、共通Filmを接続。公開`CompositeRejectedSurfaceWithBackground`を明示して緑の水膜wedgeを解消した。これはColorだけの選択で、Depth等のgeometry除去ではない。[公開契約](../../../spec/ocean-whitewater-refinement-v1.md)／[実録画](../../../artifacts/ocean-whitewater-refinement/recording-summary-v3/preview.gif)。粗い格子の細い筋と泡尾部の体積・spray、参照品質と安定60は継続する。

# FreeCamera

`run.ps1 -FreeCamera` で自由視点から開始します。WASD移動、右マウス押下中のlook、Q/E昇降、Shift加速、Fで自動カメラへ復帰。Escはlook中のカーソル解除、それ以外は終了です。省略時もFまたは右マウスで自由視点へ切替できます。一時停止中にも移動できます。新しい共通hostとRendering.Live製品が必要です。[操作と確認済み製品の起動方法](../../../spec/showcase-free-camera-v1.md)。


統合時に保持した origin/main の完全な旧版は [tidal-cove-main-20261017](../tidal-cove-main-20261017/README.md)。現行版と独立した module として保持する。

WebGPU海ブランチの完全な旧版は [tidal-cove-webgpu-20261011](../tidal-cove-webgpu-20261011/README.md) に保持。
