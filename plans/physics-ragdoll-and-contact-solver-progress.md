# ラグドール制作の入口と接触Solver費用の削減

2026-10-08の「残る問題に取り掛かって」で着手。テスト制作向けに、接触Solverの同じ計算の再利用、15骨のC# recipe、骨Poseと物理の切替、復帰blend、機械可読Inspectを追加した。[公開C#と保存契約](../spec/physics-ragdoll-authoring-v1.md)を参照する。既存branch `codex/physics-controller-next`、baseline `f81a24d941fa28b40ea0a724c925cf8efa35e79e`との比較である。

## 接触処理

immutable Geometryに同じ質量の成功済み逆慣性を一件だけ保持し、既存の各要素のFix64除算を再利用する。現在姿勢での三段の丸め、角速度・定義検査、保存authorityは維持する。通常の12回速度反復内でのみ法線の有効質量と接線metricを保持し、現在v/Lは毎回評価する。CCD監査が不要な経路の一時Body配列と、同順序のlookupで生じるclosure割当も削減した。特殊なController／CCD／安定化速度phaseは既存経路を保持する。

Windows x64 CoreCLR、tieringを測定processだけ無効化、64Body、2 warm＋8回のStep単独測定。値は短い観測の中央値で、保存・描画は計測外。

|ケース|旧Step ms|今回Step ms|旧割当 bytes/Step|今回割当 bytes/Step|
|---|---:|---:|---:|---:|
|離れたSphere|1.40015|1.4107|1,046,816|1,047,008|
|同じXのStatic Box|0.7704|0.7468|1,046,816|1,047,008|
|独立BoxとPlaneの接触|184.64625|105.6265|34,776,304|16,278,960|
|独立HullとPlaneの接触|211.6868|134.1547|43,185,392|24,688,048|
|Sleep Sphere|1.73885|1.7025|3,927,400|3,898,920|

Boxは約43%、Hullは約37%の時間削減。空のmetric配列により疎な2ケースの割当は192 bytes増えた。密な接触は64Hzの15.625ms以内に収まらず、tail／長時間性能は未測定。

5ケースの全40 Tickの保存hashが旧版と一致。別の回転滑りBox／Capsule／異なる質量の非対角Compound／Ball・Hinge chainの4ケース各16 Tickで、保存状態と接触・Triggerイベントの全payloadも一致した。接触件数だけの比較ではない。

## ラグドールの制作API

`HumanoidRagdollRecipe`は15 Body／14 Joint、63kg、約2.25mのT-pose mannequinを生成する。Ball10、肘・膝のlimit付きHinge4。隣接14 pairだけ衝突を除外し、残る自己衝突を維持する。足は水平Capsuleである。一般rig importerや解剖学的な品質の保証とは区別する。

`RagdollPoseBridge`は最大32骨の単一treeと全Dynamic Bodyの一対一対応を所有する。固定骨Pose／骨原点速度からCOMのv／Lへ変換し、新しいTick0世代でPhysicsへ渡す。Physicsから骨world／parent-local Poseを読む。Recoveryは物理を停止して表示Poseをfixed lerp／shortest-sign nlerpで戻す。完全`RAGPOSE1`はprototype／numeric World／map／mode／generation／復帰状態を保存する。候補失敗時は旧所有状態を維持する。

recipeが明示して使う`WithDiscreteJointPosition64()`は通常discrete primitive＋Ball／Hinge用。従来16回のposition反復を新profileだけ64回にし、4 substepで256 sweepとなる。旧既定、速度12回、投影32 row、既存の数値・残差・角速度guardを変更しない。CCD／Sleep／kinematic／安定化／高度Joint／Hull／Compoundはこのprofileとbridgeでは具体拒否する。`PHYJP641`は旧完全Worldを外側で包み、旧readerが内側へ紛れた新profileを受理しない。copy／topology／Restoreでもflagを照合する。

床への着地は明示gravity -2m/s²、骨盤1.5m、共通水平速度1/64m/s、128 Tickで確認した。recipe既定のgravity -4m/s²で同じ床ケースを確認したという意味ではない。Tick64からの64 Tickを別processで実行し、完全保存がTick128の結果と一致した。

Sampleは既存`CpuSkinning`へ固定Poseを一方向に渡し、15骨のsegmented box meshを公開Forward描画へ接続する。実GPUでbind／physics／recovery／着地Poseの4枚を確認し、4 ownerのnative resourcesは292 created／292 destroyed、live0／allocation0。collision形状の正確な表面meshではない。`--inspect-ragdoll`は契約・世代・profile・骨map・表示Pose・物理COM/v/L・Joint診断をraw値のJSONに出す。可視Lab／Consoleの編集UIへは未接続。

## 必要な確認と失敗の保持

対象CPUの53項目（逆慣性10、bridge／着地31、skin7、追加profile5）、別process再開2項目、既存Hull Controller46項目を確認した。GPUの可視・回収8項目はCPU skin7の再実行と区別する。個別CLIの実行で確認し、追加PowerShell helperは構文検査のみ。NativeAOT全経路／SDK再配布／全旧回帰／CI／長期runは今回対象外。

初期失敗も小型記録と保存状態を保持する。Box足の旧16回はTick26→27でcontact residual、水平Capsule足の旧16回は同Tickでjoint residual。新64回でも当初Tick66→67で古いJoint limit accumulatorが新Poseに合わず拒否したため、新profileのpost-poseに既存のchecked limit refreshを接続した。閾値を緩めず、失敗時の旧状態保持と最終128 Tickを確認した。

証拠は`artifacts/physics-ragdoll/`の`summary.json`／`source.json`／`build.json`、比較JSON、成功・失敗report、Tick64／128保存、Inspect、実GPU PNG。測定用DLL・build中間物・private dotnet home・重複RGBA／保存出力・shader中間物は確認後に削除し、削除量は`cleanup.json`へ記録する。共有NuGet供給と`.tools`には触れない。

## 残る優先作業

1. 密な接触の角応答・position phaseの費用を削減する。新64回の着地設定も重いため、今回の改善だけで通常64Hzを保証しない。
2. 共有Game World内の一部Bodyと骨の対応、可視Lab／Consoleの操作、SDKの例を同じ所有・保存契約へ接続する。
3. 実rigのimport／retarget、部分ragdoll、立ち上がりanimationとblendの実制作を確認する。
4. 32 row超のJoint付きCCD、一般rigの衝突配置・質量比・可動域の数値範囲を別課題として扱う。今回のprofileで上限を隠さない。
