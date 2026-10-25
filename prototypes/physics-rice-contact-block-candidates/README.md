# 二接触支持blockの未採用候補

[全結果](../../plans/physics-rice-contact-block-progress.md)／[契約](../../spec/physics-rice-contact-block-v1.md)。基準`23e5f469ac8bce52634a20a662e13d37053aadc7`（通常数値b528705）。v1は双方unsafe、v2は先頭unsafeとsafe partnerも許すsigned補正の候補。支持チェックはv2で約5.5%減だが、全Step・尾の利益が安定せず両版通常採用を見送った。通常compiled対象214 C#／7設定は維持する。

各snapshotを別の基準checkoutへ次の順で`git apply`する。測定v1は最初のfocused配置を含むsnapshotで、Runtime compile closureにはRiceProbe fixtureを含めない。修正focusedと測定sourceを付け替えない。

| snapshot | 適用順 | C#／設定 |
| --- | --- | ---: |
| block（測定v1数値、初回失敗fixture） | contact-block-v1.patch | 216／7 |
| block-fixture-v2（同v1数値、合格focused） | contact-block-v1.patch → fixture-v2.patch | 216／7 |
| block-v2（先取り数値、合格focused） | contact-block-v1.patch → fixture-v2.patch → contact-block-v2.patch | 216／7 |
| baseline-runtime（元scalar＋共通入口） | runtime-probe.patch | 215／8 |
| block-runtime（測定v1） | contact-block-v1.patch → runtime-probe.patch | 217／8 |
| block-v2-runtime（測定v2） | contact-block-v1.patch → fixture-v2.patch → contact-block-v2.patch → runtime-probe.patch | 217／8 |

全6snapshotの全C#／設定byte再構成を確認済み。[fixture-v2.patch](fixture-v2.patch)は元v1のPhysics187を全byte同一に保ち、fixtureの鍋内配置と拒否Step block観測だけを修正する。初回失敗source・原本を保持する。

focusedは`src/Engine.Physics.RiceProbe/Engine.Physics.RiceProbe.csproj`をRelease buildし、合格fixture-v2／block-v2製品で次を実行する。

```text
--solver adaptive --shape sphere --ticks 1 --contact-block-fixtures --output NEW_DIR
```

型付き入口は`tests/Engine.Physics.RiceRuntime.Probe/Engine.Physics.RiceRuntime.Probe.csproj`。共通Programを全byte同一にし、元W09を`--input FILE --output NEW_DIR --label LABEL --contact-block false`又は`true`で渡す。flagはprivateで通常false、全Load／Replay／Loadsuffixへ再設定し、保存されないcacheでpairを決定しない。private field metadataは一回setup、各Tickのcounter辞書は時計外。公開29／42・17・7とSave全byteの自己Replay／Loadはstrictのまま。

[trial-driver.py](trial-driver.py)はsource／製品hashを凍結・照合し、project-local artifacts／lockでrestore→buildする今回の正確なorchestration。`freeze NAME`、`build NAME probe`（focused）、`build NAME`（runtime）。IsAotCompatible解析は有効、通常repoのlock／SDK／PGO／GCへ変更を加えない。[block-bench.py](block-bench.py)は`block-runtime`又は`block-v2-runtime`を指定し、同じ各DLLのOFF／ON別process ABBAとlossless全Save比較を行う。旧scalar対照はv1後の2runをv2の機能同値にも再利用し、速度比較へ混ぜない。新algorithm間の軌道／保存／work差を記録し、各自の厳密再現・品質条件は緩めない。

scriptsは今回のcloud絶対path、manifestと元W09はignored local原本である。再現時はROOT／RAW／SDK／入力pathをNEW rootへ設定し、各source manifestを生成してからbuild／runする。既存製品・原本を上書きしない。このbundle単独にはSDK／DLL／warm保存入力／測定traceを含めない。

確認はLinux x64の二W09＋限定focused。一般soft／release／cap-active／sparse・local block／内部subdivision制御注入／新block NativeAOT／Windows／描画／長期64Hzの認証ではない。論理行数と実block処理、支持チェック削減率と時間改善率を区別する。
