# 洗い波の丸い小capと接続点

2026-10-14。前工程は[低い座面と短い外縁](breaker-foam-contact-seat-v1.md)。実装はゲーム側の標準C#／型付きShader APIで制作し、水の光学Normalや固定エンジン分岐へ形状を埋め込まない。

## 形状と領域

六つの軸方向ringで二つの深い肩を描くと、低い角片になりやすい。Wash capは一つの滑らかな丸い断面へ替える。`a=4u(1-u)`、`r=sqrt(a+.0064)-.08`、`bias=.16(seed-.5)`、`skew=bias(2u-1)`を使う。Widthは`r(.96+skew)/1.10`、Heightは`r(.94-skew)`。duは各積の厳密な微分を使い、両端の有限2mm fanと6mm軸長floorを保つ。

Washでは既存六shell/siteを四つの不等cap、local bridge一つ、peer neck一つへ配分する。長さ／幅／高さの係数は`.48/.72/.60`、角方向の変形係数は`.12`。capは同じ出生時刻に固定したseed・寸法を持ち、各elementのKeepで別々に縮小・消散する。細かい泡を生やすtextureや時刻noiseを形状の代用にしない。

cap2／3の専用bridgeと群を跨ぐ密なbodyは残務である。capの短縮によりpeer端との接触が切れる条件も残る。全clockの実三角形接触や四cap全部の連結を保証しない。

v6ではcap0をWashの配置原点として、全capとlocal bridge端を同量だけ平行移動した。u不変なのでduへの追加項はなく、Bendと座面offsetを保つ。実画面で直線bridgeが露出し梯子状の人工的な網が強まったため画質不採用とし、現行v5にこの移動を適用しない。peerの12mm法線liftとcapの弱いLifeも別に扱う必要がある。

Crestは元の2／3／4capと既定CellProfileを保ち、active RESTのBodyDomainCoverageもその既定を使う。child、専用peer中心、接触witness、出生・mode・epochは保つ。Wash座面`.001+.70H`とduの`.70H′N`を維持する。Motionとfootprintは変形後の現在GPU頂点を読み、別の近似形状で作らない。

## 光学と制作費用

resolved breakerのopaque MaterialだけNormal wrapを`.55`から`1.05`へ調整する。crest／childを含む閉泡Materialへの変更であり、水の光学Normalは変更しない。既存のgrain texture・UV・Normal強度を使う。専用細泡textureと強い凹凸の試作は画質不採用として保存する。

464閉shell、33,408頂点、194,880indices、既存stream／Current／Previous extent、30作者Pass／6Historyを維持する。新Pass／buffer／History／Native／sampled resourceは追加しない。Shader 4096nodes／32Native／8resources、既存owned256MiB guardを保つ。engine DLLは前成功Vulkan v8の23製品を同hashで再利用する。

## 受理範囲

同じSource・camera・clockの実Captureで、角片削減、小cap化、孔と低い枝／白bodyの保持を確認する。実GPU Worldと現在footprintの有限性、候補14上限、選択した実三角形投影との照合を行う。独立数学mirrorはdu／daと局所boundsの補助で、実C#・全clock・全接触の認証にはしない。

密集した泡網、自然な細孔の破断、群間の白body、灰Filmの一体化と参考品質は別の受理項目として残す。NoProfileのPresent数からGPU時間や60FPSを推定しない。
