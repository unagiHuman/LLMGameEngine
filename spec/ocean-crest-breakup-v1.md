# 沿岸波頭の局所崩れと着水泡

2026-10-11。[肩・内側lip](ocean-crest-roll-v1.md)に続く、同packetによる輪郭破断と岸へ残る泡の制作。実結果は[進捗](../plans/ocean-crest-breakup-progress.md)へ記録する。

明示 `SurfPacket Continuous`／`GeometryGrid CoastalParametric`／`GeometryDetail Virtual` だけを更新する。旧Off／Curved／Breakingのpacket・sourceを保つ。標準C#で書いたhelperを、公開Ocean Geometry・Coast material・SurfaceUv／Foam appearanceへ接続する。Engine／Live DLL・ABI・保存schema、97×193 topology、前成功Motion、24作者Pass／4History・既存予算を維持する。

沿岸方向の四patchはCenterXからのoffset／radius／collapse start／amplitudeを `(-5.6,1.4,2.60,.85)`、`(-1.7,1.25,3.0,1)`、`(2.1,1.55,3.55,.90)`、`(6.0,1.2,3.25,.75)` とする。互いに重ならないC2 bell `max(0,1-u²)³` と、phase startから.55秒の三次smoothstepを掛け、collapse `M` を作る。phaseは同7.5秒packet clock。patchは固定shore座標で、毎frameのrandom noiseや実流体のfractureではない。落ちたpatchはpacket自身のfadeまで低いまま保持する。

元packet高さHを `(1-.78M)H`、gradientを `(1-.78M)gradH-.78H gradM`、固定world rateを `(1-.78M)Ht-.78H Mt` とする。Crest泡と実lip支持も同Mの `(1-.85M)` で下げる。Foldの接線にはこの支持の空間積微分を含める。高さ上限は旧.81m以内、追加lipは旧+.24m／+.88m以内。gradient-Xとrateの追加包絡を個別に宣言し、既存SourceMaximumSlope80／Rate300等を緩めない。元SurfPacketのq／曲線のgradient・rateはそのまま積に含む。

同patchのcollapse start+.25〜+.65秒でimpact sourceを立ち上げ、+1.1〜+1.55秒で消す。前方qの支持は `S(-.10,.25)*(1-S(.95,1.60))`。世界XZのcontact／輸送はfold前macroモデルで、実面の着水衝突を計算したものではない。ImpactはCrestと分けて `.002→.025m` thin-wet と `.35→.8m` shallow gateを通し、bounded unionで既存FoamSourceへ入れる。深いcrest用 `.035→.12m` だけで薄膜の泡を消さない。

Impact支持をpacket TailFoamのunionにも含め、既存の岸向き1m/s flow proxyへ接続する。packet HeightRateを粒子速度として使用しない。保存側は既存の絶対 `waterFoamTime`、coverage／age／material座標とClear boundaryを使い、独立historyやcohortを増やさない。sourceは現在materialCoastを読まず循環を作らない。通常の保存泡tail reliefとUV補正、Sun／Sky／geometry Shadow・3Y泡照明、露出は維持する。

最終stage-v3では同じcollapse式を用途ごとに必要な成分だけ構築する。GeometryのFoldはValue／X、fresh泡表示はValueだけを要求し、表示から未使用のpacket Height／Gradient／Rate／Impactを新たに生成しない。Coastの出生・flowとGeometry高さのfull Sampleは維持する。Computeは生成した全数値nodeの有限検査を持つため、未使用式を後段compilerの削除任せにしない。boolはC#構築時の選択で、GPUの動的分岐や新APIではない。

横bellはC2、三次phase windowはC1。M自体はperiod seamでresetするが、packet高さ／rate／泡とlip temporal支持はそこでゼロで、impactも既に消える。全clock出力がC2という保証にはしない。独立泡体積、内部遮蔽／空洞・水面裏側、断片・spray、保存流体・全時刻非退化、surface metric／Geometry細波、一般LOD／参考品質は後続。

確認は対象Compile／Inspect、変更したpacket積微分と共通collapse／impact／flow支持の限定CPU、同CoastSunの実1080p・Camera移動・一周期・回収と実録画、短いGPU／memory測定に絞る。失敗原本を保持し、旧suite／全root／全Targetを毎回反復しない。
