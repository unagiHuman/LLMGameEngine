# 接触と面のwarm start昇順照合

2026-10-10の「よろしく」による18.4dの試作契約。接触warm、続いて面warmの辞書再構築とlookupを、独立した単調cursorへ置き換えて比較した。全数値は一致したがwhole Tickの高速化が安定せず、通常採用を見送った。productionは確認済みの173source／HEAD6903464へbyte一致で復元した。以下は保存した試作の契約で、現行実行コードへの適用済み仕様ではない。前工程のBox workspace、局所行列、面対角応答、Bodyアクセス、Jobs構成は全比較経路で共通に使った。

## 順序と数値の契約

接触キーの順序はBodyA、BodyB、ChildA、ChildB、最後にunsigned ulong FeatureId。Prepareは現在の接触の厳密昇順を既存位置で検査し、次warmへ同じ順に書く。ReadStateも旧warmの厳密昇順を検査する。面キーは増加する非重複groupの先頭接触キー。ReadSurfaceStateは連続start、group全点のpair／normal、一致する先頭キーと完全被覆を検査するため、面warmも厳密昇順である。重複・不正順の拒否を省略しない。

各Prepareのcontact cursorとPrepareSurfacesのsurface cursorは別のlocal変数で0から始める。旧キーが小さい間だけ進め、一致したindexを返して消費し、旧キーが大きければ新しいキーに旧状態はない。各旧要素は最大一回進むので、辞書Clear／全Add／hash lookupを前方向の照合へまとめる。FeatureIdをsignedへ変換しない。separated接触の照合、eligibleMask0の面照合は元と同じ位置で飛ばし、次に検索する大きいキーが残りの旧要素を飛ばす。面の最初の点だけseparatedでも、他点がeligibleなら元のgroup先頭キーで検索する。

indexが一致した後のnormal dot、local anchor差、count／mask、Impulse clamp、面radius／twist、摩擦準備とSolverのQ32数値・評価順を変えない。cursorは保存・ResetFrom・次phaseへ持ち越さず、candidateが失敗した場合も次Prepareは0からやり直す。Snapshot v4／fingerprint・公開設定・全Statistics・旧World／制作入口を維持する。

内部旧lookupスイッチは両Solver ownerへ設定する比較用で、旧Dictionaryは選択したときだけlazy生成し、元のClear／Add／TryGetValueを使う。通常merge経路は辞書を生成しない。辞書を保持する旧対照経路もResetFrom／ReadStateで元と同じようにclearする。immutable Body indexやplane集合は今回の対象外。

診断はaccepted最後の成功Prepare phaseの旧index entries／実lookup／key hit／merge比較数のみ。hitはnormal／anchor条件でImpulseが採用された数ではない。全substep・Tick・拒否候補／再試行の合算、Snapshot authority、公開Statisticsには追加しない。PointRowsの面診断は0。

## 必要な差分確認

試作patch適用時の `eng/verify-physics-batched-foundation.ps1 -Probe WarmMerge`。現行helperへWarmMerge入口は残さない。同productの旧辞書、接触merge、接触＋面mergeの三構成。短いdense／rag／回転raw geometry／共有static A/B／Point／slide／coordinate fallback／実Spec再試行・離隔・mixedを完全Saveと全統計で照合する。関連worker1／2とLoad／Fork suffix、Solver後のlate失敗保持・drain・反対経路の再試行を確認する。

直接Solverを使う5つの短い遷移もPoint／Surface両方で確認する。旧接触の消滅と挿入・後続一致、空集合からの生成と消滅・復帰、早い全離隔groupと先頭離隔のmixed group・後続一致、先頭Feature変更とnormal境界の分割／結合、long境界を越すulong Featureを対象とする。実際のPrepare→WarmStartのBody結果と全WriteState、Solve後のBody／全stateを比較し、ゼロだけのwarm fixtureにしない。

同じ凍結sourceのWindows x64 CoreCLR／NativeAOTでfocused reportを比較する。成功済み数学／codec／Box／Surface／Jobs注入／GPU／Console／SDK全suiteは反復しない。CostはSurface／Swept／LocalBlocks／Colored Jobs4、warm16／measure16、自然GC／JIT、主窓の工程時計は無効。対向経路の完全最終Save／全統計と測定Tickの独立fresh品質は計測外。別warm16／profile8で準備（WarmStart込み）と全phaseを記録し、悪化も保持する。

採用判断と数値は[進捗](../plans/physics-large-world-progress.md)へ。試作は `artifacts/physics-large-world/stage18-warm-merge-v2/prototype/` のtracked.patchと新規3sourceへ保存し、baseline6903464から再現できる。176sourceの測定前一致と173sourceのproduction復元を別のledgerへ記録する。確認後は今回の私有source／Build／product／CLI cacheを削除して小原本とSHA・小さい試作だけを残す。共有tools／packagesと過去の原本を維持する。短窓を密集64Hz、512ragdoll／数千active Body、host60FPS・長期・crossCPUへ読み替えない。
