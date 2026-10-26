# 肉Sampleの柔らかさを少し増やす

2026-10-10。`codex/venison-butchery`、開始commit `7844966`。通常肉と1〜2cmスライスの形状剛性を約3割下げた。体積剛性、減衰、120Hz・6反復・4barrier、切断の予算と品質guard、床・元肉塊proxy、Jobs既定2worker、材質とUVは保持する。鹿肉の実測物性として校正した係数ではない。

| 係数 | 変更前 | 現在 |
| --- | ---: | ---: |
| 通常肉のstrain modulus | 6500 | 4500 |
| スライスのstrain modulus | 1800 | 1200 |
| volume modulus | 70000 | 70000 |
| 速度減衰・通常／スライス | 1 / 2.5 | 1 / 2.5 |

strain compliance `1/(modulus*restVolume)`は通常約1.44倍、スライス1.50倍になる。反復を減らしたり体積guardを緩めたりして柔らかさを作らない。

focused Windows CoreCLR Build36.08秒、warning0／error0。最終製品の既存[CPU39確認](../artifacts/soft-meat-softness/checks-v1/checks.json)は閾値を変えず全通過。10／15／20mmの分離・たわみ・床静止、質量／rest体積の保存、conforming接続、1,200 applied／rejected0、切断拒否時の旧状態保持を確認した。通常grabの同じtarget90tickで最大辺ひずみは.22504→.22917になった。

代表15mmの同じ刃とpush .12では、主runの最大剛体fit RMSは2.897526→3.412241mm（約18%増）、最大残差11.023157→11.806638mm。中心線の最大Bendingは4.580457→4.375003mmで、全ての曲がり指標が一様に増える結果ではない。転倒時間、変形する元肉塊とcut refinementも変わるため、係数と変形量を同じ倍率として扱わない。Hostの切離phaseは105→106、静止確認176→178、成功cut10→12、最大350nodes／1000tets→352／1006。最終slice質量.1248kg、床30接点、床下貫通なし、元肉塊proxy貫通0、最終傾斜89.852728°を維持する。旧版とのexact状態一致は今回の意図ではない。

[実録画](../assets/showcase/soft-meat-appearance/softer-preview.gif)は同製品の別600frame・300PNGから作った960×540、10秒のsimulation時間再生。切断・たわみ・転倒・静止を実画面で確認した。主runの最初の600frameと録画の全非時間field（Warmupだけ除く）と300capture診断が一致する。通常grab／自由切断／片の再grabも別600frame・100PNGで確認し、42成功cut、1,200 applied／rejected0、有限性と接続・資源回収を維持した。録画費用はFPSへ混ぜない。[完成台帳](../artifacts/soft-meat-softness/completion.json)。

このPCの主測定はi7-13620H／16論理CPU、RTX4070 Laptop／driver610.78、固定.NET10.0.401、1080p producer／1440×810 consumer、FIFO・3 Present contexts、2worker、60Hz pacing、600frame warmup＋1,800frame。PNG／内部GPU Profile／latency観測はOFF。切断から30連続frameの静止確認まで119×3周期＝357frameのWorkは中央値9.5494ms／p95 17.7306ms／最大34.1178ms、16.67ms超過22。刃終了後174frameは9超過。全1,800frameは78超過、frame開始平均60.00038/秒でも**安定60FPSは未達**。[主測定と解析](../artifacts/soft-meat-softness/main-2/analysis.json)。旧版時間との同時matched比較は追加しておらず、前の測定から高速化を主張しない。

主／スライス録画／自由操作の3runは正常終了、通常readback0、producer／consumer Live・AllocationBytes0、serialとNT handle回収を確認した。主native peakはproducer261,504,848bytes／consumer26,542,080bytesで前材質版と同じ。材質IR／texture／Surface cache keyも同じで、新しいGPU shaderは追加しない。CPU係数変更のため新GPU profiler matrixは実行していない。

Sample DLL SHA256 `280eba968a79394b5f3affaadcca2f132b171c847f0c3c12183b6f596a4a81a2`。[Sourceと製品](../artifacts/soft-meat-softness/softer-v1-freeze.json)。前材質版のEngine3DLL・PDBを完全再利用し、今回engineは変更していない。矩形輪郭・一般自己接触・長期安定60という既存の残務を保持する。
