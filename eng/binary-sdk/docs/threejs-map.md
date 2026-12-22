# Three.js concepts and the public engine API

If you already use Three.js, start with [Three.js differences](threejs-differences.md), the [reference](threejs-reference.md) and the `game-three` template.

Generated from `api-search/threejs-map.json` by `eng/generate-threejs-map.ps1`; edit the JSON source. Examples construct declarations; rendering additionally requires the appropriate scene, pipeline, Cook and host. ShaderGlslCompiler accepts the documented GLSL subset; the expression compiler remains a separate typed-expression entry.

## game-three

| Three.js | Engine entry | Difference | Example |
| --- | --- | --- | --- |
| **Material** | | | |
| `MeshPhysicalMaterial` | `Engine.Three.THREE.MeshPhysicalMaterial` | Windows Forward。Standard に clearcoat、sheen、簡易 transmission、IOR、specular、iridescence、異方性 GGX を追加。anisotropy は 0〜1、anisotropyRotation は接線から反時計回りのラジアン。anisotropyMap は NoColorSpace で RG が方向（−1〜1）、B が強さの倍率。UV0 の微分で接線を求める。 | [C#](#example-3) |
| **Geometry and mesh** | | | |
| `InstancedBufferGeometry / instanceCount` | `Engine.Three.THREE.InstancedBufferGeometry` | Mesh と ShaderMaterial に接続。名前付き float 属性と instanceCount はフレームごとに更新できる。透過時はバッチを奥から描き、行の順序を保つ。加算・カスタムブレンドも使える。 | [C#](#example-21) |
| `BufferAttribute.setUsage / DynamicDrawUsage / StaticDrawUsage` | `Engine.Three.THREE.Float32BufferAttribute.setUsage` | 静的・動的のヒントを保存する。通常の頂点属性、InstancedBufferAttribute、instanceMatrix で使用できる。 | [C#](#example-22) |
| `BufferGeometryUtils.mergeGeometries / mergeVertices / computeBoundingSphere` | `Engine.Three.Addons.BufferGeometryUtils` | 同じ頂点属性と index 有無の三角形を結合する。法線や UV の境界を保って頂点をまとめる。単一材質の Mesh で描画し、useGroups の範囲は groups に記録する。 | [C#](#example-23) |
| **Texture** | | | |
| `RedFormat / DataTexture / WebGLRenderTarget` | `Engine.Three.THREE.DataTexture / Engine.Three.THREE.WebGLRenderTarget` | 入力は 1 成分。byte、float、IEEE binary16 の ushort を受ける。数値ターゲットは固定の fullscreen prepass に限る。shader で .r を読む。 | [C#](#example-50) |
| `WebGLRenderTarget.generateMipmaps / LinearMipmapLinearFilter / RepeatWrapping` | `Engine.Three.THREE.WebGLRenderTargetOptions` | Windows Forward では RGBA 描画先の texture.generateMipmaps と mip 用の minFilter を対で指定すると、MSAA 解決後の色から mip を作る。textureLod で段を指定できる。GPU サンプラーで minFilter と magFilter、wrapS と wrapT を独立に指定できる（clamp、repeat、mirrored repeat）。MRT は出力ごとに mip を作る。追加ビューと mip 付き数値・後処理の setSize 後はそのフレームで再描画する。単一色・非 MSAA の途中再開では深度と色の原寸を復元し、合成後に mip を更新する。主カメラ前の数値 FullScreenQuad は先に描いたビューの色・深度を同じフレームで読める。数値ターゲットは両軸 RepeatWrapping にも対応。 | [C#](#example-51) |
| `CanvasTexture / document.createElement / getContext` | `Engine.Three.THREE.CanvasTexture / Engine.Three.THREE.CanvasRenderingContext2D` | CPU の 2D canvas を sRGB の Cooked 画像として使う。パス、塗り、線、変換、クリップ、勾配と RGBA imageData に対応。 | [C#](#example-52) |
| **Renderer** | | | |
| `antialias` | `Engine.Three.THREE.WebGLRendererParameters.antialias` | 省略時と false は画面 AA なし。true なら端末に応じて画面を 4×、2×、1× の順に選ぶ。Composer を含む中間の描画先は各 WebGLRenderTarget.samples に従う。FXAA は ShaderPass(PostShaders.FXAAShader) で明示する。 | [C#](#example-53) |
| **Environment and post** | | | |
| `material.envMap` | `Engine.Three.THREE.MeshStandardMaterial` | game-three の標準材質では撮影した cube を材質ごとに指定できる。CubeCamera.update で描いてから使う。 | [C#](#example-78) |
| **Geometry** | | | |
| `vertexColors / BufferGeometry.setAttribute (custom) / BufferAttribute` | `Engine.Three.THREE.BufferGeometry.setAttribute / ForwardMesh.VertexAttributes` | Windows Forward。Float32Array の itemSize 1〜4、game-three の名前付き頂点属性とインスタンス属性は GPU の頂点入力数と格納容量で検査する。normalized の float 値はそのまま使う。vertex GLSL で attribute または in と宣言し、fragment へは varying で渡す。配列編集後は needsUpdate。 | [C#](#example-106) |
| **Draw state** | | | |
| `renderOrder` | `Engine.Three.THREE.Object3D.renderOrder / ForwardInstance.RenderOrder` | Windows Forward。不透明と半透明それぞれで小さい値から描く。既定値は0で、同値では従来の順序を使う。Group の優先度が先に効く。 | [C#](#example-118) |
| **Post-processing** | | | |
| `EffectComposer / half-size render target` | `Engine.Three.THREE.FullScreenQuad / WebGLRenderTarget / EffectComposer` | Windows Forward。MSAA を含む主カメラの解決後に RGBA の HalfFloat・Float・UnsignedByte を使用できる。幅・高さを窓の1/2や1/4として記録し、リサイズ時も同じ比で setSize。端数は切り捨て、最小1。EffectComposer の第2引数は ShaderPass の作業用 target。 | [C#](#example-196) |
| **Three.js-style authoring** | | | |
| `ShaderMaterial` | `Engine.Three.THREE.ShaderMaterial` | game-three の保持描画用。GLSL と uniform は Cook 時に照合し、数値更新はフレームへ反映する。 | [C#](#example-197) |
| `setRenderTarget` | `Engine.Three.THREE.WebGLRenderer.setRenderTarget` | 最初のフレームで順序を記録する。描画先は最初の描画で初期化し、同一カメラの連続する場面を autoClear=false で深度共有できる。 | [C#](#example-198) |
| `InstancedMesh` | `Engine.Three.THREE.InstancedMesh` | ShaderMaterial と組み込み材質の不透明・透過に対応。透過した組み込み材質では opacity と setColorAt を併用できる。バッチ内は行の登録順。 | [C#](#example-199) |
| `Frustum / Plane / Sphere (Three)` | `Engine.Three.THREE.Frustum` | ゲーム側の可視判定に使う。行列は three.js と同じ clip（z は -w..w）。Frustum.intersectsObject は matrixWorld をそのまま使うので、動かした直後は updateMatrixWorld を呼ぶ。 | [C#](#example-200) |
| `InstancedInterleavedBuffer / InterleavedBufferAttribute per instance` | `Engine.Three.THREE.InstancedInterleavedBuffer` | 1 行 = 1 instance。meshPerAttribute は 1、1 属性は 1〜4 の float で normalized なし。needsUpdate は buffer 全体を送る（addUpdateRange は記録だけ）。 | [C#](#example-201) |
| `BufferGeometry.setDrawRange / drawRange` | `Engine.Three.THREE.BufferGeometry` | index（無ければ頂点）の範囲だけを描く。範囲を変えるとその geometry を送り直す。GLTFLoader の geometry は未対応。 | [C#](#example-202) |
| `Color.setStyle / setHex / getHSL / offsetHSL` | `Engine.Three.THREE.Color` | CSS の色（#rgb、#rrggbb、rgb()、hsl()、色名）を読む。読めない色は three.js の警告ではなく THREE_COLOR_STYLE で止まる。 | [C#](#example-203) |
| `Box3.setFromObject / expandByObject` | `Engine.Three.THREE.Box3` | glTF と instance を含む子孫メッシュの世界座標の頂点から境界を求める。 | [C#](#example-204) |
| `Object3D.userData / isMesh / castShadow / receiveShadow` | `Engine.Three.THREE.Object3D` | 型フラグと影の設定を traverse 内で使える。userData の数値は double の式に直接渡せる。 | [C#](#example-205) |
| `WebGLRenderer.capabilities.getMaxAnisotropy` | `Engine.Three.THREE.WebGLCapabilities` | Windows Forward の実機値を Cook で保存。初回の Create と再生中は保存値で分岐し、再生 GPU の能力が不足すると停止する。 | [C#](#example-206) |
| `Matrix4.decompose / Matrix4.compose / Object3D.quaternion` | `Engine.Three.THREE.Matrix4 / Quaternion` | 列優先・右手系。makeTranslation、makeScale、軸回転、multiplyMatrices、invert、lookAt、makePerspective、makeOrthographic、compose/decompose など。負の行列式は X の負スケールに分け、特異行列の invert はゼロ行列を返す。角度はラジアン。 | [C#](#example-207) |
| `Uniform.value.set / ShaderPass.uniforms` | `Engine.Three.THREE.UniformValue` | 元の Vector2 または Vector3 をキャストなしで更新する。引数の数と値の型が合わない場合は診断する。 | [C#](#example-208) |
| `window.location.search` | `Engine.Three.THREE.Window.location / Engine.Three.THREE.Location.search` | ホストが撮影・起動で要求した視点を animation callback の前に反映する。指定なしの場合は空文字列。 | [C#](#example-209) |
| `URLSearchParams` | `Engine.Three.Addons.URLSearchParams` | get は最初の値を返し、キーがなければ null。has はキーの有無を返す。 | [C#](#example-210) |
| **Material** | | | |
| `MeshStandardMaterial.roughnessMap / metalnessMap / aoMap` | `Engine.Three.THREE.MeshStandardMaterial` | ORM の R を間接光、G を粗さ、B を金属度に使う。aoMap は uv1 があるメッシュで uv1、ほかは uv を読む。 | [C#](#example-211) |
| `Material.alphaTest / alphaMap / polygonOffset` | `Engine.Three.THREE.MeshColorMaterial / ForwardRasterState.PolygonOffset` | 色と影で同じ alphaTest を使う。alphaMap は G。正の polygonOffset は奥に寄せる。 | [C#](#example-212) |
| `MeshStandardMaterial.envMap / envMapIntensity` | `Engine.Three.THREE.MeshStandardMaterial / ForwardEnvironment` | 材質別に HDR または DataTexture の equirectangular 環境と、撮影した cube を選択できる。 | [C#](#example-213) |
| **Three.js-style authoring** | | | |
| `Points / PointsMaterial (Three)` | `Engine.Three.THREE.Points` | Create の中で作る。1 つの Points は 1 draw。engine が各点を画面に向いた四角形へ展開する。size・sizeAttenuation（画面の高さの半分で割る）・color・map・alphaMap・vertexColors・opacity・blending・depthWrite・alphaTest。ShaderMaterial では gl_PointSize（画素）と gl_PointCoord（左上原点）を使える。影は落とさない。 | [C#](#example-214) |
| `Raycaster` | `Engine.Three.THREE.Raycaster` | CPU で author の geometry に当てる。setFromCamera（透視・直交）、intersectObject／intersectObjects（recursive）、near／far、params.Points.threshold。距離順に distance・point・face・faceIndex・object・uv・instanceId（InstancedMesh）・index（Points）を返す。Sprite は描く四角形に当てる（raycaster.camera が要る。setFromCamera が設定する）。Line は THREE_RAYCAST_LINE。 | [C#](#example-215) |
| `Sprite / SpriteMaterial` | `Engine.Three.THREE.Sprite` | camera を向く四角形。center・rotation・sizeAttenuation・map・color・transparent・depthTest。同じ材質の Sprite は 1 つの材質で描く。HUD は depthTest = false と sizeAttenuation = false の Sprite で作る。 | [C#](#example-216) |
| `LOD` | `Engine.Three.THREE.LOD` | addLevel(object, distance, hysteresis)・autoUpdate・getCurrentLevel・update(camera)。renderer.render の前に camera までの距離で 1 段だけ visible にする。 | [C#](#example-217) |
| `BufferGeometry.dispose / Texture.dispose / WebGLRenderTarget.dispose` | `Engine.Three.THREE.BufferGeometry.dispose` | scene.remove の後に呼ぶ。外した geometry の GPU 領域は次の topology 変更で再利用・解放される。dispose した物を再び描くと THREE_GEOMETRY_DISPOSED・THREE_TEXTURE_DISPOSED・THREE_TARGET_DISPOSED。Cook 済み texture と target の GPU 領域は renderer を作り直すまで scene が持つ。 | [C#](#example-218) |
| `Scene.overrideMaterial` | `Engine.Three.THREE.Scene.overrideMaterial` | render(scene, camera) の時点の値で、その描画の見えている Mesh 全部をこの材質で描く（各 render の材質差し替えと同じ経路）。材質は Create() で作る。上書きした描画は影を落とさない。InstancedMesh・InstancedBufferGeometry は行を上書き材質でもう一度描く（初回フレームに出た組み合わせだけ）。Line・Points・Sprite は THREE_OVERRIDE_MATERIAL、CubeCamera.update は上書き中の Scene を拒否する。 | [C#](#example-219) |
| `GLSL3 / ShaderMaterial.glslVersion` | `Engine.Three.THREE.ShaderMaterial` | 頂点 out とフラグメント in は型と名前を合わせる。複数宣言を同じ行に置ける。数値 uniform は名前ごとに値を登録する。 | [C#](#example-220) |
| `Vector3.reflect / applyAxisAngle / applyEuler` | `Engine.Three.THREE.Vector3` | 単位法線で反射する。回転軸も単位ベクトル、角度はラジアン。いずれも自身を書き換えて返す。 | [C#](#example-221) |
| `Vector2 / Vector3 / Vector4.setComponent` | `Engine.Three.THREE.Vector4` | 添字は x から 0、1、2、3。ベクトルの次元を超える添字は例外。 | [C#](#example-222) |
| `BufferGeometry.clone / deleteAttribute` | `Engine.Three.THREE.BufferGeometry` | 自作形状を属性・索引・境界ごと複製。glTF の取り込み形状は共有するか必要な属性を新しい形状に複製する。 | [C#](#example-223) |
| `BufferAttribute.setXYZW / clone` | `Engine.Three.THREE.BufferAttribute` | 4 成分の属性を行単位で更新し needsUpdate を立てる。addUpdateRange の部分更新指定は使わない。 | [C#](#example-224) |
| `InterleavedBuffer / InterleavedBufferAttribute` | `Engine.Three.THREE.InterleavedBufferAttribute` | stride と offset で 1 本の配列から複数の頂点属性を取り出す。GPU へは属性ごとの別ストリームとして送る。buffer.array を書き換えたら buffer.needsUpdate = true で、その buffer から作った全属性を更新する。 | [C#](#example-225) |
| `Camera.projectionMatrixInverse` | `Engine.Three.THREE.PerspectiveCamera` | updateProjectionMatrix() が projectionMatrix と同時に更新する。PerspectiveCamera と OrthographicCamera にある。 | [C#](#example-226) |
| `PointerEvent.movementX / WheelEvent.shiftKey / window blur` | `Engine.Three.THREE.PointerEvent` | movementX／movementY は前の pointer event からの移動量（client pixel）。WheelEvent は deltaX と shiftKey・ctrlKey・altKey・metaKey を持つ。window の blur は窓が focus を失った時に呼ばれる（keyup は来ないので押下中のキーを消す）。 | [C#](#example-227) |
| `ShaderMaterial.defines (after construction)` | `Engine.Three.THREE.ShaderMaterial` | ThreeScene.Create() の終わりまでに material.defines へ入れた値で Cook する（WebGL の最初の compile と同じ時点）。それ以降に変えて needsUpdate = true にすると THREE_SHADER_DEFINES_CHANGED。実行中に切り替えるなら define ごとに材質を作って mesh.material を差し替える。 | [C#](#example-228) |
| `ShaderMaterial uniforms not in GLSL / sampler value null` | `Engine.Three.THREE.ShaderMaterial` | WebGL と同じく、GLSL が宣言しない uniform と、sampler 以外の null 値は無視する（ShaderMaterial、FullScreenQuad、ShaderPass）。材質と pass で uniforms を共有してよい。GLSL が宣言した sampler2D の値が null か uniforms に無い場合は 1×1 の透明な黒を読む。 | [C#](#example-229) |
| `Data3DTexture / sampler3D` | `Engine.Three.THREE.Data3DTexture` | 各軸で RepeatWrapping または ClampToEdgeWrapping。線形補間は端と先頭をまたぐ。texelFetch の整数座標には反復を適用しない。 | [C#](#example-230) |
| `DataArrayTexture / sampler2DArray` | `Engine.Three.THREE.DataArrayTexture` | 層内で S・T の反復指定が可能。層番号は整数に丸めて範囲内に制限する。wrapR は ClampToEdgeWrapping。 | [C#](#example-231) |
| `AnimationMixer` | `Engine.Three.THREE.AnimationMixer` | Create で対象とクリップを作り、毎フレーム update に秒数を渡す。SkinnedMesh の骨や通常の Object3D の位置などを動かせる。 | [C#](#example-232) |
| `WebGLRenderTarget / DepthTexture` | `Engine.Three.THREE.WebGLRenderTarget` | 最初の描画で初期化する。場面の色・深度は後続のパスから読む。場面用は clamp。色は MRT を含め mip 対応、深度は原寸のみ。MRT や samples は下層の主ビュー設定とは別。 | [C#](#example-233) |
| `FullScreenQuad / ping-pong` | `Engine.Three.THREE.FullScreenQuad` | 前回の値を読む処理は場面の前に置く。寸法・形式・フィルターが同じ 2 枚を用意し、書き込み後に交換する。uTime を毎フレーム更新しても履歴は残る。[加算例](../examples/three-ping-pong/README.md)。 | [C#](#example-234) |
| `Clock / setAnimationLoop` | `Engine.Three.THREE.Clock` | Clock.getDelta() は秒。setAnimationLoop の時刻はミリ秒。 | [C#](#example-235) |
| `EffectComposer / RenderPass / UnrealBloomPass / ShaderPass / OutputPass` | `Engine.Three.Addons.EffectComposer` | RenderPass の後に Bloom や FXAA を置き、最後に OutputPass を置く。SMAAPass は Cook 非対応。 | [C#](#example-236) |
| `OrbitControls` | `Engine.Three.Addons.OrbitControls` | カメラと renderer.domElement を渡す。減衰中も描画前に update を呼ぶ。 | [C#](#example-237) |
| `Reflector` | `Engine.Three.Addons.Reflector` | 場面内の平面鏡には Reflector を使う。任意のクリップ平面の指定とは異なる。 | [C#](#example-238) |
| **Shader** | | | |
| `Material.alphaToCoverage` | `Engine.Three.THREE.Material.alphaToCoverage` | 既定は false。MSAA の描画先で葉などの alphaTest の縁を滑らかにする。ShaderMaterial と RawShaderMaterial は出力 alpha を使う。discard した画素は全標本を失う。画面全体には FXAAShader の pass を追加する。 | [C#](#example-239) |
| **Three.js-style authoring** | | | |
| `Vector2 / Vector3 / Vector4 / Quaternion / Matrix4 数値変換` | `Engine.Three.THREE.Vector3` | Engine.Three の追加。5 型の set(value) と toNumerics() は確保なしで System.Numerics の同名の値型と変換する。Matrix4 の対応先は行ベクトル形式の Matrix4x4（平行移動は M41～M43）。position などの参照は維持される。 | [C#](#example-240) |
| `Raycaster.intersectObjects optionalTarget` | `Engine.Three.THREE.Raycaster` | Engine.Three の追加。intersectObject または intersectObjects の第 3 引数に RaycastResults を渡すと、距離順で結果を追記する。毎回 clear() し、入力配列も再利用すれば容量内で確保しない。添字と Count で読み、point、uv、face.normal は System.Numerics の値型。引数を省くと従来の独立した結果を返す。 | [C#](#example-241) |
| `lil-gui の書き方` | `Engine.Three.GUI` | Create で GUI.add(object, property, min?, max?, step?) や addColor(object, property) を登録。addFolder、name、onChange、listen に対応。Windows の開発セッションで gui list / set / export を使う。画面パネルはなく、製品の登録は無処理。 | [C#](#example-242) |
| `GTAOPass` | `Engine.Three.Addons.GTAOPass` | RenderPass の後で接地の陰影を計算し、Poisson フィルターでノイズを減らす。samples は Create で決め、blendIntensity や出力は毎フレーム更新できる。 | [C#](#example-243) |
| `SSRPass` | `Engine.Three.Addons.SSRPass` | カメラに映る物を画面上で追跡して反射する。selects に反射面を指定し、null で全体を対象にする。bouncing で前の合成結果を読む。 | [C#](#example-244) |
| `ReflectorForSSRPass` | `Engine.Three.Addons.ReflectorForSSRPass` | 平面鏡を床として scene に追加し、SSRPass の groundReflector に指定する。useDepthTexture で高さに応じた減衰を使える。 | [C#](#example-245) |
| `SSAARenderPass` | `Engine.Three.Addons.SSAARenderPass` | 先頭の描画パスに置く。sampleLevel は 0〜5。unbiased を false にすると等しい重みで合成する。 | [C#](#example-246) |
| `TAARenderPass` | `Engine.Three.Addons.TAARenderPass` | 静止中に accumulate を有効にして 32 標本を蓄積する。視点や場面を変更したら accumulateIndex = -1 で再開する。 | [C#](#example-247) |
| `CSM` | `Engine.Three.Addons.CSM` | 段ごとに平行光を作る。Create で受影する材質を登録し、投影変更後に updateFrustums、描画前に update を呼ぶ。 | [C#](#example-248) |
| `CSMHelper` | `Engine.Three.Addons.CSMHelper` | 視錐台と段の境界、各光源の影の範囲を表示する。csm.update() の後に helper.update() を呼ぶ。 | [C#](#example-249) |
| `Audio / PositionalAudio` | `Engine.Three.THREE.Audio` | ブラウザの Web Audio の class は THREE.WebAudio.* にある。HRTF は equalpower で鳴る。操作するまで鳴らない決まりは無い。撮影と入力の再生では音を出さない。 | [C#](#example-250) |

## Lower-level engine APIs and other templates

| Three.js | Engine entry | Difference | Example |
| --- | --- | --- | --- |
| **Material** | | | |
| `Material.blending / CustomBlending` | `ForwardColorBlend` | 色と α の係数・式を Windows Forward に渡す。透過物はビューごとに奥から描く。 | [C#](#example-1) |
| `MeshStandardMaterial.color / roughness / metalness` | `RenderSceneBuilder.CreateOpaqueMaterial` | linear RGBA。metallic/roughness 既定 0/.5。 | [C#](#example-2) |
| `MeshStandardMaterial.emissive` | `ForwardPbrMaps.EmissionColorLinear / EmissionStrength / Emission` | Windows Forward。線形の発光色と強度を掛け、sRGB の画像を線形化して乗算する。 | [C#](#example-4) |
| `MeshStandardMaterial.map` | `RenderSceneBuilder.SetMaterialTexture / MaterialProgramBinding` | 標準の色 map は sRGB の所有画像を SetMaterialTexture に渡す。GLSL の数値画像は `ShaderSemantic.None` の名前付き sampler2D として結ぶ。[画像の結び付け](render-diagnostics.md#material_texture_binding)。 | [C#](#example-5) |
| `MeshStandardMaterial.normalMap` | `ForwardPbrMaps.Normal / NormalScale` | Windows Forward。線形の接線空間 XYZ に XY の強さを掛ける。上左原点の UV から接線枠を作ると +Y は V の減る向き。glTF の scale を両軸へ渡す。接線なしで r187 GLTFLoader が反転した normalScale.y を移植する場合は符号を戻す。 | [C#](#example-6) |
| `transparent / opacity` | `RenderSceneBuilder.AddTransparentMaterial / GlslOutputs.TranslucentMaterial / RenderSceneBuilder.AddInstances` | Windows HDR Forward の GLSL は straight RGBA を premultiplied に変換する。名前付きの AuthorOrderedPremultiplied 材質と AddInstances で、同じ mesh・材質の行を配列順で 1 draw にできる。行列で配置し、castShadow: false を指定する。 | [C#](#example-7) |
| `shadowSide` | `ForwardRasterState.ShadowSide / ForwardShadowSide` | Windows Forward。開いた片面でも既定は両面の影を落とす。Three.js r187 の深度影の面選択に合わせるには ThreeJs、面を直接選ぶには Front、Back、Double を指定する。 | [C#](#example-8) |
| `side` | `ForwardMaterial.RasterState / ForwardSide` | Windows Forward。Double は両面を描き、裏面の照明用法線を反転する。骨組みの名前付き lit GLSL は MaterialModule の SkeletonMaterialProgram に CookFacingNormals = true を設定し、材質の Side に Double を指定する。既定は元の法線を使う Legacy。Three.js の既定に合わせるには Front を指定する。glTF は doubleSided に従う。影の面は ShadowSide で選び、ThreeJs は Double の影を両面から落とす。 | [C#](#example-9) |
| `MeshBasicMaterial` | `ForwardPbrMaps.Unlit / ForwardUnlitMaterials.Basic / MaterialShaderAuthoring.UnlitSurface` | Windows Forward の標準 unlit は基本色・頂点色・MASK・BLEND を扱う。材質別の fog は不透明の Basic プリセットで指定できる。 | [C#](#example-10) |
| **Light and shadow** | | | |
| `DirectionalLight` | `RenderLight.Directional` | Windows Forward に複数を追加できる。向きは表面から光へ、色は線形 RGB。骨組みの SceneDraw.DirectionalLight で場面光を宣言し、PCF の範囲は ForwardLightShadow.Directional で指定する。 | [C#](#example-11) |
| `AmbientLight` | `ForwardCamera.Ambient` | 単色の scalar ambient。 | [C#](#example-12) |
| `PointLight` | `RenderLight.Point` | Windows Forward、線形 RGB、強さはカンデラ相当。ForwardLightFalloff で距離0（上限なし）や decay を選べる。ForwardLightShadow を指定すると6面で距離を比較する。 | [C#](#example-13) |
| `SpotLight` | `RenderLight.Spot` | Windows Forward。光が進む方向と半角（ラジアン）、強さはカンデラ相当。ForwardLightFalloff で decay と penumbra を指定できる。ForwardLightShadow は透視の2Dマップ。 | [C#](#example-14) |
| `castShadow` | `RenderSceneBuilder.SetCastShadow` | instance の影の投射を指定。点光源・spot のマップは光ごとに ForwardLightShadow を指定。 | [C#](#example-15) |
| `receiveShadow` | `ForwardInstance.ReceiveShadow / MaterialProgramBinding.Shadows / ShaderGlslCompiler.BindShadow` | Windows Forward の標準材質では省略時は true。false はカメラの平行光、点光源、spot の影の受光を停止する。GLSL の作者材質は BindShadow と shadowVisibility で明示的に影を評価する。 | [C#](#example-16) |
| `shadow.mapSize` | `RenderDirectionalShadow.Size / ForwardLightShadow.MapSize` | game-three では Cook 前に light.shadow.mapSize.set(2048, 1024) のように縦横を指定する。共有配列は軸別の最大寸法、描画と参照は各光源の寸法を使う。下層の RenderDirectionalShadow.Size は正方形。 | [C#](#example-17) |
| **Camera** | | | |
| `PerspectiveCamera.fov / near / far / aspect / lookAt` | `ForwardCamera.Create / ViewProjection` | fov は rad。Vulkan 用に M22 を反転。 | [C#](#example-18) |
| `OrbitControls` | `CameraRigController / CameraRigMode.Orbit` | game-three では `Engine.Three.Addons.OrbitControls`（enableZoom／zoomSpeed／mouseButtons と THREE.MOUSE／change 事象）、一人称は `PointerLockControls`。 rig と input binding が操作と既定値を決める。 | [C#](#example-19) |
| **Geometry and mesh** | | | |
| `BoxGeometry` | `PrimitiveFactory.Box` | 幅・高さ・奥行きは full size、固定小数点。 | [C#](#example-20) |
| `SphereGeometry` | `PrimitiveFactory.Sphere` | 半径は固定小数点、segments=32 / rings=16 が既定。 | [C#](#example-24) |
| `PlaneGeometry` | `PrimitiveFactory.Plane` | 幅と奥行き、固定小数点。 | [C#](#example-25) |
| `BufferGeometry.attribute` | `ForwardMesh.Vertices / Indices / ForwardVertex.Position / Normal / Uv` | 頂点は Position・Normal・Uv 固定、index は uint。Windows Vulkan では静的な頂点・index を既定で VRAM に置き、確保できない場合と毎フレーム CPU が書き換えるものは host-mapped の経路を使う。生成・GPU 変形の経路は個別の宣言に従う。65,536 頂点超は skeleton の ISkeletonRenderBudget で予算を宣言（[例](../examples/skeleton-render-budget/README.md)）。 | [C#](#example-26) |
| `InstancedMesh` | `RetainedInstanceSet / RenderSceneBuilder.AddRetainedInstances / ReplaceRetainedInstances` | 静的な多数の同形状は SetupScene で保持集合として登録し、変わった集合だけ UpdateScene で置き換える。可動行は AddInstances で登録し、SetInstanceTransforms で変更範囲を更新する。半透明の AddInstances は [作者順の C# 例](#example-6) を参照。 | [C#](#example-27) |
| **Post-processing** | | | |
| `EffectComposer / RenderPass / ShaderPass / WebGLRenderTarget / ping-pong` | `ShaderGlslCompiler.CompilePost / GlslOutputs.Color / ShaderGlslCompiler.CompilePass / ColorPipelineBuilder.GlslTarget / HistoryClock / HistoryResetScope` | mainImage→Color（SceneLinear 既定、DisplaySrgb 可）。GlslTarget の HalfFloatType は `RenderBufferFormat.Rgba16Float`。主 HDR 色は HalfFloatType main render target の項を参照。generateMipmaps と LinearMipmapLinearFilter は `mipFilter: TextureMipFilter.Linear` と `TextureFilter.Linear` で宣言し、`textureLod` で段を選ぶ。RGBA8 の画像入力は DataTexture の項を参照。ping-pong は毎 frame 1 回で履歴は LOD 0。uniform を更新しても作者の履歴は残る。HistoryClock は任意の scalar float 用。gl_FragCoord は pass 左上・post 左下。[half と mip の例](../examples/glsl-numeric-textures/README.md)。 | [C#](#example-28) |
| `UnrealBloomPass` | `RenderPipelineSettings.Bloom` | 既定は Bloom=false、threshold=1、intensity=0.2。 | [C#](#example-29) |
| `OutputPass` | `RenderAuthoringComposer.SetToneMap` | 線形 HDR から Reinhard、AgX、Neutral などで sRGB へ。ToneMapForDisplay で後続の DisplaySrgb 作者パスを FXAA の前に接続する。 | [C#](#example-30) |
| **Tone and color** | | | |
| `toneMapping ACES / Reinhard / NoToneMapping` | `ToneMapOperator` | 既定は Reinhard。None は線形色を clamp して sRGB に符号化。ACES は Narkowicz の近似。 | [C#](#example-31) |
| `AgXToneMapping` | `ToneMapOperator.AgX` | r187 の Rec.2020 変換と既定のコントラスト曲線。骨組みは SkeletonPostSettings の ToneMap で選択できる。 | [C#](#example-32) |
| `NeutralToneMapping` | `ToneMapOperator.Neutral` | Khronos PBR Neutral の暗部オフセットとハイライト圧縮・脱彩度。骨組みは SkeletonPostSettings の ToneMap で選択できる。 | [C#](#example-33) |
| `toneMappingExposure` | `RenderPipelineSettings.Exposure` | 既定 1。SetToneMap の露出は別指定。None も露出後に clamp。 | [C#](#example-34) |
| `outputColorSpace / SRGBColorSpace` | `ColorOutputEncoding / ToneMapOperator.None` | SceneLinear は tone→sRGB。符号化済み Color は DisplaySrgb。 | [C#](#example-35) |
| **Shader** | | | |
| `ShaderMaterial / RawShaderMaterial vertexShader / uniform / varying` | `ShaderGlslCompiler.CompileVertex / ShaderGraphBuilder.BuildVertex / ShaderGlslCompiler.CompileMaterial` | Forward、smooth varying、displacementBound はローカル変位上限。vertex は DataTexture/target を読み、mip 宣言で明示 LOD が使える。texelFetch の座標は各段の端へ clamp。Standard は 4 field。 手書き GLSL 材質にエンジンの光・影・環境光は適用されない。照明には C# の材質 graph、または GLSL 内での照明計算を使う（G2）。 [渓流の骨組み作例](../examples/skeleton-stream-techniques/README.md)。 | [C#](#example-36) |
| `multiple ShaderMaterial programs` | `AuthorShaderComposition.BuildNamedMaterialLibrary / RenderSceneBuilder.BuildFrameInAuthorOrder` | Skeleton の ISkeletonMaterialPrograms で宣言。program id と material Id を対応させ、SetMaterialShaderValue の値は program 内で共有。半透明 instance は作者が遠い順に追加。[例](../examples/glsl-targets-coast/README.md)。 | [C#](#example-37) |
| `onBeforeCompile` | `ShaderGlslCompiler.CompileLitMaterial` | 標準の照明を受ける材質値を GLSL で上書き。候補 graph の失敗時は旧版を保持。任意の shader chunk 差し替えは未対応。 | [C#](#example-38) |
| `clock.getElapsedTime()` | `ShaderGraphBuilder.Uniform` | 経過秒はゲームから uniform へ。 | [C#](#example-39) |
| `renderer.setSize / setPixelRatio / window resize` | `GameWindow.Width / Height / SizeRevision / ForwardRenderer.IsWindowPresentationExtent` | Windows の骨組みでは --width と --height で起動時の出力を指定し、窓の変更・最大化・復元に追従する。SceneDraw.Width／Height で出力の pixel 数、Aspect で投影の縦横比を読む。受理は Vulkan の image・surface 上限と DeviceBudget の残りで決まり、AuthorRenderScale は内部だけを縮小する。[窓と描画の解像度](fast-edit-and-delivery.md#window-size-and-render-resolution)。 | [C#](#example-40) |
| **Time and loop** | | | |
| `requestAnimationFrame / renderer.setAnimationLoop / Clock` | `GameHost.Advance / Tick / RenderFramePacing.MaxFramesInFlight` | 初期化済み host が時刻・入力・fixed step を管理する。対応する Windows Vulkan Forward の通常表示では最大 2 フレームを同じ queue に提出する。1 を選ぶ場合は CreateWindowPresenter に設定を渡す。[描画性能ガイド](render-performance.md#local-forward-submissions)。 | [C#](#example-41) |
| **Background and fog** | | | |
| `scene.background / Sky` | `AtmosphereSkyAuthoring.Build` | game-three では `Engine.Three.Addons.Sky`（`sky.material.uniforms["sunPosition"]`、turbidity／rayleigh／mieCoefficient／mieDirectionalG）を scene に置く。 骨組みの `ISkeletonSceneComposition.ConfigureScene` で同じビューの HDR 色と深度を使う。昼の空は大気遠近・雲の作例のように太陽の方向と `SolarIrradiance` を指定し、露出は雲を合成した後で適用する。 | [C#](#example-42) |
| `Fog / FogExp2` | `ForwardMaterialFog.Standard / ForwardMaterialFog.BuildSurface / GlslMaterialFog` | Windows Forward。参加する材質に範囲または指数二乗の霧を渡す。自身のビュー深度を使い、半透明の alpha と背景を保つ。既存の無名材質への自動適用は未対応。 | [C#](#example-43) |
| `Depth fog post effect` | `ForwardDepthFog.Add / SkeletonPostSettings.DepthFog` | Windows Forward の奥行き後処理。背景を保持し、不透明面の深度を参照する。 | [C#](#example-44) |
| `Volumetric fog` | `VolumeFogAuthoring.Build` | volume medium と距離を指定。実行例 examples/outdoor-sky-fog。 | [C#](#example-45) |
| **Water** | | | |
| `Water / Water2` | `WaterSurfaceAuthoring` | game-three では `Engine.Three.Addons.Water`（waterNormals／sunDirection／distortionScale、`uniforms["time"]`）。 反射水面は [coastal-water](../examples/coastal-water/README.md)、水際は [coastal-shoreline](../examples/coastal-shoreline/README.md)。 [渓流の骨組み作例](../examples/skeleton-stream-techniques/README.md)。 | [C#](#example-46) |
| `depthTexture / transmission` | `ShaderGlslCompiler.CompileTranslucentMaterial / GlslOutputs.TranslucentMaterial` | 不透明色 opaqueColor、線形深度 opaqueViewDepth。vScreenUv は画素 UV、vViewDepth は線形深度。UV ずれは手前も拾う。[例](../examples/glsl-translucent-water/README.md)。 | [C#](#example-47) |
| **Shader** | | | |
| `depthTexture / post-processing` | `GlslInputs.Post / ShaderGlslCompiler.CompilePost` | opaqueViewDepth は任意 UV の不透明線形深度（背景 1000000）。現在画素は vViewDepth・vWorldPosition・vSurfaceValid、視点は cameraPosition。半透明の奥の面を読む。 | [C#](#example-48) |
| `DataTexture` | `ColorPipelineBuilder.DataTexture / ForwardRenderer.ReplaceDataTexture` | RGBA32F／RGBA16F の保持数値 field は `ColorPipelineBuilder.DataTexture`。mip 付き field は材質フラグメントで暗黙 LOD を使い、頂点・Compute・Post では明示 LOD を選ぶ。固定 RGBA8 画像は `Texture2DAsset` を Data とし、`glsl.BindResource(name, graph.Texture2D(name, ShaderSemantic.None))` と同名の `MaterialProgramBinding` の `textures` に渡す。post 画像には `PostTexture2D` と `ColorSampleBinding.Texture(asset)` を使う。[画像の結び付け](render-diagnostics.md#material_texture_binding)。 | [C#](#example-49) |
| `GLSL noise (snoise / fbm)` | `ShaderGlslCompiler.CompileMaterial` | valueNoise2/3 は [0, 1]。gradientNoise2/3、snoise（snoise2/3）、fbm4/6（各 2D/3D 版）は [-1, 1]。hash12/13/22/32/33 は成分ごとに [0, 1)。worley は距離で 0 ≤ F1 ≤ √2、F1 ≤ F2 ≤ √3.25。domainWarp2/3 は変位後の座標で、各成分の変位は [-abs(strength), abs(strength)]。 [SDK の関数表](glsl-noise-library.md)。 | [C#](#example-54) |
| `Texture tiling / repetition` | `ShaderGlslCompiler.CompileMaterial` | textureNoTile は、repeat のテクスチャ 1 枚から回転・移動した 3 サンプルを読み、元の UV の勾配で LOD を統一する。 [SDK の関数表](glsl-noise-library.md)。 | [C#](#example-55) |
| `dFdx / dFdy / fwidth / textureGrad` | `ShaderGlslCompiler.CompileMaterial` | Windows の opaque と半透明の材質フラグメントで使う。dFdx/dFdy/fwidth は float ベクトルの局所変数・式・swizzle に対応。textureGrad の RGBA8 は LOD 0。 [SDK の関数表](glsl-noise-library.md)。 | [C#](#example-56) |
| `#include <common>` | `ShaderGlslCompiler.CompileMaterial` | 組み込みの固定パスは #include "llmge/noise-v1.glsl"。 [SDK の関数表](glsl-noise-library.md)。 | [C#](#example-57) |
| **Import and animation** | | | |
| `GLTFLoader` | `GameAssetCollection.Gltf / GltfSceneAsset.Declare / GltfSceneImporter.ImportFile / GltfRenderBinding.Register` | game-three の GLTFLoader は骨・モーフと重みのアニメーションを読み込む。頂点、index、組込み画像、キー、Scene 文書と JSON は入力・メモリ予算と実機の容量で検査する。glTF 2.0 / GLB2。Windows Forward の既定で基本色・MR・法線・AO・発光、MASK・BLEND、UV0 の変換、発光の強さ、両面、KHR_materials_unlit、KHR_materials_ior、KHR_materials_specular、clearcoat、transmission、volume、sheen、anisotropy、iridescence の係数と対応マップを使う。未対応の必須拡張、UV1 以降は診断。Skeleton の SetupScene から draw.Gltf で宣言し、素材の保存で差し替えられる。[例](../examples/skeleton-asset-reload/README.md)。 | [C#](#example-58) |
| `AnimationMixer / SkinnedMesh` | `GltfAnimationMixer / GltfAnimatedInstance.Register / RegisterGpuSkinned / CpuSkinning` | game-three は THREE.AnimationMixer と THREE.SkinnedMesh を使い、4 influence と実機のパレット容量で検査する。この行は Engine.Gameplay.Scene の別 API。既定の CPU と明示の Vulkan GPU skinning は 32 joint、4 influence。同じ SkinDeviceBudget で 256 joint、8 influence。ApplyAnimations は最大8 action、ApplyAnimationLayers は関節 ID のマスクと加算レイヤーに対応。 | [C#](#example-59) |
| `SkinnedMesh GPU skinning` | `GltfAnimatedInstance.RegisterGpuSkinned / ForwardRenderer.InspectGpuSkinning` | Windows Vulkan で関節パレットから compute 変形する。色・影と、前回描画した姿勢を使う deferred deformation motion に対応。WebGPU と Scene Document への書き出しは対象外。 | [C#](#example-60) |
| **Texture and geometry** | | | |
| `TextureLoader (PNG / JPG / JPEG)` | `GameAssetCollection.Image / ImageAssetCooker / ImageAsset.ToTexture` | Windows で PNG/JPEG を RGBA8 に展開。既定は1,024 px/辺、ImageAssetCooker の明示予算では最大4,096 px/辺。色は sRGB、数値データは Data。mip 付き画像の GLSL texture() / texture2D() は暗黙 LOD。Skeleton の draw.Assets.Image は素材を内容ハッシュで再利用する。 | [C#](#example-61) |
| `LOD` | `RenderSceneLodGroup / RenderSceneLodCrossfadeState.Apply` | 距離閾値と任意の hysteresis を指定。Forward は RenderSceneLod.Apply 等で離散切替。作者のマイクロ秒時計による 2 mesh の ordered coverage crossfade は opaque Deferred 専用。deformation motion、生成 Geometry、Deferred の透明レイヤーとの併用は不可。 | [C#](#example-62) |
| `BufferGeometry.computeVertexNormals` | `RenderMeshNormals.Generate` | indexed triangle の面法線を頂点へ加算して正規化。硬い境界は頂点を分ける。 | [C#](#example-63) |
| `Points / PointsMaterial` | `GpuParticleEmitterAuthoring.BuildEmitter / GpuParticleEffectAuthoring.Build / GpuBillboardParticleAuthoring` | 骨組みでは `ISkeletonSceneComposition` で単一 emitter の数値 History と描画頂点を接続する。`SceneDraw.SetShaderValue` で発生時計を渡す。複数 emitter のカメラ向き四角形と加算合成は明示コンポジションの effect API を使う。 | [C#](#example-64) |
| `PointsMaterial AdditiveBlending` | `GpuParticleEffectOptions.Blend / GpuParticleEffectAuthoring.Material / ForwardMaterialBlend.Additive` | Windows Forward。共有効果の色に coverage を掛けて HDR に加算する。効果の Blend と描画材質の Blend を揃える。加算ではソートを省略する。 | [C#](#example-65) |
| `Line / LineBasicMaterial (ribbon)` | `RenderLineDefinition.CreateMesh / Material` | CPU が世界幅の indexed ribbon を作る。View alignment は camera を明示して再生成する。既定 1,024 点。大きな mesh には RenderLineOptions.DeviceBudget と DeviceBudget のシーンが必要。 | [C#](#example-66) |
| **Environment and post** | | | |
| `scene.environment / PMREMGenerator / CubeTexture` | `RenderSceneFrame.WithEnvironment / EnvironmentLighting.Cook / TextureCubeAsset / MaterialEnvironment.Radiance` | Windows HDR Forward の標準材質と C# 材質 graph で、GGX の多重散乱と粗さに応じた mip を使う。graph は EnvironmentCookResult を渡す Radiance overload で選ぶ。256 面には明示 DeviceBudget が必要。Skeleton の SetupScene で draw.Environment と draw.EnvironmentBackground を設定し、変更時は UpdateScene で更新する。[例](../examples/skeleton-asset-reload/README.md)。 | [C#](#example-67) |
| `RGBELoader / HDRLoader` | `GameAssetCollection.Hdr / EnvironmentImageCooker.Load` | Radiance RGBE/RLE を線形 RGB に読む。EnvironmentImageCooker.Load は PNG/JPEG も sRGB から線形へ変換する。Skeleton の draw.Assets.Hdr は Radiance HDR を Cook してキャッシュし、開発 session で保存時に差し替える。[例](../examples/skeleton-asset-reload/README.md)。 | [C#](#example-68) |
| `EquirectangularReflectionMapping` | `EnvironmentImage.ToCube` | 北極から南極へ並ぶ 2:1 の線形画像を Vulkan 向きの cube へ変換。 | [C#](#example-69) |
| `scene.background (image / cube)` | `ForwardEnvironmentBackground / RenderSceneFrame.WithEnvironment` | equirect を cube に変換し、HDR Forward の最遠深度の画素に描く。大気背景との併用は拒否。 | [C#](#example-70) |
| `backgroundBlurriness` | `ForwardEnvironmentBackground.Blurriness` | 0〜1 で GGX mip を補間。 | [C#](#example-71) |
| `backgroundIntensity` | `ForwardEnvironmentBackground.Intensity` | 背景の線形 HDR に乗算。 | [C#](#example-72) |
| `backgroundRotation` | `ForwardEnvironmentBackground.WorldToEnvironmentYaw` | 縦軸の world-to-environment yaw をラジアン指定。 | [C#](#example-73) |
| `environmentIntensity` | `ForwardEnvironment.Intensity` | 全標準材質の IBL 強度。既存 Ambient は加算。 | [C#](#example-74) |
| `environmentRotation` | `ForwardEnvironment.WorldToEnvironmentYaw` | 縦軸の world-to-environment yaw をラジアン指定。 | [C#](#example-75) |
| `envMapIntensity` | `ForwardMaterial.EnvironmentIntensity` | 材質ごとに場面の環境光へ乗算。既定 1。 | [C#](#example-76) |
| `EXRLoader` | `無し` | EXR は ENVIRONMENT_EXR_UNSUPPORTED で拒否。 計画 G1。 | [詳細](#example-77) |
| `RoomEnvironment` | `EnvironmentLighting.Cook` | 3D 部屋の既製レシピは無し。例で生成する studio 風 HDR と場面 IBL で制作できる。 | [C#](#example-79) |
| `samplerCube` | `ShaderGlslCompiler.BindCube / RenderShaderBuilder.Cube` | Windows Forward 材質の fragment で線形 HDR cube を読む。texture は暗黙 LOD。vertex、textureProj、textureGrad は診断で拒否。 | [C#](#example-80) |
| `textureLod (samplerCube)` | `ShaderGlslCompiler.CompileMaterial / BindCube` | 方向 vec3 と明示 float LOD で cube を読む。GLSL 材質は発光出力。作例は Fresnel で混合する。 | [C#](#example-81) |
| `CubeTexture (scene environment in GLSL)` | `RenderShaderBuilder.GlslMaterial` | 場面に指定した ForwardEnvironment を渡し、鏡面・拡散の cube、鏡面 mip 数、強度、yaw を固定名で読む。 | [C#](#example-82) |
| `CubeCamera.update / WebGLCubeRenderTarget.texture` | `RenderCubeCapture` | 6 面を GPU で取得。game-three は setSize 後に同じフレームで update すると、全 6 面と mip を更新する。寸法が同じなら取得を省いて直前のキューブを保持できる。 | [C#](#example-83) |
| `CubeCamera / WebGLCubeRenderTarget` | `RenderCubeCapture / RenderViews.ForCube / ForwardRenderer.InspectRenderCube` | 6面を線形 HDR の GPU cube に描く。CubeCamera.update は Update に対応し、CaptureIfMissing で初回だけ撮影して保持できる。名前付き samplerCube は主ビューの opaqueColor・opaqueViewDepth と併用できる。透過パスに必要な他の材質は cube の Layers から外す。従来の既定は 128 までの 2 のべき乗。DeviceBudget では実機の cube 寸法とメモリで決める。CPU の分割撮影には DynamicProbeUpdateJob を使う。 | [C#](#example-84) |
| `PMREMGenerator.fromScene` | `ForwardEnvironment.FromScene / RenderCubePrefilter` | game-three の PMREMGenerator に fromScene はない。場面の撮影には CubeCamera.update を使う。下層では同じフレームの撮影から GPU で GGX の mip と拡散光を作り、標準材質の環境光として読む。CPU の EnvironmentLighting.Cook も利用できる。 | [C#](#example-85) |
| `setPixelRatio / renderer.setSize / drawingBufferSize` | `RenderPipelineSettings.RenderWidth / RenderHeight / OutputWidth / OutputHeight / RenderSpatialUpscale` | 描画と出力の pixel 数を別々に指定。Bilinear・EdgeAware・FSR1・NIS の明示空間拡大は GPU presentation 専用。Windows の骨組みは window resize に追従し、pixel ratio に相当する内部倍率は AuthorRenderScale で指定する。出力の最大寸法と必要な確保量は Vulkan device・surface と予算で検査する。 | [C#](#example-86) |
| `3D label / CSS2DObject / SDF text` | `WindowsTextRasterizer.Cook / RenderShaderBuilder.BuildPremultipliedSurface` | Windows の文字を bitmap alpha coverage として 3D quad に貼る。遠近に合わせて必要な解像度を指定する。SDF／MSDF は未提供。 | [C#](#example-87) |
| `TextGeometry / Text3D` | `WindowsTextRasterizer.Extrude / TextExtrudeOptions` | Windows DirectWrite のインストール済みフォントを整形し、字形の輪郭と穴を通常の ForwardMesh にする。size・depth・bevel をワールド単位で指定する。 | [C#](#example-88) |
| `UnrealBloomPass (multi-scale)` | `MultiScaleBloomAuthoring.Build` | tone map 前の HDR で閾値・強度・狭い／広い半径を指定する additive bloom。骨組みの GLSL Color pass に汎用の半解像度指定はない。個別の downsample／blur は、型付き Compute で SceneColor から RenderBufferExtent.RenderLevel(1) の作業バッファへ縮小し、blur 後に Color pass で原寸へ合成する。Bloom ならこの公開 composition を使う。 | [C#](#example-89) |
| **Light and shadow** | | | |
| `HemisphereLight` | `RenderHemisphereLight / ForwardSceneLighting` | Windows Forward。空と地面の線形 RGB を法線方向で混ぜる。既定の軸はワールドの +Y。Ambient と環境光を併用できる。 | [C#](#example-90) |
| `RectAreaLight` | `RenderRectAreaLight / ForwardSceneLighting` | Windows Vulkan Forward の標準材質、clearcoat、PBR lit GLSL に、片面の矩形光を LTC で積分する。game-three の灯数は場面入力と GPU のストレージバッファ容量で決まる。影と発光板の表示は別途。 | [C#](#example-91) |
| `PointLight.shadow / SpotLight.shadow` | `ForwardLightShadow` | Windows Forward。点光源は6面、spot は透視1面、平行光は正射影1面。game-three の合計面数は GPU の画像配列レイヤー数と空きメモリで決まる。 | [C#](#example-92) |
| `PCFShadowMap / PCFSoftShadowMap / DirectionalLight.shadow.camera` | `ForwardLightShadow.Directional / ForwardLightShadow.Filter` | Windows Forward の平行・点・spot。平行光は中心と半径で正射影の6面を設定でき、既定で X/Y を texel に丸める。r187 と同様に PCFSoft は PCF の別名。フィルター半径は0〜8 texel。 | [C#](#example-93) |
| **Unavailable: lighting and material** | | | |
| `VSMShadowMap` | `無し` | Variance 指定は FORWARD_LOCAL_SHADOW_VSM_UNSUPPORTED。深度のモーメントと blurSamples のパスは未対応。 計画 G9。 | [詳細](#example-94) |
| `PCSS` | `無し` | 遮蔽物までの距離に応じて半影を変える blocker search は未対応。 計画 G9。 | [詳細](#example-95) |
| **Light and shadow** | | | |
| `SpotLight.map / spot cookie` | `ForwardSceneLighting.SpotCookies` | 影と同じ spot 投影で RGBA8 画像の線形 RGB を照度に乗算する。影なしでも使用可能。Windows Forward。 | [C#](#example-96) |
| **Material** | | | |
| `flatShading / MeshMatcapMaterial / MeshNormalMaterial / MeshDepthMaterial` | `GlslInputs.FlatMaterial / ForwardUnlitMaterials.Matcap / ForwardUnlitMaterials.Normal / ForwardUnlitMaterials.Depth` | Windows Forward。面法線はワールド位置の偏微分。Normal はビュー法線、Depth は BasicDepthPacking の階調、Matcap はビュー基準の円板を使う。 | [C#](#example-97) |
| `MeshPhysicalMaterial.transmission / KHR_materials_volume` | `ForwardPbrMaps.Transmission / ForwardTransmission` | Windows 単一 View の HDR Forward。不透明 HDR 色の mip を線形補間し、IOR・ローカル厚さ・Beer–Lambert 吸収を適用。glTF の transmission・volume の係数とマップを読める。 | [C#](#example-98) |
| `MeshPhysicalMaterial.sheen / KHR_materials_sheen` | `ForwardPbrMaps.Sheen / ForwardSheen` | Windows Forward の布用 Charlie ローブ。色の sRGB RGB と粗さ画像の A、環境光と複数光源を使用。glTF の既定アダプターから選べる。 | [C#](#example-99) |
| `MeshPhysicalMaterial.anisotropy / KHR_materials_anisotropy` | `ForwardPbrMaps.Anisotropy / ForwardAnisotropy` | Windows Forward の異方性 GGX。強さ、ラジアンの回転、方向 RG と強さ B の Data マップを使う。接線が無い場合は UV0 の微分から基底を作る。 | [C#](#example-100) |
| `MeshPhysicalMaterial.iridescence / KHR_materials_iridescence` | `ForwardPbrMaps.Iridescence / ForwardIridescence` | Windows Forward の薄膜干渉。屈折率、厚さ範囲（nm）、強さの R と厚さの G の Data マップを使う。 | [C#](#example-101) |
| `MeshPhysicalMaterial.clearcoat` | `ForwardPbrMaps.Clearcoat / ForwardClearcoat` | Windows Forward の二層 GGX。量 R、粗さ G、独立した法線 RGB の Data マップを指定できる。 | [C#](#example-102) |
| `MeshLambertMaterial / MeshPhongMaterial / MeshToonMaterial` | `ForwardClassicMaterials.Lambert / Phong / Toon` | Windows HDR の不透明 Surface。平行・点・spot・半球光、影、線形ベース画像、材質別の霧を共有する。Phong は鏡面色と shininess、Toon は1行の gradientMap を指定できる。 | [C#](#example-103) |
| **Shader** | | | |
| `ShaderMaterial lighting / lit GLSL` | `ShaderGlslCompiler.CompileLitMaterial / CompileLitPhysicalMaterial` | 名前付き HDR Forward 材質に標準の光源・影・HDR 環境光を適用。骨組みの ISkeletonMaterialPrograms では場面光・局所影の変種を自動 Cook。DeviceBudget と FinalOutput を材質ごとに選択可能。物理出力ではクリアコート、IOR と鏡面反射、異方性、薄膜干渉、sheen を出力できる。 | [C#](#example-104) |
| **Unavailable: lighting and material** | | | |
| `lit translucent GLSL` | `無し` | 標準 Forward 照明を自動適用する GLSL 材質の対象は不透明と二値マスク。半透明は CompileTranslucentMaterial で発光と不透明度を指定する。 計画 G2。 | [詳細](#example-105) |
| **Geometry** | | | |
| `InstancedMesh / InstancedMesh.setColorAt / InstancedBufferAttribute` | `RenderSceneBuilder.AddInstances / ForwardInstance.InstanceColor / ForwardInstance.InstanceAttributes / ForwardAttribute / ShaderGraphBuilder.InstanceAttribute / ShaderGlslCompiler.BindInstanceAttribute / RenderSceneFrame.WithShadowInstanceMerging` | 毎フレーム位置が変わる行は SetupScene で AddInstances を一度呼び、UpdateScene で SetInstanceTransforms に変更範囲を渡す。行列・線形 RGB・名前付きストリームを使える。既定は4,096個で、DeviceBudget は明示予算に従う。互換入口 Describe では draw.InstancedMesh でフレームごとに宣言できる。WithShadowInstanceMerging() は影マップごとに mesh・材質・面向きでまとめる。 | [C#](#example-107) |
| `morphTarget / morphAttributes / morphTargetInfluences / morphTargetDictionary` | `GltfAnimatedInstance.SetMorphWeight / SetMorphWeights / RenderGpuMorph` | glTF の相対 POSITION・NORMAL・TANGENT を Windows Vulkan の compute で適用し、併用時はスキニングより先に計算する。ノード単位の名前・ウェイト、ミキサー、影に対応。下層の glTF importer は既定 8、明示の MorphDeviceBudget で 64。game-three は変位とウェイトのバイト数、GPU の storage 上限で検査する。WebGPU、Scene Document、Forward の変形 motion は対象外。 | [C#](#example-108) |
| `CylinderGeometry / ConeGeometry / TorusGeometry / RingGeometry / LatheGeometry / ExtrudeGeometry / TubeGeometry` | `PrimitiveFactory.Cylinder / Cone / Torus / Ring / Lathe / Extrude / Tube` | 角度はラジアン、UV は左上原点。Extrude は XY の輪郭と穴を +Z に押し出す。Tube は点列または曲線を取る。 | [C#](#example-109) |
| `CircleGeometry` | `PrimitiveFactory.Circle` | XY 平面の円板。正面は +Z。角度と分割を指定できる。 | [C#](#example-110) |
| `CapsuleGeometry` | `PrimitiveFactory.Capsule` | float 版の height は直線部分。既存の Fix64 版は全高を取る。 | [C#](#example-111) |
| `IcosahedronGeometry / OctahedronGeometry / DodecahedronGeometry / TetrahedronGeometry` | `PrimitiveFactory.Icosahedron / Octahedron / Dodecahedron / Tetrahedron` | detail 0 は平坦な法線、detail 1 以上は半径上に再投影した法線。 | [C#](#example-112) |
| **Texture and geometry** | | | |
| `Line2 / LineSegments / LineLoop` | `RenderLineDefinition.CreatePixelMesh` | 指定 viewport の pixel 幅で三角形を生成。disconnected は点の組を描き、Loop は点列を閉じる。継ぎ目は独立した butt 端。 | [C#](#example-113) |
| `LineDashedMaterial / dashSize / gapSize` | `RenderLineOptions.Dash` | 世界距離で描く破線。加算または premultiplied の ribbon 材質で使用。 | [C#](#example-114) |
| `Sprite / SpriteMaterial` | `ForwardGeometry.Sprite` | 指定 camera を向く一枚の quad。回転と sizeAttenuation を指定し、カメラ移動時は作者が mesh を再生成する。材質は既存の unlit を指定。 | [C#](#example-115) |
| **Environment and post** | | | |
| `SSR / SSRPass` | `ForwardScreenSpaceReflection.Add / SkeletonPostSettings.ScreenSpaceReflection` | 色・深度・法線・粗さから同じ視点で反射を探索し、HDR に加算。ReflectionOnly は反射の寄与だけ出す。Windows Forward。 | [C#](#example-116) |
| **Draw state** | | | |
| `depthWrite / depthTest / depthFunc / polygonOffset` | `ForwardRasterState.DepthWrite / DepthTest / DepthCompare / PolygonOffset` | Windows Forward。材質で深度比較と書き込みを選ぶ。深度テストが無効なら書き込みも停止する。 | [C#](#example-117) |
| `material.clippingPlanes / clipShadows / localClippingEnabled` | `ForwardMaterial.ClippingPlanes / ForwardMaterial.ClipShadows` | Windows Forward。world 空間の Plane（法線と定数。dot(normal, p) + D >= 0 の側を残す、THREE.Plane と同じ）を材質ごとに 8 枚まで。RenderSceneBuilder が frame を作る時に CPU で三角形を切るので、標準・PBR・GLSL の材質、追加ビュー・cube・影のどれにも同じ切り口が出る。localClippingEnabled は不要。影を落とす instance では ClipShadows = true が要る（false は MATERIAL_CLIPPING_SHADOW）。断面の内側を見せるには RasterState の Side = ForwardSide.Double。GPU で動く形（skinning・morph・GLSL の頂点 program）は MATERIAL_CLIPPING_DEFORMATION か MATERIAL_CLIPPING_VERTEX_PROGRAM で拒否し、GLSL では fragment の discard を案内する。形・位置・平面が変わると、その instance の形を切り直す。 | [C#](#example-119) |
| `material.clipIntersection` | `ForwardMaterial.ClipIntersection` | Windows Forward。true では、材質の全ての平面の外側にある部分だけを消す（Three.js と同じ）。false（既定）は、どれか 1 枚の外側なら消す。 | [C#](#example-120) |
| `renderer.clippingPlanes` | `RenderSceneBuilder.SetClippingPlanes` | Windows Forward。場面の全 mesh を切る world 空間の平面（8 枚まで）。骨組みでは draw.Builder.SetClippingPlanes。設定は次に設定し直すまで残る。Three.js は renderer.clippingPlanes で影の map を切らないが、この engine は形を切るので影も切れる。影を落とす instance があれば clipShadows: true でそれを選ぶ（無ければ SCENE_CLIPPING_SHADOW）。粒子・線・文字・UI は切らない。 | [C#](#example-121) |
| `DecalGeometry` | `ForwardGeometry.Decal` | Windows Forward。Three.js と同じく、mesh を位置・向き・大きさの箱で切り、箱の X/Y 面への投影を UV にした world 空間の形を返す（Matrix4x4.Identity で置く）。箱は local の -Z 方向を見る。箱の中の裏向きの面も残る。箱が外れると null。材質は普通の Forward の材質で、z-fighting は ForwardRasterState.PolygonOffset（Three.js polygonOffset）で避ける。骨組みの既定（LDR）では半透明の標準材質が使えないので、AlphaCutoff（Three.js alphaTest）と PbrMaps = new() で切り抜く。GPU で動く形（skinning・morph）は DECAL_GEOMETRY で拒否。 | [C#](#example-122) |
| `material.stencilWrite / stencilFunc / stencilRef / stencilZPass` | `ForwardRasterState.StencilWrite / ForwardRasterState.StencilFunc / ForwardRasterState.StencilRef / ForwardRasterState.StencilZPass` | Windows Forward の主ビュー。Three.js と同じく StencilWrite = true の時だけ stencil の比較と操作を行う（ほかの値だけを指定すると MATERIAL_STENCIL_STATE）。StencilFuncMask・StencilWriteMask（null は 0xFF）、StencilFail・StencilZFail・StencilZPass、比較は ForwardStencilFunc、操作は ForwardStencilOp（Increment/Decrement は飽和、Wrap は循環）。描く順は renderOrder（ForwardInstance.RenderOrder、骨組みの draw.Mesh の renderOrder）。renderer に stencil が要る（RenderPipelineSettings.Stencil、骨組みは skeleton-render-profile.txt の hdr-forward stencil、無ければ MATERIAL_STENCIL_BUFFER_REQUIRED）。追加ビュー・cube・Deferred・MSAA と、場面を読む材質がある時の半透明材質からの書き込みは拒否する。 | [C#](#example-123) |
| `material.colorWrite` | `ForwardRasterState.ColorWrite` | Windows Forward。false では色・object id・面のデータを書かず、深度と stencil だけを設定どおりに書く。影の pass では無視する（Three.js と同じ）。 | [C#](#example-124) |
| `new WebGLRenderer({ stencil: true })` | `RenderPipelineSettings.Stencil` | Windows Forward の主ビューに 8 bit の stencil を持たせ、毎 frame 0 で消す。深度は D32_SFLOAT_S8_UINT になる（false では元の形式のまま）。骨組みは skeleton-render-profile.txt に hdr-forward stencil と書く（author shader の経路は AuthorShaderComposition.Stencil）。MSAA とは同時に使えない（FORWARD_STENCIL_MSAA_UNSUPPORTED）。 | [C#](#example-125) |
| `wireframe / WireframeGeometry` | `ForwardRasterState.Wireframe` | Windows Forward。三角形の辺を 1 px で描画。独立した WireframeGeometry と幅の指定は未対応。 | [C#](#example-126) |
| **Shader** | | | |
| `flat varying` | `ShaderGlslVarying.Flat` | Windows Forward のリンク済み GLSL。頂点・断片で flat を揃える。float と vec2/3/4 を先頭頂点の値で描く。 | [C#](#example-127) |
| `alphaTest / discard + castShadow` | `ShaderGlslCompiler.CompileLitMaterial / ShadowDepthMode` | 通常の GLSL 材質で discard を書き、インスタンスの castShadow を有効にする。Coverage は depth 版で coverage と必要な頂点出力だけを評価する。新しいバイナリ骨組みは CoverageProjectedMip も選ぶ。光源の mip で穴の縁が変化する。 | [C#](#example-128) |
| **Renderer** | | | |
| `MSAA / WebGLRenderTarget.samples` | `RenderPipelineSettings.Msaa / RenderMsaaSamples` | Windows Forward の主ビューには2・4・8サンプル。追加の 2D ビューは対応する MSAA を個別指定できる。RenderCubeCapture は1サンプルで描く。Three の画面を共有するカメラは最後にまとめて解決する。HDR 色は線形平均、参照する深度・ID・材質ガイドは sample 0。 [AA の費用と比較方法](render-performance.md#antialiasing-cost)。 | [C#](#example-129) |
| **Post-processing** | | | |
| `TAARenderPass` | `RenderTargetProfile.WindowsForwardTaa / RenderAuthoringComposer.TemporalAntialiasing / SkeletonPostSettings.TemporalAntialiasing` | Windows Forward の主カメラは Halton 8 jitter、剛体とカメラの再投影、深度と近傍で制限した HDR 履歴を使う。RenderViews と主レイヤーを併用でき、追加ビューは未 jitter で描く。PreserveOnValueChange では材質・post の時間と照明値を毎フレーム変えても TAA 履歴が続く。骨組みで TAA を選ぶと既定で保持する。保持済みの主ビュー選別は非ジッター投影を使い、変形のない行の motion を再利用する。細かい葉の静止画では MSAA＋alpha-to-coverage も比較する。 [AA の費用と比較方法](render-performance.md#antialiasing-cost)。 | [C#](#example-130) |
| **Unavailable: post and target** | | | |
| `SMAAPass` | `無し` | smaa-v1 の必須要求は TARGET_REQUIREMENT_UNSATISFIED。Windows Forward では FXAA、MSAA または TAA を選べる。 計画 G8。 | [詳細](#example-131) |
| **Post-processing** | | | |
| `SSAOPass` | `SkeletonPostSettings.AmbientOcclusion / RenderAuthoringComposer.AmbientOcclusion` | 骨組みの PostSettings では既定で DepthReconstruction を使い、Windows Vulkan Forward の主ビューの不透明深度から法線を復元する。作者の GLSL・ShaderGraph 材質、保持集合、頂点色、インスタンス色、作者の頂点変形を扱う。不透明材質は深度テストと書き込みが必要。半透明は深度へ寄与しない。反射・霧・トーンマップ前の HDR 色に乗算する。直接追加する場合の既定は従来の SceneGuide で、作者の lit GLSL 材質と併用できない。NormalSource と半径・強さ・全／半解像度を指定できる。骨組みの SSAO は MSAA・Deferred・WebGPU に未対応。 | [C#](#example-132) |
| **Unavailable: post and target** | | | |
| `GTAOPass` | `無し` | FORWARD_GTAO_UNSUPPORTED。画面空間 AO には骨組みの SkeletonPostSettings.AmbientOcclusion で SSAO を選べる。 計画 G8。 | [詳細](#example-133) |
| **Post-processing** | | | |
| `BokehPass / DepthOfField` | `ForwardLensEffects.Bokeh / RenderAuthoringComposer.Bokeh` | r187 と同じ 41 タップと focus・aperture・maxblur の意味。Windows Forward の主カメラ深度を使う。 | [C#](#example-134) |
| `OutlinePass` | `ForwardSelectionOutline / RenderAuthoringComposer.SelectionOutline` | 選択した ID を同じカメラの別 Forward ビューに描き、深度の mask から外側の輪郭と遮蔽色を合成する。太さ、強さ、脈動を指定できる。 | [C#](#example-135) |
| `LUTPass / LUTCubeLoader` | `ForwardColorLut / ColorLut.Cook / RenderAuthoringComposer.ColorLut` | 3D の .cube を Cook し、Texture3DAsset または縦並びの 2D で同じ線形補間を行う。DOMAIN_MIN・DOMAIN_MAX を適用する。 | [C#](#example-136) |
| `MotionBlurPass` | `ForwardLensEffects.MotionBlur / RenderAuthoringComposer.MotionBlur` | Windows Forward の剛体・カメラの動きで HDR 色を採取する。TAA を使う場合はその後に合成する。 | [C#](#example-137) |
| `vignette / chromatic aberration / film grain` | `GlslInputs.ScreenPost` | GLSL の作者パスで画面 UV と iChannel0 を処理する。HDR または表示 sRGB の入力を選べる。 | [C#](#example-138) |
| **Render views** | | | |
| `WebGLRenderTarget / setRenderTarget / layers` | `RenderView2D / RenderViews / RenderSceneFrame.WithViews / ForwardRenderer.InspectRenderViews` | Windows HDR Forward の同一フレームで、宣言順に別カメラの線形色・深度を生成する。標準の色マップ、GLSL と後処理から接続できる。主カメラのマップを共有し、主ビューの TAA と独立した投影で描く。 | [C#](#example-139) |
| **Post and target** | | | |
| `raster MRT / WebGLMultipleRenderTargets` | `ShaderGlslCompiler.CompileMaterial / CompileLitMaterial / BindRasterOutput / ColorPipelineBuilder.RasterOutput` | Windows Vulkan の主ビューで、不透明材質の location 0〜3 に対応。追加ターゲットは場面に名前と形式を宣言する。 | [C#](#example-140) |
| `Compute MRT / layout(location)` | `ShaderGlslCompiler.CompilePassOutputs / RenderShaderBuilder.BuildGlslPassOutputs / RenderAuthoringComposer.ComputeOutputs` | Windows Vulkan 数値 Compute の同寸 RGBA32F 2〜4出力。一回の dispatch。材質の raster MRT とは別の入口。 | [C#](#example-141) |
| `gl_FragDepth` | `ShaderGlslCompiler.CompileMaterial / CompileLitMaterial` | Windows Vulkan Forward の不透明材質。デバイス深度0〜1を書き、未代入分岐はraster深度。Deferred、translucent、WebGPU、discard併用は未対応。 | [C#](#example-142) |
| `GPUComputationRenderer / compute() substeps` | `RenderAuthoringComposer.ComputeGlslSteps` | Windows Vulkan の GLSL 数値 History を1フレームに1〜8回進める。各dispatchと中間targetは既存予算に計上。 [渓流の骨組み作例](../examples/skeleton-stream-techniques/README.md)。 | [C#](#example-143) |
| **Texture and geometry** | | | |
| `texture.needsUpdate / texture.addUpdateRange` | `ForwardRenderer.UploadTextureRgba8` | Windows Vulkan Forward。描画済み材質の単一 mip RGBA8 ベースマップまたは GLSL sampler に、全体または密に並んだ矩形の画素を同期転送する。色空間と sampler は初期宣言から継承する。 | [C#](#example-144) |
| `VideoTexture` | `MediaFoundationVideo / ForwardRenderer.UploadTextureRgba8` | game-three の `THREE.VideoTexture` は CS0619／THREE_VIDEO_UNSUPPORTED で代わりを示す。 Windows Vulkan Forward。Media Foundation がローカル動画を RGBA8 へデコード。再生・一時停止・停止・ループ・シークに対応し、ゲームの時計で進める。標準ベースマップと GLSL sampler2D に同期転送する。音声なし。 | [C#](#example-145) |
| `KTX2Loader / KTX2 / BasisTextureLoader` | `CompressedTextureImporter / Texture2DAsset.FromBlockCompressed` | game-three の `KTX2Loader` は CS0619／THREE_KTX2_UNSUPPORTED（PNG と TextureLoader）。 Windows Forward で非 supercompression の KTX2 と DDS の BC1/3/4/5/7 を GPU でサンプルする。Basis Universal・Zstandard は診断。glTF の optional Basis は PNG/JPEG fallback の使用を Diagnostics に出す。 | [C#](#example-146) |
| `DataArrayTexture / Data3DTexture / sampler2DArray / sampler3D` | `Texture2DArrayAsset / Texture3DAsset / RenderShaderBuilder.BindGlslDataTexture` | game-three では `new THREE.Data3DTexture(data, w, h, d)`／`new THREE.DataArrayTexture(data, w, h, layers)`（byte[] か float[]、RGBAFormat か RedFormat、needsUpdate）を ShaderMaterial の uniform にして sampler3D／sampler2DArray で読む（mip 1 段）。 線形 RGBA32F の CPU data と供給済み mip。層別補間と3D三線形、明示LOD、texelFetch、textureSize。Windows Vulkan 数値資源。書き込み可能な layered image・暗黙 LOD は未対応。 | [C#](#example-147) |
| `Texture mip selection / minFilter` | `ShaderGraphBuilder.SampleImage / TextureSampler` | RGBA8 の暗黙 LOD は Windows Forward 材質フラグメントで選択。TextureMipFilter.None は LOD 0。明示の textureLod と Sample は引き続き指定した段を読む。 | [C#](#example-148) |
| `Texture.anisotropy / getMaxAnisotropy` | `TextureSampler.Anisotropy / RenderDeviceCapabilities.MaxTextureAnisotropy` | Windows Forward の画像サンプラーで 1〜16、既定 1。選択デバイスの上限を超える値は診断で拒否する。 | [C#](#example-149) |
| **Material** | | | |
| `MeshStandardMaterial.roughnessMap / metalnessMap` | `ForwardPbrMaps.MetallicRoughness` | Windows Forward。線形 RGBA の G が粗さ、B が金属度。別々の画像は該当チャンネルを1枚へ詰める。 | [C#](#example-150) |
| `MeshStandardMaterial.aoMap` | `ForwardPbrMaps.Occlusion / OcclusionStrength` | 線形画像の R と強さで Windows Forward の間接光を調節する。 | [C#](#example-151) |
| `Texture.offset / repeat / rotation / center` | `TextureUvTransform / ForwardPbrMaps.BaseTransform` | 同じ画像原点・均一 repeat なら rotation を同じ符号で渡し、offset に center − A×center を足す。A は拡大・回転部分。通常の Three.js Texture は軸別 repeat と回転の順が異なるので、その組合せは作例の式で UV または GLSL に適用する。KHR_texture_transform は scale→回転→offset を直接指定する。 | [C#](#example-152) |
| `MeshStandardMaterial.alphaMap / alphaTest / transparent` | `ForwardMaterial.AlphaCutoff / Blend` | alphaMap の G を基本色画像の A に掛けて詰める。色係数の A と画像の A の積を AlphaCutoff または AlphaBlend に渡す。作者の premultiplied GLSL でも BindShadow と shadowVisibility で受光できる。 | [C#](#example-153) |
| `BufferGeometry.computeTangents / computeMikkTSpaceTangents` | `RenderMeshTangents.GenerateMikkTSpace / ForwardMesh.Tangents` | XYZ と鏡像の符号 W を UV0 と三角形から構築する。接線が異なる頂点を分割する。Windows Forward の標準マップで使用する。 | [C#](#example-154) |
| **Renderer** | | | |
| `Reflector` | `RenderPlanarReflector.View / TextureProjection / RenderViewExtent.Fixed / RelativeToOutput` | game-three では `Engine.Three.Addons.Reflector`（textureWidth／textureHeight／clipBias／color）。 同一フレームの追加ビューを平面で反転し、斜めの近クリップ面と投影 UV を使う。反射テクスチャの幅と高さを Fixed(width, height)、出力に対する比率を RelativeToOutput(scale) で指定する。背面と画面外の判定は InspectRenderViews に出る。 [渓流の骨組み作例](../examples/skeleton-stream-techniques/README.md)。 必要なレイヤーと解像度に絞る。[反射の描画費用](render-performance.md#planar-reflection)。 | [C#](#example-155) |
| `setViewport / setScissor` | `RenderOutputView / RenderViews.ForOutput / ForwardRenderer.InspectOutputViews` | game-three（THREE）の WebGLRenderer には setViewport／setScissor が無い。下の型は RenderSceneBuilder 用で、ThreeScene からは使えない。THREE では窓と同じ大きさの target に描き、FullScreenQuad で合成する。左上原点のピクセル矩形と追加カメラを宣言順に描き、色・深度・ID を scissor で制限する。後処理設定は全画面共通で、UI は最後。 | [C#](#example-156) |
| **Shaders** | | | |
| `GLSL uint / floatBitsToUint` | `ShaderGlslCompiler.CompilePost / CompileMaterial / CompilePass / CompileVertex` | Windows Vulkan の型付き32 bit 整数、ベクトル、ビット演算、ビット列の再解釈。整数と浮動小数点の入力は GLSL 内で明示変換する。WebGPU には専用の診断が出る。 | [C#](#example-157) |
| `GLSL while / do / dynamic for` | `ShaderGlslCompiler.RuntimeLoopIterationLimit / CompilePass / CompilePost / CompileMaterial / CompileVertex` | Windows Vulkan の有界ランタイムループ。上限で本体を省いたときは engineLoopLimitReached で判別できる。WebGPU は未検証。 | [C#](#example-158) |
| `GLSL struct / arrays / mat4 / inverse` | `ShaderGlslCompiler.BindArray / BindMatrix / CompilePass` | 固定配列は16要素まで。定数添字の範囲外を拒否し、動的添字は端へ丸める。型付き値に分解するため uniform は所有済みの要素・列を接続する。 | [C#](#example-159) |
| **Authored stream techniques** | | | |
| `Triplanar / biplanar` | `ShaderGlslCompiler.CompileMaterial` | ワールド座標の上・横から繰り返しテクスチャを投影し、法線の重みで混ぜる。渓流作例は三面と数値テクスチャの mip を使う。岩に適用する例は [砂利と岩の焼き込み](../examples/skeleton-texture-bake/README.md)。 | [C#](#example-160) |
| `God rays / light shafts` | `GlslInputs.ScreenPass / ShaderGlslCompiler.BindShadow / ColorSampleBinding.ForwardDirectionalShadow` | Windows Vulkan Forward の半解像度ターゲットで主深度と太陽のカスケードを読む。作例は高窓から光が届く範囲の 20 ステップ積分、深度付きの分離ぼかしと拡大を GLSL で記述する。 | [C#](#example-161) |
| `Caustics` | `ColorPipelineBuilder.GlslTarget / Compute / MaterialField` | 周期的な集光模様を Compute で書き、Repeat の数値 sampler を地形へ渡す。 [渓流の骨組み作例](../examples/skeleton-stream-techniques/README.md)。 | [C#](#example-162) |
| **Light and shadow** | | | |
| `CSM / Cascaded Shadow Maps / SunLight` | `ForwardLightShadow.DirectionalCascades / RenderShadowCascadeFitting` | Windows Forward の skeleton で主 Camera の ViewDepth を明示分割。追加の view も同じ影を使う。 | [C#](#example-163) |
| **GLSL inputs** | | | |
| `ShaderMaterial.uniforms / ShaderPass.uniforms` | `SkeletonPostPass.Uniforms / AuthorShaderComposition.QueuePostShaderValue` | 骨組みの最終 post では GLSL と同じ名前・型を Bind し、SkeletonPostPass.Uniforms に初期値を与え、UpdateScene の SceneDraw.SetPostShaderValue で更新する。glslTime と glslResolution はホストが供給する。post の画像は PostTexture2D と SkeletonPostPass.Samples を組み合わせる。材質の sampler2D は [名前付き画像](render-diagnostics.md#material_texture_binding)を使う。 | [C#](#example-164) |
| `projectionMatrix * viewMatrix in a fragment shader` | `ShaderGlslCompiler.BindMaterialCameraProjection` | Windows Forward の材質で mat4 cameraViewProjection が描画中の view を参照する。GLSL の行列とベクトルの積でワールド座標を clip へ変換する。NDC の深度は 0〜1、上端の NDC y は -1。 | [C#](#example-165) |
| `OrthographicCamera / DepthTexture.compareFunction` | `RenderView2D` | 別カメラから深度を出力する。LessEqualCompare は sampler2DShadow で比較する。別カメラの深度で minFilter と magFilter を LinearFilter にすると、対応デバイスで比較結果を補間する。既定は nearest clamp。 | [C#](#example-166) |
| `WebGLRenderTarget.texture / DepthTexture in a later material` | `GlslInputs.Material / ShaderGlslCompiler.CompileTranslucentMaterial` | Windows HDR Forward の premultiplied 材質で opaqueColor と opaqueViewDepth を宣言すると、先に描いた不透明面を vScreenUv で読める。深度は device depth ではなく線形の view depth。比較には同じ単位の vViewDepth を使う。 | [C#](#example-167) |
| `GLSL refract / reflect` | `ShaderGlslCompiler.CompileMaterial` | GLSL の reflect と refract を使える。refract は入射・法線・屈折率の比を受け、全反射のときゼロベクトルを返す。 | [C#](#example-168) |
| **Light and shadow** | | | |
| `LightShadow.mapSize / bias for custom cascades` | `ForwardLightShadow.ProjectedDirectionalCascades` | Windows Forward では RenderShadowCascade ごとに正方形のサイズ、正射影行列、深度 bias、PCF 半径を指定できる。選択は主ビューの連続した線形深度区間。DepthBias は正値を受信深度から引く。normalBias は単一マップの ForwardLightShadow.NormalBias に対応する。 | [C#](#example-169) |
| `PCFSoftShadowMap / LightShadow.radius with cascades` | `ForwardLightShadow.DirectionalCascades / RenderShadowCascade.PcfRadius / RenderSceneFrame.WithColorShadowPcfRadiusLimit` | Windows Forward のカスケード影で、PCF 半径を 0〜4 texel から選ぶ。半径 r は (2r+1)×(2r+1) texel の箱で、Interpolated は端の texel を双線形で重み付けする。r=1 が従来の 3×3。比較サンプラーが有効なマップ内部では (2r+1)² 回の比較サンプリングを使う。主ビューと反射の色描画にだけ上限を設けるには WithColorShadowPcfRadiusLimit を使う。単一マップの RenderDirectionalShadow と WebGPU は 0 か 1（WebGPU は WEBGPU_SHADOW_ABI で拒否）。 | [C#](#example-170) |
| `LightShadow.autoUpdate / needsUpdate` | `RenderShadowCascade.Update / RenderShadowCascade.Revision` | Windows Forward のカスケード影で、段ごとに map を描く頻度を選ぶ。EveryFrame（既定）は毎 frame、Manual は Revision が変わるか投影・大きさが変わるまで前の map を使う（Three.js の shadow.autoUpdate = false と needsUpdate = true）。Manual は影を落とす物の変化を見ないので、物を動かしたら Revision を上げる。WhenChanged は投影・大きさ・宣言・影を落とす物（object id、mesh、変換）が同じと証明できる時だけ使い回し、頂点が動く物や作者の材質の program があれば毎回描く。遠い段だけ投影を数 m ごとに据え置けば、遠い段をたまにだけ描ける。ForwardRenderer.InspectLocalShadowUpdates と GPU profile が段ごとに reused か描いた理由を返す。Deferred・WebGPU・名前付きの影は RENDER_SHADOW_DRAW_OPTIONS_UNSUPPORTED。 | [C#](#example-171) |
| `sampler2DShadow / PCFShadowMap` | `RenderDirectionalShadow.WithComparisonSampler` | Windows Forward のカスケード影で、Interpolated の各 tap を比較つきの sampler（線形 filter、LESS_OR_EQUAL）で 1 命令ずつ読む。半径 r の (2r+1)² tap が、深度を 1 つずつ読む今の Interpolated と同じ重みになり、違いは sampler の重みの精度の分だけ（数値で 1 段階ほど）。既定ではない。map の端で 2×2 が map の外に出る tap は、今の読み方で読む。遠い段は pcfRadius 0 にすると 1 回の読み込みになる（Three.js で遠くを 1 回の shadow2D で読むのに当たる）。Interpolated 以外は RENDER_SHADOW_COMPARISON_FILTER、深度の線形 filter が使えない device は FORWARD_SHADOW_COMPARISON_UNSUPPORTED。 | [C#](#example-172) |
| `Cheaper shadow lookups while rendering a reflection` | `RenderView2D.ShadowPcfRadius` | Windows Forward で、追加のビュー（平面反射など）を描く間だけ、平行光のカスケード影の PCF 半径を 0〜4 texel に置き換える。0 は受信点ごとに 2×2 を 1 回読むだけになる。主ビューにはビュー指定がなく、null（既定）は各段の半径を使う。材質にも指定があれば、両方の値があるときは小さいほう、片方だけならその値を使う。Three.js では反射を描く前に材質の影の読み方を切り替える自作の分岐に当たる（例：uRefl で 1 回の shadow2D にする）。点光源・spot・単一 map の影は今の filter のまま。範囲外は RENDER_VIEW_SHADOW_PCF。 | [C#](#example-173) |
| `Cheaper shadow lookup in one material` | `ForwardMaterial.ShadowPcfRadius` | Windows Forward で平行光カスケード影の PCF 半径を材質単位で 0〜4 texel に設定する。名前付き lit GLSL を SelectedCascade で Cook し、葉に半径 0 を指定すると、選んだ段の比較サンプラーを 1 回読む。既存のソフトウェア補間とマップ端では Gather を使う。段の移行帯は 2 段を読む。ビューにも値があれば小さいほうを使い、両方が null なら各段の半径を使う。点光源・spot・単一 map は各フィルターを使う。範囲外は MATERIAL_SHADOW_PCF、Deferred と WebGPU は MATERIAL_SHADOW_PCF_UNSUPPORTED。 | [C#](#example-174) |
| `object.layers for shadow cascades` | `RetainedInstanceSet.Layers / RenderShadowCascade.Layers / RenderDirectionalShadow.WithInstanceLayers` | Windows Vulkan Forward では、保持集合の Layers を各段の Layers と照合する。影側の WithInstanceLayers の個別指定が優先され、どちらにも指定がなければ mask 1。集合の行は影ごとの個別指定 1,024 件の枠を消費しない。 | [C#](#example-175) |
| `ShadowMaterial` | `ForwardMaterial.Shadow` | game-three では `new THREE.ShadowMaterial({ color, opacity })`（mesh.receiveShadow = true、color・opacity は毎 frame 変えてよい）。 Windows HDR Forward。受けた影だけを描く透明な面（例：見えない床に物の影だけを落とす）。色は線形、alpha = opacity × (1 − 影)。影は影を持つ全ての光の可視度の積（Three.js の getShadowMask）で、影を持つ光が無ければ全く見えない。標準 PBR の面の AlphaBlend なので HDR Forward が要る（骨組みでは skeleton-render-profile.txt の hdr-forward、author shader、MSAA のどれか。既定の LDR では MATERIAL_ALPHA_FORMAT_UNSUPPORTED）。castShadow: false で置く。基本色・基本色画像の alpha・opacity だけを使う（ほかの map は MATERIAL_SHADOW_ONLY_MAPS）。WebGPU は TARGET_WEBGPU_SHADOW_MATERIAL_UNSUPPORTED。 | [C#](#example-176) |
| **Shader** | | | |
| `Changing a material uniform before rendering a view` | `RenderView2D.MaterialValues / GlslInputs.RenderViewValues` | Windows Forward で、追加のビュー（平面反射など）を描く間だけ材質が読む 4 つの値を、RenderView2D.MaterialValues で決める。GLSL 材質は uniform vec4 uRenderView で読み、主ビューと影の map では 0。別の名前で読むには Bind(name, GlslInputs.RenderViewValues(graph)) とする。Three.js で反射を描く前に material.uniforms.uRefl.value = 1 とする書き方に当たる。値で分岐すれば、選ばれない側の texture は読まれない。この入力を読む材質だけが 224 byte の frame を宣言し、他の材質の文は変わらない。ReceiveShadow=false の物は MATERIAL_RENDER_VIEW_RECEIVE_SHADOW、WebGPU は WEBGPU_MATERIAL_RENDER_VIEW_UNSUPPORTED。engine が計算する照明と影は、ビューごとには変わらない。 | [C#](#example-177) |
| `Material.alphaToCoverage` | `ForwardRasterState.AlphaToCoverage / ShaderGraphBuilder.BuildAlphaToCoverageSurface` | Windows HDR Forward の MSAA 主ビューで materialOpacity（または Surface の base color alpha）をカバレッジに変換する。閾値 0.5 の周囲を画面微分で平滑化し、1サンプルの追加ビューと影は閾値 0.5 で切る。WebGLRenderer に主ビューの深度先行描画は無い。game-skeleton と game-three の skeleton-depth-prepass.txt は Off が既定。Main を指定すると先行描画を有効にし、対応する切り抜きの Cook に同じ被覆率式を使う。ファイルが無い場合は Off。独自ホストは WithDepthPrepass で指定する。 | [C#](#example-178) |
| **Render targets** | | | |
| `HalfFloatType main render target` | `RenderPipelineSettings.HdrColor / RenderHdrColorFormat / ISkeletonHdrColor` | Windows Vulkan Forward の主 HDR 色とその MSAA 色を RGBA16F にする。既定は RGBA32F。GlslTarget の形式は個別に指定する。Deferred と WebGPU は RENDER_HDR_COLOR_FORMAT_UNSUPPORTED を返す。 | [C#](#example-179) |
| **Geometry** | | | |
| `InstancedMesh.setMatrixAt / instanceMatrix.needsUpdate / updateRange / frustumCulled / LOD` | `RenderSceneBuilder.SetInstanceTransforms / ReplaceRetainedInstances` | 固定集合は SetupScene の AddRetainedInstances で登録し、変わった集合だけ ReplaceRetainedInstances で置き換える。可動行は SetupScene で AddInstances を一度呼び、UpdateScene で SetInstanceTransforms に変更した連続範囲を渡す。主・反射・影が同じ行を参照する。 | [C#](#example-180) |
| **Render views** | | | |
| `Camera.layers / camera.layers.set / customDepthMaterial / shadow proxy LOD` | `RenderViews.WithMainLayers / RenderView2D.Layers / RetainedInstanceSet.Layers / RetainedInstanceSet.ShadowCaster` | Windows Vulkan Forward では、主ビューと追加ビューを集合のマスクで選べる。色側の個別指定が優先。ShadowCaster の登録済み名前付き材質と任意の代理メッシュは、影パスで頂点と discard を評価する。色パスは元のメッシュと材質を使う。WebGPU と点光源の cube 影は拒否する。 | [C#](#example-181) |
| **GLSL inputs** | | | |
| `CanvasTexture / ShaderMaterial.uniforms sampler2D` | `ShaderGraphBuilder.Texture2D / ShaderGlslCompiler.BindResource / MaterialProgramBinding` | Canvas の draw 結果に相当する RGBA8 をゲームが供給する。色には Srgb と LinearColor、数値には Data と None を選び、GLSL と結び付けに同じ名前を使う。標準の色 map は BaseTexture。[画像の結び付け](render-diagnostics.md#material_texture_binding)。 | [C#](#example-182) |
| **Camera and input** | | | |
| `OrthographicCamera` | `ForwardCamera.Orthographic / ForwardCamera.ViewProjection` | 正射影の `ViewProjection` と `Orthographic = true` を一緒に設定する。クリップ深度は 0〜1、Y は下向き。骨組みでは `SceneDraw.Camera` に渡す。 | [C#](#example-183) |
| `Raycaster` | `RenderScenePicker / PointerInput.Ray` | `RenderSceneFrame.CreatePicker().TryPick` は所有フレームの CPU メッシュに交差し、object ID と交点を返す。GPU 頂点変形や材質の alpha を評価する前の形を使う。ray だけなら `PointerInput.Ray` に正規化したポインターを渡す。 | [C#](#example-184) |
| **Terrain and vegetation** | | | |
| `MeshSurfaceSampler / scatter / pebbles` | `SurfaceScatter.Scatter / RetainedInstanceSet / RenderSceneBuilder.AddRetainedInstances` | 高さ場と三角形メッシュを面積で重み付けして CPU で抽選する。seed、個数または密度、配置間隔、マスク、寸法、法線合わせ、傾き、回転、埋める深さを指定し、保持インスタンス用の行列と接地 AO 用の足跡を受け取る。試行数・面数・出力数は明示予算を使う。 | [C#](#example-185) |
| `ImprovedNoise / TerrainGenerator` | `TerrainHeightfield / TerrainMeshBuilder.Patch / WorldTerrainHeightAuthoring.Bind / ColorPipelineBuilder.BindTerrainHeight` | mm 単位の CPU 高さを地形パッチに渡す。材質と post は `WorldTerrainHeightAuthoring.Bind` で同じ三角形を読み、骨組みの `ConfigurePost` では `colors.BindTerrainHeight` で同じ immutable Data texture を結ぶ。 | [C#](#example-186) |
| `InstancedMesh / wind grass` | `RenderGrassPopulation / RenderGrassWind` | 骨組みの `SceneDraw.GpuGrass` は GPU で地形に根を置き、同じ 64 Hz の風を色と影に使う。Deferred StandardHalf の主ビューと単一の方向光影を選ぶ。Forward、TAA、追加ビューでは CPU 散布を使う。 | [C#](#example-187) |
| **Local lighting and atmosphere** | | | |
| `LightProbe / local diffuse probe / reflection probe` | `StaticDiffuseProbeBakeJob.BakeForward` | 骨組みの `SceneDraw.DiffuseProbe` は HDR Forward で静的な局所 diffuse を最初の GPU frame 前に bake し、選んだ名前付き材質の GLSL Cube に結ぶ。反射 probe、SH 格子、動的再 bake は明示ホストか別の契約を使う。 | [C#](#example-188) |
| `Volumetric clouds / aerial perspective / cloud shadows` | `AtmosphereAuthoring.Build / VolumetricCloudAuthoring.Build` | 骨組みの `ISkeletonSceneComposition.ConfigureScene` で HDR Forward の色と深度を共有し、同じ太陽を指定して tone 前に合成する。地面影には `CloudGroundShadowAuthoring.Build` を使う Deferred 照明が必要。 | [C#](#example-189) |
| **Post-processing** | | | |
| `TRAANode` | `ForwardTemporalAntialiasingSettings.AppearancePolicy / ForwardTaaAppearancePolicy.PreserveOnValueChange` | 主ビューの再投影、深度検査、3×3 RGB clamp を使う。値の変更は履歴を保持し、描画の同一性の変更やカメラカットで履歴を初期化する。保持済みの主ビュー選別は非ジッター投影を使い、変形のない行の motion を再利用する。細かい葉の静止画では MSAA＋alpha-to-coverage も比較する。 | [C#](#example-190) |
| **Geometry** | | | |
| `scene.add / scene.remove` | `RenderSceneBuilder.CreateInstance / Remove / BuildRetainedFrame` | SetupScene で一度登録し、UpdateScene で変更や削除を行う。所有ハンドルと登録世代を維持する。[依存の表](retained-scene.md#dependencies)。 | [C#](#example-191) |
| `Object3D.position / matrixAutoUpdate` | `RenderSceneBuilder.SetTransform` | 変更した座標を行列として登録済みの instance に渡す。同じ行列では登録版を維持する。 | [C#](#example-192) |
| `material.needsUpdate` | `RenderSceneBuilder.SetMaterial / SetMaterialUniform` | 共有材質の値を変更すると参照する物に伝わる。program や sampler の変更は既存の Cook と Live 候補検査を通す。 | [C#](#example-193) |
| `BufferGeometryUtils.mergeGeometries` | `ForwardGeometry.MergeMeshes / RenderSceneBuilder.AddMesh` | 静的な三角形メッシュと各配置を 1 つの座標系に焼き込み、同じ材質の 1 instance として登録する。UV と属性値を保持し、接線・頂点色・名前付き属性の名前や型が揃わない場合は MESH_MERGE_ATTRIBUTE_MISMATCH。異なる材質や個別に動く物体はグループを分ける。 | [C#](#example-194) |
| **Texture baking** | | | |
| `render once to a render target / CanvasTexture / procedural texture bake / DataTexture + generateMipmaps` | `ColorPipelineBuilder.GlslTarget / Compute / StaticDataTexture / MaterialField` | GLSL は GlslTarget に Compute（WhenInputsChange）で焼き、数値バッファを MaterialField で名前付き材質へ渡す。CPU で作る場合は StaticDataTexture のキーに生成入力とアルゴリズム版を含める。両方とも TextureMipFilter.Linear で mip を作れる。標準は固定ターゲット一辺 512 まで。1024² の砂利と岩は骨組みで DeviceBudget を宣言する。 | [C#](#example-195) |

## Example 1

`Material.blending / CustomBlending`

[ゲーム側の作例](../examples/three-blend-cube/README.md)

```csharp
using Engine.Three;
_ = new THREE.MeshBasicMaterial(new() { transparent = true, depthWrite = false, blending = THREE.CustomBlending,
    blendSrc = THREE.OneFactor, blendDst = THREE.OneMinusSrcAlphaFactor, blendEquationAlpha = THREE.AddEquation });
```

## Example 2

`MeshStandardMaterial.color / roughness / metalness`

```csharp
using Engine.Rendering;
new RenderSceneBuilder().CreateOpaqueMaterial("mat", new(.4f,.2f,.1f,1), metallic: .2f, roughness: .5f);
```

## Example 3

`MeshPhysicalMaterial`

[ゲーム側の作例](../examples/standard-pbr-maps/README.md)

```csharp
using Engine.Three;
var direction = new THREE.DataTexture(new byte[] { 255, 128, 255, 255 }, 1, 1);
_ = new THREE.MeshPhysicalMaterial(new() { roughness = .45, clearcoat = .8, clearcoatRoughness = .12, ior = 1.7, specularIntensity = .8, anisotropy = .7, anisotropyRotation = .4, anisotropyMap = direction });
```

## Example 4

`MeshStandardMaterial.emissive`

[ゲーム側の作例](../examples/standard-pbr-maps/README.md)

```csharp
using Engine.Rendering;
var maps = new ForwardPbrMaps { EmissionColorLinear = new(.4f,.1f,0), EmissionStrength = 2 };
```

## Example 5

`MeshStandardMaterial.map`

```csharp
using Engine.Rendering;
var scene = new RenderSceneBuilder();
var tex = scene.CreateTexture("white", new(1,1,[255,255,255,255],TextureColorSpace.Srgb));
scene.SetMaterialTexture(scene.CreateOpaqueMaterial("mat", System.Numerics.Vector4.One), tex);
```

## Example 6

`MeshStandardMaterial.normalMap`

[ゲーム側の作例](../examples/standard-pbr-maps/README.md)

```csharp
using Engine.Rendering;
var image = new Texture2DAsset(1,1,[128,128,255,255],TextureColorSpace.Data);
var maps = new ForwardPbrMaps { Normal = new(image), NormalScale = new(.6f,1) };
```

## Example 7

`transparent / opacity`

[ゲーム側の作例](../examples/glsl-translucent-water/README.md#premultiplied-instances)

```csharp
using System.Numerics;
using Engine.Rendering;
var scene = new RenderSceneBuilder();
var quad = ForwardGeometry.Quad("mist-card");
// Register the cooked named GLSL program "mist" with the renderer.
var mist = new ForwardMaterial("mist", Vector4.One, 0, .5f, [255, 255, 255, 255], new string('0', 64), "Mist")
{
    Blend = ForwardMaterialBlend.Premultiplied,
    AuthorOrderedPremultiplied = true,
    ProgramBinding = new MaterialProgramBinding("mist")
};
scene.AddMesh(quad).AddMaterial(mist);
scene.AddInstances("mist-group", quad.Id, mist.Id,
    [Matrix4x4.CreateTranslation(-.25f, 0, 0), Matrix4x4.CreateTranslation(.25f, 0, 0)], 100, castShadow: false);
```

## Example 8

`shadowSide`

[ゲーム側の作例](../examples/forward-raster-state/README.md)

```csharp
using Engine.Rendering;
var raster = new ForwardRasterState { Side = ForwardSide.Front, ShadowSide = ForwardShadowSide.ThreeJs };
_ = raster;
```

## Example 9

`side`

[ゲーム側の作例](../examples/forward-raster-state/README.md)

```csharp
using Engine.Rendering;
_ = new ForwardRasterState { Side = ForwardSide.Double, ShadowSide = ForwardShadowSide.ThreeJs };
```

## Example 10

`MeshBasicMaterial`

```csharp
using Engine.Rendering;
_ = new ForwardMaterial("matte", new(.45f,.3f,.15f,1), 0, 1, [255,255,255,255], new string('0',64), "UnlitExample") { PbrMaps = new() { Unlit = true } };
```

## Example 11

`DirectionalLight`

[ゲーム側の作例](../examples/forward-scene-lights/README.md)

```csharp
using Engine.Rendering;
using System.Numerics;
var sun = RenderLight.Directional("sun", Vector3.UnitY, Vector3.One, 2f);
_ = new ForwardSceneLighting(new RenderLighting([sun]));
```

## Example 12

`AmbientLight`

```csharp
using Engine.Rendering;
var camera = ForwardCamera.Create(new(6,5,9), new(), new(-4,8,6), new()) with { Ambient = .4f };
```

## Example 13

`PointLight`

[ゲーム側の作例](../examples/forward-scene-lights/README.md)

```csharp
using Engine.Rendering;
using System.Numerics;
var light = RenderLight.Point("lamp", new Vector3(0, 2, 0), Vector3.One, 4f, 10f);
_ = new ForwardSceneLighting(new RenderLighting([light]));
```

## Example 14

`SpotLight`

[ゲーム側の作例](../examples/forward-scene-lights/README.md)

```csharp
using Engine.Rendering;
using System.Numerics;
var light = RenderLight.Spot("spot", new Vector3(0, 2, 0), -Vector3.UnitY, Vector3.One, 4f, 10f, 0.2f, 0.5f);
_ = new ForwardSceneLighting(new RenderLighting([light]));
```

## Example 15

`castShadow`

```csharp
using Engine.Rendering;
using System.Numerics;
var s = new RenderSceneBuilder();
var box = s.CreateGeometry(ForwardGeometry.Cube());
var i = s.CreateInstance("box", box, s.CreateOpaqueMaterial("mat", Vector4.One), Matrix4x4.Identity, 1);
s.SetCastShadow(i, false);
```

## Example 16

`receiveShadow`

[ゲーム側の作例](../examples/glsl-shadow-visibility/README.md)

```csharp
using Engine.Rendering;
using System.Numerics;
_ = new ForwardInstance(1, 0, 0, Matrix4x4.Identity, true, "panel") { ReceiveShadow = false };
```

## Example 17

`shadow.mapSize`

```csharp
using Engine.Rendering;
using System.Numerics;
var camera = ForwardCamera.Create(new(6,5,9), new(), new(5,9,4), new());
var light = RenderLight.Directional("sun", camera.DirectionToLight, Vector3.One, 1f, true);
var shadow = new RenderDirectionalShadow("shadow", "scene", light, camera.LightViewProjection, 1024);
```

## Example 18

`PerspectiveCamera.fov / near / far / aspect / lookAt`

```csharp
using Engine.Rendering;
using System.Numerics;
var eye = new Vector3(6,5,9);
var p = Matrix4x4.CreatePerspectiveFieldOfView(.78f,16f/9,.1f,100f);
p.M22 = -p.M22;
var camera = ForwardCamera.Create(eye,new(),new(-4,8,6),new()) with { ViewProjection = Matrix4x4.CreateLookAt(eye,new(),Vector3.UnitY) * p };
```

## Example 19

`OrbitControls`

```csharp
using Engine.Gameplay.Scene;
var rig = new CameraRigController();
_ = CameraRigMode.Orbit;
```

## Example 20

`BoxGeometry`

```csharp
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
var geometry = PrimitiveFactory.Box("box", Fix64.One, Fix64.One, Fix64.One);
```

## Example 21

`InstancedBufferGeometry / instanceCount`

[ゲーム側の作例](../examples/three-river-foam/README.md)

```csharp
using Engine.Three;
var plane = new THREE.PlaneGeometry();
var geometry = new THREE.InstancedBufferGeometry { index = plane.index, instanceCount = 1 };
geometry.attributes.position = plane.attributes.position;
var rows = new THREE.InstancedBufferAttribute(new float[] { 1, 0, 0, 1 }, 4);
geometry.setAttribute("aFoam", rows);
var material = new THREE.ShaderMaterial(new() { transparent = true, depthWrite = false, blending = THREE.AdditiveBlending, vertexShader = "attribute vec4 aFoam; void main() { gl_Position = projectionMatrix * modelViewMatrix * vec4(position + aFoam.xyz, 1.0); }" });
var mesh = new THREE.Mesh(geometry, material) { frustumCulled = false };
rows.array[0] = 2;
rows.needsUpdate = true;
geometry.instanceCount = 0;
```

## Example 22

`BufferAttribute.setUsage / DynamicDrawUsage / StaticDrawUsage`

[ゲーム側の作例](../examples/three-instanced-attributes/README.md)

```csharp
var row = new Engine.Three.THREE.BufferAttribute(new float[] { 0, 0, 0 }, 3);
row.setUsage(Engine.Three.THREE.DynamicDrawUsage);
var mesh = new Engine.Three.THREE.InstancedMesh(new Engine.Three.THREE.PlaneGeometry(), new Engine.Three.THREE.ShaderMaterial(), 1);
mesh.instanceMatrix.setUsage(Engine.Three.THREE.StaticDrawUsage);
```

## Example 23

`BufferGeometryUtils.mergeGeometries / mergeVertices / computeBoundingSphere`

[ゲーム側の作例](../examples/three-instanced-attributes/README.md)

```csharp
var a = new Engine.Three.THREE.PlaneGeometry();
var b = new Engine.Three.THREE.PlaneGeometry(2, 1);
var merged = Engine.Three.Addons.BufferGeometryUtils.mergeGeometries([a, b], useGroups: true);
var welded = Engine.Three.Addons.BufferGeometryUtils.mergeVertices(merged);
welded.computeVertexNormals();
welded.computeBoundingSphere();
```

## Example 24

`SphereGeometry`

```csharp
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
var geometry = PrimitiveFactory.Sphere("sphere", Fix64.One);
```

## Example 25

`PlaneGeometry`

```csharp
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
var geometry = PrimitiveFactory.Plane("plane", Fix64.One, Fix64.One);
```

## Example 26

`BufferGeometry.attribute`

```csharp
using Engine.Rendering;
var box = ForwardGeometry.Cube();
var (p, n, uv) = (box.Vertices[0].Position, box.Vertices[0].Normal, box.Vertices[0].Uv);
var indices = box.Indices;
```

## Example 27

`InstancedMesh`

[ゲーム側の作例](../examples/retained-instances/README.md#static-instances-in-the-game-skeleton)

```csharp
using Engine.Rendering;
using System.Numerics;
// Register shared geometry, material and the static group in SetupScene.
var scene = new RenderSceneBuilder();
var mesh = scene.CreateGeometry(ForwardGeometry.Cube("cluster-mesh"));
var material = scene.CreateOpaqueMaterial("cluster-material", Vector4.One);
var instances = new RetainedInstanceSet("cluster", mesh.Id, material.Id,
    [Matrix4x4.Identity, Matrix4x4.CreateTranslation(2, 0, 0)], 100);
scene.AddRetainedInstances(instances);
// In UpdateScene, replace the group only when its contents change.
```

## Example 28

`EffectComposer / RenderPass / ShaderPass / WebGLRenderTarget / ping-pong`

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
var targets = new ColorPipelineBuilder();
var foam = targets.GlslTarget("foam", 256, 128, previousFrame: "tPrev");
var graph = new ShaderGraphBuilder(ShaderCapacity.Standard);
var pass = GlslInputs.Pass(graph);
pass.BindResource("tPrev", graph.StorageBuffer("tPrev"));
pass.Bind("uTime", graph.Uniform<ShaderFloat>("uTime"));
pass.Bind("uDt", graph.Uniform<ShaderFloat>("uDt"));
var state = pass.CompilePass("""
    uniform sampler2D tPrev;
    uniform float uTime;
    uniform float uDt;
    void main() {
        vec4 prev = texture(tPrev, vUv);
        float source = 0.1 * (1.0 + sin(uTime + vUv.x));
        gl_FragColor = vec4(clamp(prev.r + uDt * (source - prev.r), 0.0, 1.0), 0.0, 0.0, 1.0);
    }
    """, "foam.glsl");
var program = graph.Build("foamStep", state);
void AddFoamPass(Func<ShaderProgram, PostShaderPackage> cookPass)
{
    targets.Compute("foam", cookPass(program), foam,
        new Dictionary<string, float[]> { ["uTime"] = [0f], ["uDt"] = [0f] },
        new Dictionary<string, ColorSampleBinding>
        { ["tPrev"] = ColorSampleBinding.NumericHistory(foam.PreviousFrame!, TextureFilter.Nearest) });
}
_ = (Action<Func<ShaderProgram, PostShaderPackage>>)AddFoamPass;
// Use the host builder in ConfigureTargets and call AddFoamPass(cookPass).
// In GameRules.UpdateScene, update with finite seconds and a nonnegative step.
// draw.SetShaderValue("foam", "uTime", seconds);
// draw.SetShaderValue("foam", "uDt", deltaSeconds);
```

## Example 29

`UnrealBloomPass`

```csharp
using Engine.Rendering;
var settings = new RenderPipelineSettings(Bloom: true, BloomThreshold: 1f, BloomIntensity: 0.2f);
```

## Example 30

`OutputPass`

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
var configure = (RenderAuthoringComposer c) => c.SetToneMap(ToneMapOperator.None, 1f);
```

## Example 31

`toneMapping ACES / Reinhard / NoToneMapping`

```csharp
using Engine.Rendering;
var noToneMapping = ToneMapOperator.None;
_ = noToneMapping;
```

## Example 32

`AgXToneMapping`

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
var settings = new SkeletonPostSettings(ToneMapOperator.AgX);
```

## Example 33

`NeutralToneMapping`

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
var settings = new SkeletonPostSettings(ToneMapOperator.Neutral);
```

## Example 34

`toneMappingExposure`

```csharp
using Engine.Rendering;
var settings = new RenderPipelineSettings(Exposure: 1.2f);
```

## Example 35

`outputColorSpace / SRGBColorSpace`

```csharp
using Engine.Rendering;
using System.Numerics;
var g = new ShaderGraphBuilder();
var program = g.Build("display", g.Constant(new Vector4(.5f,.5f,.5f,1), ShaderSemantic.LinearColor), ColorOutputEncoding.DisplaySrgb);
```

## Example 36

`ShaderMaterial / RawShaderMaterial vertexShader / uniform / varying`

```csharp
using Engine.Rendering;
var g = new ShaderGraphBuilder();
var v = GlslInputs.Vertex(g, g.Constant(0f));
v.BindResource("waves", g.StorageBuffer("waves"));
var vertex = g.BuildVertex(v.CompileVertex("uniform sampler2D waves; void main(){transformed=position+vec3(0.0,texelFetch(waves,ivec2(0),0).r,0.0);}", .5f));
```

## Example 37

`multiple ShaderMaterial programs`

```csharp
using Engine.Rendering.Vulkan;
var build = (MaterialShaderPackage sand, MaterialShaderPackage water, ColorPipelinePlan plan) =>
    AuthorShaderComposition.BuildNamedMaterialLibrary([new("sand", sand), new("water", water)], plan);
_ = build;
```

## Example 38

`onBeforeCompile`

[ゲーム側の作例](../examples/glsl-lit-material/README.md)

```csharp
using Engine.Rendering;
var g = new ShaderGraphBuilder();
var glsl = GlslInputs.Material(g, g.Constant(0f));
var surface = glsl.CompileLitMaterial("void main() { materialRoughness = 0.42; }");
_ = g.BuildSurface("roughMetal", surface);
```

## Example 39

`clock.getElapsedTime()`

```csharp
using Engine.Rendering;
var graph = new ShaderGraphBuilder();
var time = graph.Uniform<ShaderFloat>("time");
```

## Example 40

`renderer.setSize / setPixelRatio / window resize`

```csharp
using Engine.Platform.Windows;
using Engine.Rendering.Vulkan;
var options = new GameWindowOptions(Width: 2560, Height: 1440) { DeviceSizedClient = true };
if (!ForwardRenderer.IsWindowPresentationExtent(options.Width, options.Height)) throw new System.InvalidOperationException();
```

## Example 41

`requestAnimationFrame / renderer.setAnimationLoop / Clock`

```csharp
using Engine.Gameplay;
using Engine.Rendering.Vulkan;
var advance = (GameHost host, long t, InputActionSnapshot i) => { host.Advance(t,i); return host.Tick; };
var pacing = new RenderFramePacing(MaxFramesInFlight: 1);
```

## Example 42

`scene.background / Sky`

[ゲーム側の作例](../examples/skeleton-atmosphere-clouds/README.md)

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
var sky = (RenderAuthoringComposer c, IRenderScreenOutputs v, RenderColor input, AtmosphereSky a) =>
    AtmosphereSkyAuthoring.Build(c, v, input, "sky", a).Output;
```

## Example 43

`Fog / FogExp2`

[ゲーム側の作例](../examples/forward-scene-lights/README.md#材質の霧と旧型照明)

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
var fog = new ForwardDepthFogSettings(new(.15f,.24f,.35f), ForwardDepthFogMode.ExponentialSquared, Density: .045f);
_ = ForwardMaterialFog.Standard("fogged", fog);
_ = ForwardMaterialFog.Standard("clear", null);
```

## Example 44

`Depth fog post effect`

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
_ = new SkeletonPostSettings { DepthFog = new(new(.15f,.24f,.35f), Near: 8, Far: 40) };
```

## Example 45

`Volumetric fog`

```csharp
using Engine.Rendering.Vulkan;
var fog = (RenderAuthoringComposer c, IRenderScreenOutputs v, RenderColor input) =>
    VolumeFogAuthoring.Build(c, v, input, "fog", new VolumeFogOptions { Steps = 8, MaxDistance = 32f, Extinction = .012f }).Output;
```

## Example 46

`Water / Water2`

```csharp
using Engine.Rendering.Vulkan;
var water = (RenderAuthoringComposer c, IRenderScreenOutputs v, RenderDeferredLayerOutputs donor) =>
    WaterSurfaceAuthoring.Build(c, v, donor, "water").Color;
```

## Example 47

`depthTexture / transmission`

```csharp
using Engine.Rendering;
var g = new ShaderGraphBuilder();
var rgba = GlslInputs.Material(g, g.Constant(0f)).CompileTranslucentMaterial(
    "uniform sampler2D opaqueColor; void main(){gl_FragColor=vec4(texture2D(opaqueColor,vScreenUv).rgb,0.5);}");
_ = g.BuildSurface("glass", GlslOutputs.TranslucentMaterial(g, rgba));
```

## Example 48

`depthTexture / post-processing`

```csharp
using Engine.Rendering;
var g = new ShaderGraphBuilder();
_ = GlslInputs.Post(g).CompilePost("void mainImage(out vec4 c,in vec2 p){c=vec4(vSurfaceValid ? vViewDepth/20.0 : 0.0);}");
```

## Example 49

`DataTexture`

```csharp
using Engine.Rendering.Vulkan;
var b = new ColorPipelineBuilder();
var waves = b.DataTexture("waves", 1, 1, [0f, .5f, 1f, 0f]);
```

## Example 50

`RedFormat / DataTexture / WebGLRenderTarget`

[ゲーム側の作例](../examples/three-instanced-attributes/README.md)

```csharp
var heights = new Engine.Three.THREE.DataTexture(new byte[] { 128 }, 1, 1, Engine.Three.THREE.RedFormat);
var target = new Engine.Three.THREE.WebGLRenderTarget(64, 64, new() { format = Engine.Three.THREE.RedFormat, depthBuffer = false });
```

## Example 51

`WebGLRenderTarget.generateMipmaps / LinearMipmapLinearFilter / RepeatWrapping`

[ゲーム側の作例](../examples/three-instanced-attributes/README.md)

```csharp
var target = new Engine.Three.THREE.WebGLRenderTarget(64, 64, new() { depthBuffer = false, generateMipmaps = true, minFilter = Engine.Three.THREE.LinearMipmapLinearFilter, wrapS = Engine.Three.THREE.RepeatWrapping, wrapT = Engine.Three.THREE.RepeatWrapping });
```

## Example 52

`CanvasTexture / document.createElement / getContext`

[ゲーム側の作例](../examples/three-instanced-attributes/README.md)

```csharp
var canvas = Engine.Three.THREE.document.createElement("canvas");
canvas.width = canvas.height = 32;
var ctx = canvas.getContext("2d");
ctx.fillStyle = "#8b4";
ctx.fillRect(0, 0, 32, 32);
var texture = new Engine.Three.THREE.CanvasTexture(canvas);
```

## Example 53

`antialias`

```csharp
using Engine.Three;
var renderer = new THREE.WebGLRenderer(new() { antialias = true });
_ = renderer;
```

## Example 54

`GLSL noise (snoise / fbm)`

```csharp
using Engine.Rendering;
var g = new ShaderGraphBuilder();
var glsl = GlslInputs.Material(g, g.Constant(0f));
var rgba = glsl.CompileMaterial("""
#include "llmge/noise-v1.glsl"
void main() { gl_FragColor = vec4(vec3(0.5 + 0.5*fbm6(vUv*16.0)), 1.0); }
""");
g.BuildSurface("mappedNoise", GlslOutputs.Material(g, rgba));
```

## Example 55

`Texture tiling / repetition`

```csharp
using Engine.Rendering;
var g = new ShaderGraphBuilder();
var glsl = GlslInputs.Material(g, g.Constant(0f));
glsl.BindResource("detail", g.StorageBuffer("detail", TextureMipFilter.Linear));
var rgba = glsl.CompileMaterial("""
#include "llmge/noise-v1.glsl"
uniform sampler2D detail;
void main() { gl_FragColor = vec4(textureNoTile(detail, vUv*16.0).rgb, 1.0); }
""");
g.BuildSurface("mappedNoise", GlslOutputs.Material(g, rgba));
```

## Example 56

`dFdx / dFdy / fwidth / textureGrad`

```csharp
using Engine.Rendering;
var g = new ShaderGraphBuilder();
var glsl = GlslInputs.Material(g, g.Constant(0f));
var rgba = glsl.CompileMaterial("""
void main() { gl_FragColor = vec4(vec3(fwidth(vUv.x)), 1.0); }
""");
g.BuildSurface("mappedNoise", GlslOutputs.Material(g, rgba));
```

## Example 57

`#include <common>`

```csharp
using Engine.Rendering;
var g = new ShaderGraphBuilder();
var glsl = GlslInputs.Material(g, g.Constant(0f));
var rgba = glsl.CompileMaterial("""
#include "llmge/noise-v1.glsl"
void main() { gl_FragColor = vec4(vec3(hash12(floor(vUv*16.0))), 1.0); }
""");
g.BuildSurface("mappedNoise", GlslOutputs.Material(g, rgba));
```

## Example 58

`GLTFLoader`

[ゲーム側の作例](../examples/gltf-pbr-maps/README.md)

```csharp
using Engine.Assets;
// GltfSceneAsset asset = GltfSceneImporter.ImportFile("static.glb");
// using var binding = GltfRenderBinding.Register(asset, scene, "model");
// using var model = binding.Instantiate("model-instance");
var options = new GltfImportOptions();
```

## Example 59

`AnimationMixer / SkinnedMesh`

[ゲーム側の作例](../examples/gltf-pbr-maps/README.md)

```csharp
using Engine.Assets;
var options = new GltfImportOptions(IncludeSkinsAndAnimations: true) { SkinDeviceBudget = new() };
var layers = new GltfAnimationLayer[] { new(new(0, .2, .6f)), new(new(1, .2, .4f)), new(new(2, .1, 1), new System.Collections.Generic.HashSet<string> { "node/7" }, AdditiveReferenceSeconds: 0) };
```

## Example 60

`SkinnedMesh GPU skinning`

```csharp
using Engine.Assets;
using Engine.Rendering;
// Pass an imported glTF asset with skins and clips and a retained scene builder.
System.Action<GltfSceneAsset, RenderSceneBuilder> pose = (asset, scene) => {
    using var actor = GltfAnimatedInstance.RegisterGpuSkinned(asset, scene, "actor");
    actor.ApplyClip(0, .25);
    // Build and render the scene frame before disposing the actor.
};
_ = pose;
```

## Example 61

`TextureLoader (PNG / JPG / JPEG)`

[ゲーム側の作例](../examples/threejs-discoverability/README.md#texture)

```csharp
using Engine.Assets;
using Engine.Rendering;
var image = new ImageAsset(1, 1, [255, 0, 0, 255], new string('0', 64));
var texture = image.ToTexture(TextureColorSpace.Srgb, TextureFilter.Linear, TextureAddress.Repeat, generateMips: true);
```

## Example 62

`LOD`

[ゲーム側の作例](../examples/threejs-discoverability/README.md#lod)

```csharp
using Engine.Rendering;
var group = new RenderSceneLodGroup("tree", ["near", "far"], [8f], hysteresis: .25f);
var state = new RenderSceneLodCrossfadeState(200_000);
// var visible = state.Apply(forwardScene, [group], timestampMicroseconds);
```

## Example 63

`BufferGeometry.computeVertexNormals`

[ゲーム側の作例](../examples/threejs-discoverability/README.md#vertex-normals)

```csharp
using Engine.Rendering;
var mesh = ForwardGeometry.Quad();
RenderMeshNormals.Generate(mesh.Vertices, mesh.Indices);
```

## Example 64

`Points / PointsMaterial`

[ゲーム側の作例](../examples/skeleton-gpu-particles/README.md)

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
var budget = new RenderBudgetPolicy();
var defaults = new GpuBillboardParticleOptions();
var billboard = defaults with { DeviceBudget = budget, Emitter = defaults.Emitter with { Capacity = 256 } };
var mesh = GpuBillboardParticleAuthoring.CreateMesh("smoke", billboard);
// In Compose, call composer.Resources.UseDeviceBudget(budget) before declaring any passes.
```

## Example 65

`PointsMaterial AdditiveBlending`

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
var budget = new RenderBudgetPolicy();
var geometry = new GpuBillboardParticleOptions { Emitter = new() { Capacity = 64, PackStateHistory = true }, AtlasColumns = 1, AtlasRows = 1, InterpolatedAppearance = true, TemporalAppearance = true };
var atlas = new Texture2DAsset(1, 1, [255, 255, 255, 255], TextureColorSpace.Data);
var recipe = new GpuParticleEffectEmitter("spark", geometry, new(), atlas);
_ = new GpuParticleEffectOptions([recipe], null, budget, ForwardMaterialBlend.Additive);
// Compose: UseDeviceBudget(budget), Build(...), Material(effect). Set the draw's Blend to Additive.
```

## Example 66

`Line / LineBasicMaterial (ribbon)`

[ゲーム側の作例](../examples/threejs-discoverability/README.md#line)

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
var line = new RenderLineDefinition([new(0,0,0), new(1,1,0)], new() { Width = .1f });
var mesh = line.CreateMesh("line", ForwardCamera.Game);
```

## Example 67

`scene.environment / PMREMGenerator / CubeTexture`

[ゲーム側の作例](../examples/scene-environment/README.md)

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
var make = (RenderSceneFrame frame, EnvironmentLighting env) => frame.WithEnvironment(new(env));
var radiance = (RenderShaderBuilder shader, EnvironmentCookResult cooked) => MaterialEnvironment.Radiance(cooked, shader, shader.MaterialSurface());
```

## Example 68

`RGBELoader / HDRLoader`

[ゲーム側の作例](../examples/scene-environment/README.md)

```csharp
using Engine.Assets;
var load = (string path) => EnvironmentImageCooker.Load(path);
```

## Example 69

`EquirectangularReflectionMapping`

[ゲーム側の作例](../examples/scene-environment/README.md)

```csharp
using Engine.Rendering;
var cube = (EnvironmentImage image) => image.ToCube();
```

## Example 70

`scene.background (image / cube)`

[ゲーム側の作例](../examples/scene-environment/README.md)

```csharp
using Engine.Rendering;
var background = (TextureCubeAsset cube) => new ForwardEnvironmentBackground(cube);
```

## Example 71

`backgroundBlurriness`

[ゲーム側の作例](../examples/scene-environment/README.md)

```csharp
using Engine.Rendering;
var blur = (TextureCubeAsset cube) => new ForwardEnvironmentBackground(cube, Blurriness: .5f);
```

## Example 72

`backgroundIntensity`

[ゲーム側の作例](../examples/scene-environment/README.md)

```csharp
using Engine.Rendering;
var strength = (TextureCubeAsset cube) => new ForwardEnvironmentBackground(cube, Intensity: .8f);
```

## Example 73

`backgroundRotation`

[ゲーム側の作例](../examples/scene-environment/README.md)

```csharp
using Engine.Rendering;
var turn = (TextureCubeAsset cube) => new ForwardEnvironmentBackground(cube, WorldToEnvironmentYaw: .5f);
```

## Example 74

`environmentIntensity`

[ゲーム側の作例](../examples/scene-environment/README.md)

```csharp
using Engine.Rendering;
var strength = (EnvironmentLighting light) => new ForwardEnvironment(light, Intensity: 1);
```

## Example 75

`environmentRotation`

[ゲーム側の作例](../examples/scene-environment/README.md)

```csharp
using Engine.Rendering;
var turn = (EnvironmentLighting light) => new ForwardEnvironment(light, WorldToEnvironmentYaw: .5f);
```

## Example 76

`envMapIntensity`

[ゲーム側の作例](../examples/scene-environment/README.md)

```csharp
using Engine.Rendering;
var half = (ForwardMaterial material) => material with { EnvironmentIntensity = .5f };
```

## Example 77

`EXRLoader`

無し。EXR は ENVIRONMENT_EXR_UNSUPPORTED で拒否。 計画 G1。

[ゲーム側の作例](../examples/scene-environment/README.md)

## Example 78

`material.envMap`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
var probe = new THREE.WebGLCubeRenderTarget(128);
_ = new THREE.MeshStandardMaterial(new() { envMap = probe.texture });
```

## Example 79

`RoomEnvironment`

[ゲーム側の作例](../examples/scene-environment/README.md)

```csharp
using Engine.Rendering;
var cook = (EnvironmentImage image, string cache) => EnvironmentLighting.Cook(image, cacheDirectory: cache);
```

## Example 80

`samplerCube`

[ゲーム側の作例](../examples/glsl-environment/README.md)

```csharp
using Engine.Rendering;
var graph = new ShaderGraphBuilder();
new ShaderGlslCompiler(graph).BindCube("envMap", graph.TextureCube("envMap"));
```

## Example 81

`textureLod (samplerCube)`

[ゲーム側の作例](../examples/glsl-environment/README.md)

```csharp
using Engine.Rendering;
var graph = new ShaderGraphBuilder();
var glsl = new ShaderGlslCompiler(graph);
glsl.BindCube("envMap", graph.TextureCube("envMap"));
var rgba = glsl.CompileMaterial("uniform samplerCube envMap; void main(){gl_FragColor=textureLod(envMap,vec3(1.0,0.0,0.0),0.0);}");
```

## Example 82

`CubeTexture (scene environment in GLSL)`

[ゲーム側の作例](../examples/glsl-environment/README.md)

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
var bind = (RenderShaderBuilder shader, ForwardEnvironment env) => shader.GlslMaterial(shader.Graph.Constant(0f), env);
```

## Example 83

`CubeCamera.update / WebGLCubeRenderTarget.texture`

[ゲーム側の作例](../examples/three-blend-cube/README.md)

```csharp
using Engine.Three;
var renderer = new THREE.WebGLRenderer();
var scene = new THREE.Scene();
var target = new THREE.WebGLCubeRenderTarget(32, new() { type = THREE.HalfFloatType,
    generateMipmaps = true, minFilter = THREE.LinearMipmapLinearFilter });
var cube = new THREE.CubeCamera(.1, 30, target);
cube.position.set(0, 1, 0);
cube.update(renderer, scene);
scene.environment = target.texture;
renderer.render(scene, new THREE.PerspectiveCamera());
_ = renderer.CaptureDraws();
```

## Example 84

`CubeCamera / WebGLCubeRenderTarget`

[ゲーム側の作例](../examples/render-views/README.md#gpu-cube)

```csharp
using Engine.Rendering;
using System.Numerics;
var capture = new RenderCubeCapture("room", Vector3.Zero, 128, Update: false, Layers: 1) { CaptureIfMissing = true };
var views = RenderViews.ForCube(capture, [new("mirror", "environmentMap")]);
```

## Example 85

`PMREMGenerator.fromScene`

[ゲーム側の作例](../examples/render-views/README.md#gpu-cube)

```csharp
using Engine.Rendering;
using System.Numerics;
var capture = new RenderCubeCapture("room", Vector3.Zero, 128, Prefilter: new RenderCubePrefilter());
var views = RenderViews.ForCube(capture);
var environment = ForwardEnvironment.FromScene(capture.Id);
```

## Example 86

`setPixelRatio / renderer.setSize / drawingBufferSize`

[ゲーム側の作例](../examples/threejs-discoverability/README.md#resolution)

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
var size = new RenderPipelineSettings(160, 160, 320, 320);
size.Validate();
_ = RenderSpatialUpscale.Fsr1;
```

## Example 87

`3D label / CSS2DObject / SDF text`

[ゲーム側の作例](../examples/threejs-discoverability/README.md#world-text)

```csharp
using Engine.Assets;
using Engine.Rendering;
var quad = ForwardGeometry.Quad();
// var text = WindowsTextRasterizer.Cook("World label", new(FontSize: 36, Width: 256, Height: 64));
// Read text.Texture alpha with a typed premultiplied surface on the quad.
```

## Example 88

`TextGeometry / Text3D`

[ゲーム側の作例](../examples/threejs-discoverability/README.md#extruded-text)

```csharp
using Engine.Assets;
var title = WindowsTextRasterizer.Extrude("title", "STUDIO", new(FontFamily: "Arial", Size: .6f, Depth: .1f, BevelSize: .008f, BevelThickness: .01f));
// Add title as a normal mesh or call SceneDraw.Mesh.
```

## Example 89

`UnrealBloomPass (multi-scale)`

[ゲーム側の作例](../examples/threejs-discoverability/README.md#bloom)

```csharp
using Engine.Rendering.Vulkan;
var bloom = new MultiScaleBloomOptions { Threshold = .65f, Intensity = 1.4f, MaximumPrefilterLevel = 1 };
bloom.Validate();
// MultiScaleBloomAuthoring.Build(composer, "bloom", view.Color, bloom).Color;
```

## Example 90

`HemisphereLight`

[ゲーム側の作例](../examples/forward-scene-lights/README.md)

```csharp
using Engine.Rendering;
var sky = new RenderHemisphereLight(new(.1f,.3f,1), new(.6f,.25f,.1f), .5f);
_ = new ForwardSceneLighting(new RenderLighting(), sky);
```

## Example 91

`RectAreaLight`

[ゲーム側の作例](../examples/forward-scene-lights/README.md#rectangle-lights)

```csharp
using System.Numerics;
using Engine.Rendering;
var panel = new RenderRectAreaLight("panel", new(0, 2, 1), Vector3.UnitX, Vector3.UnitY, 2, 1, Vector3.One, 4);
var lights = new ForwardSceneLighting(new(), null, null, null, null, [panel]);
// Assign lights to ForwardScene.Lighting or call RenderSceneFrame.WithLighting(lights).
```

## Example 92

`PointLight.shadow / SpotLight.shadow`

[ゲーム側の作例](../examples/forward-scene-lights/README.md)

```csharp
using Engine.Rendering;
_ = new ForwardLightShadow(MapSize: 1024, NormalBias: .02f, Radius: 2);
```

## Example 93

`PCFShadowMap / PCFSoftShadowMap / DirectionalLight.shadow.camera`

[ゲーム側の作例](../examples/forward-scene-lights/README.md)

```csharp
using Engine.Rendering;
using System.Numerics;
_ = ForwardLightShadow.Directional(Vector3.UnitY, Vector3.Zero, radius: 6, mapSize: 1024, filterRadius: 4);
```

## Example 94

`VSMShadowMap`

無し。Variance 指定は FORWARD_LOCAL_SHADOW_VSM_UNSUPPORTED。深度のモーメントと blurSamples のパスは未対応。 計画 G9。

## Example 95

`PCSS`

無し。遮蔽物までの距離に応じて半影を変える blocker search は未対応。 計画 G9。

## Example 96

`SpotLight.map / spot cookie`

[ゲーム側の作例](../examples/forward-scene-lights/README.md)

```csharp
using Engine.Rendering;
using System.Numerics;
using System.Collections.Generic;
var spot = RenderLight.Spot("window", new(0,4,2), -Vector3.UnitY, Vector3.One, 45, 20, .3f, .6f);
var map = new Texture2DAsset(2,1,[255,210,170,255,0,0,0,255], filter: TextureFilter.Linear);
_ = new ForwardSceneLighting(new RenderLighting([spot]), null, null, null, new Dictionary<string,Texture2DAsset> { ["window"] = map });
```

## Example 97

`flatShading / MeshMatcapMaterial / MeshNormalMaterial / MeshDepthMaterial`

[ゲーム側の作例](../examples/forward-scene-lights/README.md#材質の霧と旧型照明)

```csharp
using Engine.Rendering.Vulkan;
_ = ForwardUnlitMaterials.Normal("faceted", flatShading: true);
_ = ForwardUnlitMaterials.Depth("depth");
_ = ForwardUnlitMaterials.Matcap("clay", new(.5f,.22f,.14f));
```

## Example 98

`MeshPhysicalMaterial.transmission / KHR_materials_volume`

[ゲーム側の作例](../examples/standard-pbr-maps/README.md#透過と厚さ)

```csharp
using Engine.Rendering;
_ = new ForwardPbrMaps { Transmission = new(.95f, .2f) { AttenuationDistance = .8f, AttenuationColorLinear = new(.75f, .9f, 1) } };
```

## Example 99

`MeshPhysicalMaterial.sheen / KHR_materials_sheen`

[ゲーム側の作例](../examples/standard-pbr-maps/README.md#布の-sheen)

```csharp
using Engine.Rendering;
_ = new ForwardPbrMaps { Sheen = new(1, new(.62f, .11f, .042f), .62f) };
```

## Example 100

`MeshPhysicalMaterial.anisotropy / KHR_materials_anisotropy`

[ゲーム側の作例](../examples/standard-pbr-maps/README.md#ヘアラインの異方性)

```csharp
using Engine.Rendering;
_ = new ForwardPbrMaps { Anisotropy = new(.86f, .37f) };
```

## Example 101

`MeshPhysicalMaterial.iridescence / KHR_materials_iridescence`

[ゲーム側の作例](../examples/standard-pbr-maps/README.md#薄膜干渉)

```csharp
using Engine.Rendering;
_ = new ForwardPbrMaps { Iridescence = new(1, 1.3f, 170, 460) };
```

## Example 102

`MeshPhysicalMaterial.clearcoat`

[ゲーム側の作例](../examples/standard-pbr-maps/README.md)

```csharp
using Engine.Rendering;
_ = new ForwardPbrMaps { Clearcoat = new(.8f, .15f) };
```

## Example 103

`MeshLambertMaterial / MeshPhongMaterial / MeshToonMaterial`

[ゲーム側の作例](../examples/forward-scene-lights/README.md#材質の霧と旧型照明)

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
var ramp = new Texture2DAsset(3,1,[40,0,0,255,138,0,0,255,255,0,0,255], TextureColorSpace.Data);
_ = ForwardClassicMaterials.Toon("toon", new(.6f,.24f,.1f), ramp);
_ = ForwardClassicMaterials.Lambert("lambert", new(.6f,.24f,.1f));
_ = ForwardClassicMaterials.Phong("phong", new(.6f,.24f,.1f), new(.4f), shininess: 36);
```

## Example 104

`ShaderMaterial lighting / lit GLSL`

[ゲーム側の作例](../examples/glsl-shader/README.md#opt-in-for-skeleton-materials)

```csharp
using Engine.Rendering;
var g = new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.FinalOutput);
var glsl = GlslInputs.Material(g, g.Constant(0f));
_ = g.BuildSurface("gold", glsl.CompileLitPhysicalMaterial("void main() { materialBaseColor = vec3(0.83, 0.66, 0.40); materialMetallic = 1.0; materialAnisotropy = 0.6; }"));
```

## Example 105

`lit translucent GLSL`

無し。標準 Forward 照明を自動適用する GLSL 材質の対象は不透明と二値マスク。半透明は CompileTranslucentMaterial で発光と不透明度を指定する。 計画 G2。

[ゲーム側の作例](../examples/glsl-lit-material/README.md)

## Example 106

`vertexColors / BufferGeometry.setAttribute (custom) / BufferAttribute`

[ゲーム側の作例](../examples/vertex-streams/README.md)

```csharp
using Engine.Three;
var plane = new THREE.PlaneGeometry();
var samples = new THREE.Float32Array(4);
samples[0] = 0.2;
var tint = new THREE.Float32BufferAttribute(samples, 1, normalized: true);
plane.setAttribute("aTint", tint);
tint.array[1] = .8f;
tint.needsUpdate = true;
if (plane.getAttribute("aTint")?.getX(1) < .79) throw new System.InvalidOperationException();
```

## Example 107

`InstancedMesh / InstancedMesh.setColorAt / InstancedBufferAttribute`

[ゲーム側の作例](../examples/instanced-attributes/README.md)

```csharp
using System.Numerics;
using Engine.Rendering;
var scene = new RenderSceneBuilder();
var mesh = ForwardGeometry.Cube("box");
var paint = new ForwardMaterial("paint", Vector4.One, 0, .8f, [255,255,255,255], new string('0',64), "Example");
scene.AddMesh(mesh).AddMaterial(paint);
scene.AddInstances("group", mesh.Id, paint.Id, [Matrix4x4.Identity, Matrix4x4.CreateTranslation(3,0,0)],
    1, [new(1,.2f,.1f), new(.1f,.3f,1)]);
var wave = new ShaderGraphBuilder().InstanceAttribute<ShaderFloat2>("wave");
```

## Example 108

`morphTarget / morphAttributes / morphTargetInfluences / morphTargetDictionary`

```csharp
using Engine.Assets;
using Engine.Rendering;
System.Action<GltfSceneAsset, RenderSceneBuilder, string, string> pose = (asset, scene, node, target) =>
{
    using var actor = GltfAnimatedInstance.Register(asset, scene, "face");
    var index = actor.GetMorphTargetDictionary(node)[target];
    actor.SetMorphWeight(node, target, .75f);
    var influence = actor.GetMorphTargetInfluences(node)[index];
    // Build and draw the scene before disposing the actor.
};
_ = pose;
```

## Example 109

`CylinderGeometry / ConeGeometry / TorusGeometry / RingGeometry / LatheGeometry / ExtrudeGeometry / TubeGeometry`

[ゲーム側の作例](../examples/primitive-surfaces/README.md)

```csharp
using Engine.Assets;
var cylinder = PrimitiveFactory.Cylinder("cylinder", radiusTop: .4f, radiusBottom: .7f, height: 2);
var cone = PrimitiveFactory.Cone("cone");
var torus = PrimitiveFactory.Torus("torus");
var ring = PrimitiveFactory.Ring("ring");
var lathe = PrimitiveFactory.Lathe("lathe");
var extrude = PrimitiveFactory.Extrude("extrude");
var tube = PrimitiveFactory.Tube("tube", radius: .1f);
```

## Example 110

`CircleGeometry`

[ゲーム側の作例](../examples/primitive-surfaces/README.md)

```csharp
using Engine.Assets;
var geometry = PrimitiveFactory.Circle("disk", .75f, 24);
```

## Example 111

`CapsuleGeometry`

[ゲーム側の作例](../examples/primitive-surfaces/README.md)

```csharp
using Engine.Assets;
var geometry = PrimitiveFactory.Capsule("capsule", .5f, .8f, radialSegments: 24);
```

## Example 112

`IcosahedronGeometry / OctahedronGeometry / DodecahedronGeometry / TetrahedronGeometry`

[ゲーム側の作例](../examples/primitive-surfaces/README.md)

```csharp
using Engine.Assets;
var geometry = PrimitiveFactory.Icosahedron("ico", .8f, detail: 2);
```

## Example 113

`Line2 / LineSegments / LineLoop`

[ゲーム側の作例](../examples/threejs-discoverability/README.md#line)

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
var line = new RenderLineDefinition([new(-1,0,0), new(1,0,0)]);
_ = line.CreatePixelMesh("line", ForwardCamera.Game, 1920, 1080, widthPixels: 3);
```

## Example 114

`LineDashedMaterial / dashSize / gapSize`

```csharp
using Engine.Rendering.Vulkan;
_ = new RenderLineOptions { Dash = new(.8f,.3f) };
```

## Example 115

`Sprite / SpriteMaterial`

[ゲーム側の作例](../examples/threejs-discoverability/README.md#particles)

```csharp
using Engine.Rendering;
_ = ForwardGeometry.Sprite("sign", ForwardCamera.Game, new(0,1,0), new(2,1), rotationRadians: .2f);
```

## Example 116

`SSR / SSRPass`

```csharp
using Engine.Rendering.Vulkan;
_ = new SkeletonPostSettings { ScreenSpaceReflection = new() };
```

## Example 117

`depthWrite / depthTest / depthFunc / polygonOffset`

[ゲーム側の作例](../examples/forward-raster-state/README.md)

```csharp
using Engine.Rendering;
_ = new ForwardRasterState { DepthWrite = false, DepthTest = true, DepthCompare = ForwardDepthCompare.LessOrEqual, PolygonOffset = new(-1, -1) };
```

## Example 118

`renderOrder`

[ゲーム側の作例](../examples/forward-raster-state/README.md)

```csharp
using Engine.Three;
var mesh = new THREE.Mesh(new THREE.PlaneGeometry(), new THREE.MeshBasicMaterial());
var scene = new THREE.Scene();
scene.add(mesh);
mesh.renderOrder = -2;
if (mesh.renderOrder != -2) throw new System.InvalidOperationException();
```

## Example 119

`material.clippingPlanes / clipShadows / localClippingEnabled`

[ゲーム側の作例](../examples/skeleton-basic-gaps/README.md)

```csharp
using Engine.Rendering;
using System.Numerics;
var material = new ForwardMaterial("cut", new(.8f, .4f, .2f, 1), 0, .5f, [255, 255, 255, 255], new string('0', 64), "cut")
{
    ClippingPlanes = [new Plane(new Vector3(0, -1, 0), .8f)],
    ClipShadows = true,
    RasterState = new() { Side = ForwardSide.Double }
};
```

## Example 120

`material.clipIntersection`

[ゲーム側の作例](../examples/skeleton-basic-gaps/README.md)

```csharp
using Engine.Rendering;
using System.Numerics;
var material = new ForwardMaterial("notch", new(.2f, .4f, .8f, 1), 0, .5f, [255, 255, 255, 255], new string('0', 64), "notch")
{
    ClippingPlanes = [new Plane(-Vector3.UnitX, 0), new Plane(-Vector3.UnitY, 0), new Plane(-Vector3.UnitZ, 0)],
    ClipIntersection = true,
    ClipShadows = true
};
```

## Example 121

`renderer.clippingPlanes`

[ゲーム側の作例](../examples/skeleton-basic-gaps/README.md)

```csharp
using Engine.Rendering;
using System.Numerics;
_ = new RenderSceneBuilder().SetClippingPlanes([new Plane(Vector3.UnitY, 0)], clipShadows: true);
```

## Example 122

`DecalGeometry`

[ゲーム側の作例](../examples/skeleton-basic-gaps/README.md)

```csharp
using Engine.Rendering;
using System.Numerics;
var decal = ForwardGeometry.Decal("mark", ForwardGeometry.Ground("ground"), Matrix4x4.Identity,
    new Vector3(0, 0, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2), new Vector3(1, 1, .4f));
var material = new ForwardMaterial("mark", new(.1f, .08f, .06f, 1), 0, .9f, [255, 255, 255, 255], new string('0', 64), "mark")
{
    AlphaCutoff = .5f, PbrMaps = new(),
    RasterState = new() { PolygonOffset = new(-1, -4) }
};
```

## Example 123

`material.stencilWrite / stencilFunc / stencilRef / stencilZPass`

[ゲーム側の作例](../examples/skeleton-basic-gaps/README.md)

```csharp
using Engine.Rendering;
using System.Numerics;
var mask = new ForwardRasterState { ColorWrite = false, DepthWrite = false, StencilWrite = true, StencilRef = 1, StencilZPass = ForwardStencilOp.Replace };
var inside = new ForwardRasterState { StencilWrite = true, StencilRef = 1, StencilFunc = ForwardStencilFunc.Equal };
```

## Example 124

`material.colorWrite`

[ゲーム側の作例](../examples/skeleton-basic-gaps/README.md)

```csharp
using Engine.Rendering;
_ = new ForwardRasterState { ColorWrite = false, DepthWrite = false };
```

## Example 125

`new WebGLRenderer({ stencil: true })`

[ゲーム側の作例](../examples/skeleton-basic-gaps/README.md)

```csharp
using Engine.Rendering;
_ = new RenderPipelineSettings(1920, 1080, 1920, 1080) { Stencil = true };
```

## Example 126

`wireframe / WireframeGeometry`

```csharp
using Engine.Rendering;
_ = new ForwardRasterState { Wireframe = true };
```

## Example 127

`flat varying`

```csharp
using Engine.Rendering;
var g = new ShaderGraphBuilder();
_ = g.BuildVertex(GlslInputs.Vertex(g, g.Constant(0f)).CompileVertex("flat varying float value; void main() { value = uv.x; }", 0f));
```

## Example 128

`alphaTest / discard + castShadow`

[ゲーム側の作例](../examples/glsl-lit-material/README.md)

```csharp
using Engine.Rendering;
var g = new ShaderGraphBuilder();
var glsl = GlslInputs.Material(g, g.Constant(0f));
_ = g.BuildSurface("cutout", glsl.CompileLitMaterial("void main() { if (vUv.x < 0.5) discard; }"));
```

## Example 129

`MSAA / WebGLRenderTarget.samples`

[ゲーム側の作例](../examples/forward-msaa/README.md)

```csharp
using Engine.Rendering;
_ = new RenderPipelineSettings(1920, 1080, 1920, 1080) { Msaa = RenderMsaaSamples.Four };
```

## Example 130

`TAARenderPass`

[ゲーム側の作例](../examples/taa-render-views/README.md)

```csharp
using Engine.Rendering.Vulkan;
var profile = RenderTargetProfile.WindowsForwardTaa;
var post = new SkeletonPostSettings { TemporalAntialiasing = new() };
```

## Example 131

`SMAAPass`

無し。smaa-v1 の必須要求は TARGET_REQUIREMENT_UNSATISFIED。Windows Forward では FXAA、MSAA または TAA を選べる。 計画 G8。

## Example 132

`SSAOPass`

[ゲーム側の作例](../examples/skeleton-surface-scatter/README.md)

```csharp
using Engine.Rendering.Vulkan;
_ = new SkeletonPostSettings { AmbientOcclusion = new(Radius: .6f, Strength: .55f, HalfResolution: true) };
```

## Example 133

`GTAOPass`

無し。FORWARD_GTAO_UNSUPPORTED。画面空間 AO には骨組みの SkeletonPostSettings.AmbientOcclusion で SSAO を選べる。 計画 G8。

[ゲーム側の作例](../examples/skeleton-surface-scatter/README.md)

## Example 134

`BokehPass / DepthOfField`

[ゲーム側の作例](../examples/tonemap/README.md#forward-lens-effects)

```csharp
using Engine.Rendering.Vulkan;
var bokeh = new ForwardBokehSettings(4f, .025f, .01f);
```

## Example 135

`OutlinePass`

[ゲーム側の作例](../examples/tonemap/README.md#forward-lens-effects)

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
var views = ForwardSelectionOutline.SelectionView("outline", ForwardCamera.Game, 1920, 1080, new uint[] { 1 });
```

## Example 136

`LUTPass / LUTCubeLoader`

[ゲーム側の作例](../examples/tonemap/README.md#forward-lens-effects)

```csharp
using Engine.Rendering.Vulkan;
System.Func<string, ColorLut> cook = ColorLut.Cook;
_ = ColorLutLayout.Stacked2D;
```

## Example 137

`MotionBlurPass`

[ゲーム側の作例](../examples/tonemap/README.md#forward-lens-effects)

```csharp
using Engine.Rendering.Vulkan;
var blur = new ForwardMotionBlurSettings(Strength: .5f, Samples: 8);
```

## Example 138

`vignette / chromatic aberration / film grain`

[ゲーム側の作例](../examples/tonemap/README.md#glsl-display)

```csharp
using Engine.Rendering;
var glsl = GlslInputs.ScreenPost(new ShaderGraphBuilder(), displayColor: true);
```

## Example 139

`WebGLRenderTarget / setRenderTarget / layers`

[ゲーム側の作例](../examples/render-views/README.md)

```csharp
using Engine.Rendering;
var monitor = new RenderView2D("monitor", ForwardCamera.Game, RenderViewExtent.Fixed(512, 288), ExcludeReaders: true);
var views = new RenderViews([monitor], [new("screen", null, monitor.Id)]);
```

## Example 140

`raster MRT / WebGLMultipleRenderTargets`

```csharp
using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
var targets = new ColorPipelineBuilder(); // PostModule.ConfigureTargets の targets
targets.RasterOutput("inkNormal", RenderImageFormat.Rgba16Float, Vector4.Zero);
var graph = new ShaderGraphBuilder();
var post = GlslInputs.Post(graph);
post.BindRasterOutput("inkNormal");
_ = post.CompilePost("uniform sampler2D inkNormal; void mainImage(out vec4 c, in vec2 p) { c = textureLod(inkNormal, vUv, 0.0); }");
// 材質の GLSL：layout(location = 1) out vec4 inkNormal;
```

## Example 141

`Compute MRT / layout(location)`

[ゲーム側の作例](../examples/threejs-discoverability/README.md#glsl-numerical-targets)

```csharp
var shader = new RenderShaderBuilder(RenderShaderKind.Compute);
var pair = shader.BuildGlslPassPair("pair", "layout(location=0) out vec4 positions; layout(location=1) out vec4 velocities; void main(){ positions=vec4(vUv,0.0,1.0); velocities=vec4(0.0); }");
```

## Example 142

`gl_FragDepth`

[ゲーム側の作例](../examples/threejs-discoverability/README.md#glsl-fragment-depth)

```csharp
using Engine.Rendering;
var graph = new ShaderGraphBuilder();
var rgba = GlslInputs.Material(graph, graph.Constant(0f)).CompileMaterial("void main(){ gl_FragColor=vec4(0.0,1.0,0.0,1.0); gl_FragDepth=0.125; }");
_ = graph.BuildSurface("frontDepth", GlslOutputs.Material(graph, rgba));
```

## Example 143

`GPUComputationRenderer / compute() substeps`

[ゲーム側の作例](../examples/threejs-discoverability/README.md#glsl-numerical-targets)

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
System.Action<RenderAuthoringComposer> configure = composer => {
    var target = composer.Resources.GlslTarget("position", 8, 8, previousFrame: "previousPosition");
    var shader = new RenderShaderBuilder(RenderShaderKind.Compute);
    var glsl = GlslInputs.Pass(shader.Graph);
    glsl.BindResource("previousPosition", shader.NumericHistory("previousPosition", target.PreviousFrame!));
    var next = glsl.CompilePass("uniform sampler2D previousPosition; void main(){ gl_FragColor=texture(previousPosition,vUv)+vec4(0.125,0.0,0.0,0.0); }");
    composer.ComputeGlslSteps("advance", target, shader.Build("advance", next), 4);
};
```

## Example 144

`texture.needsUpdate / texture.addUpdateRange`

[ゲーム側の作例](../examples/runtime-video-texture/README.md)

```csharp
using Engine.Rendering.Vulkan;
System.Action<ForwardRenderer> update = renderer => renderer.UploadTextureRgba8("screen",0,0,1,1,[255,192,32,255]);
```

## Example 145

`VideoTexture`

[ゲーム側の作例](../examples/runtime-video-texture/README.md)

```csharp
using Engine.Rendering.Vulkan;
System.Action<ForwardRenderer, MediaFoundationVideo, System.TimeSpan> tick = (renderer, video, elapsed) => { if (video.Advance(elapsed)) renderer.UploadTextureRgba8("monitor",video.Pixels); };
```

## Example 146

`KTX2Loader / KTX2 / BasisTextureLoader`

[ゲーム側の作例](../examples/threejs-discoverability/README.md#texture)

```csharp
using Engine.Assets;
using Engine.Rendering;
// var texture = CompressedTextureImporter.ImportFile("assets/base.ktx2", opaque: true);
_ = Texture2DAsset.FromBlockCompressed(4, 4, TextureStorageFormat.Bc1Rgb, TextureColorSpace.Srgb, TextureSampler.Legacy(TextureFilter.Linear, TextureAddress.Repeat, false), [new byte[8]]);
```

## Example 147

`DataArrayTexture / Data3DTexture / sampler2DArray / sampler3D`

[ゲーム側の作例](../examples/threejs-discoverability/README.md#glsl-numerical-targets)

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
System.Action<RenderAuthoringComposer> configure = composer => {
    var asset = new Texture3DAsset(1, 1, 2, [new float[] { 0, 0, 0, 1, 1, 1, 1, 1 }]);
    var data = composer.Resources.DataTexture("fog", asset);
    var shader = new RenderShaderBuilder(RenderShaderKind.Compute);
    var glsl = GlslInputs.Pass(shader.Graph);
    shader.BindGlslDataTexture(glsl, "fog", data);
    var rgba = glsl.CompilePass("uniform sampler3D fog; void main(){ gl_FragColor=texture(fog,vec3(vUv,0.5)); }");
    composer.Compute("fog", composer.Resources.GlslTarget("fogValue", 8, 8), shader.Build("fog", rgba));
};
```

## Example 148

`Texture mip selection / minFilter`

[ゲーム側の作例](../examples/image-texture-lod/README.md)

```csharp
using Engine.Rendering;
var graph = new ShaderGraphBuilder();
var image = graph.Texture2D("image");
var uv = graph.Constant(System.Numerics.Vector2.Zero);
var sampled = graph.SampleImage(image, uv);
```

## Example 149

`Texture.anisotropy / getMaxAnisotropy`

[ゲーム側の作例](../examples/image-texture-lod/README.md)

```csharp
using Engine.Rendering;
var sampler = new TextureSampler(TextureFilter.Linear, TextureFilter.Linear, TextureMipFilter.Linear) { Anisotropy = 16 };
```

## Example 150

`MeshStandardMaterial.roughnessMap / metalnessMap`

[ゲーム側の作例](../examples/standard-pbr-maps/README.md)

```csharp
using Engine.Rendering;
var image = new Texture2DAsset(1,1,[255,140,205,255],TextureColorSpace.Data);
var maps = new ForwardPbrMaps { MetallicRoughness = new(image) };
```

## Example 151

`MeshStandardMaterial.aoMap`

[ゲーム側の作例](../examples/standard-pbr-maps/README.md)

```csharp
using Engine.Rendering;
var image = new Texture2DAsset(1,1,[200,0,0,255],TextureColorSpace.Data);
var maps = new ForwardPbrMaps { Occlusion = new(image), OcclusionStrength = .8f };
```

## Example 152

`Texture.offset / repeat / rotation / center`

[ゲーム側の作例](../examples/standard-pbr-maps/README.md)

```csharp
using Engine.Rendering;
using System.Numerics;
var center = new Vector2(.5f);
var offset = new Vector2(.1f, 0);
float rotation = .3f, repeat = 2;
float c = System.MathF.Cos(rotation), s = System.MathF.Sin(rotation);
var transformedCenter = repeat * new Vector2(c * center.X + s * center.Y, -s * center.X + c * center.Y);
var transform = new TextureUvTransform(offset + center - transformedCenter, new(repeat), rotation);
var maps = new ForwardPbrMaps { BaseTransform = transform };
```

## Example 153

`MeshStandardMaterial.alphaMap / alphaTest / transparent`

[ゲーム側の作例](../examples/glsl-shadow-visibility/README.md)

```csharp
using Engine.Rendering;
var material = new ForwardMaterial("mask",System.Numerics.Vector4.One,0,.5f,[255,255,255,255],new string('0',64),"Mask") { PbrMaps = new(), AlphaCutoff = .5f };
```

## Example 154

`BufferGeometry.computeTangents / computeMikkTSpaceTangents`

[ゲーム側の作例](../examples/standard-pbr-maps/README.md)

```csharp
using Engine.Rendering;
var mesh = RenderMeshTangents.GenerateMikkTSpace(ForwardGeometry.Quad());
```

## Example 155

`Reflector`

[ゲーム側の作例](../examples/render-views/README.md#平面の鏡)

```csharp
using Engine.Rendering;
using System.Numerics;
var plane = new RenderPlanarReflection(1, Vector3.Zero, Vector3.UnitY, .001f);
var view = RenderPlanarReflector.View("floor", plane, RenderViewExtent.Fixed(960, 540));
var projection = RenderPlanarReflector.TextureProjection(ForwardCamera.Game, plane);
```

## Example 156

`setViewport / setScissor`

[ゲーム側の作例](../examples/render-views/README.md#複数の-viewport)

```csharp
using Engine.Rendering;
var left = new RenderOutputView("left", ForwardCamera.Game, new(0, 0, 960, 1080));
var right = new RenderOutputView("right", ForwardCamera.Game, new(960, 0, 960, 1080), new RenderViewportRect(980, 20, 920, 1040));
var views = RenderViews.ForOutput([left, right]);
```

## Example 157

`GLSL uint / floatBitsToUint`

[ゲーム側の作例](../examples/glsl-shader/README.md#integer-hash)

```csharp
using Engine.Rendering;
var graph = new ShaderGraphBuilder();
var glsl = GlslInputs.Material(graph, graph.Constant(0f));
var output = glsl.CompileMaterial("void main(){uint x=floatBitsToUint(1.0);gl_FragColor=vec4(float(x>>23u)/127.0,0.0,0.0,1.0);}");
var shader = graph.BuildSurface("integerHash", GlslOutputs.Material(graph, output));
```

## Example 158

`GLSL while / do / dynamic for`

[ゲーム側の作例](../examples/glsl-shader/README.md#bounded-runtime-loops)

```csharp
using Engine.Rendering;
var graph = new ShaderGraphBuilder();
var glsl = GlslInputs.Pass(graph);
glsl.RuntimeLoopIterationLimit = 64;
var color = glsl.CompilePass("void main(){float x=0.0;while(x<vUv.x)x+=0.125;gl_FragColor=vec4(x,engineLoopLimitReached?1.0:0.0,0.0,1.0);}");
var shader = graph.Build("boundedLoop", color);
```

## Example 159

`GLSL struct / arrays / mat4 / inverse`

[ゲーム側の作例](../examples/glsl-shader/README.md#arrays-structs-and-square-matrices)

```csharp
using Engine.Rendering;
var graph = new ShaderGraphBuilder();
var glsl = GlslInputs.Pass(graph);
glsl.BindArray("weights", graph.Uniform<ShaderFloat>("first"), graph.Uniform<ShaderFloat>("second"));
var color = glsl.CompilePass("uniform float weights[2]; struct Light { float weight; }; void main(){Light light=Light(weights[1]); mat4 m=inverse(mat4(2.0)); gl_FragColor=vec4(light.weight*m[0][0],0.0,0.0,1.0);}");
var shader = graph.Build("aggregates", color);
```

## Example 160

`Triplanar / biplanar`

[ゲーム側の作例](../examples/skeleton-stream-techniques/README.md)

```csharp
using Engine.Rendering;
var g = new ShaderGraphBuilder();
var glsl = GlslInputs.Material(g, g.Constant(0f));
glsl.BindResource("detail", g.StorageBuffer("detail", TextureMipFilter.Linear));
var rgba = glsl.CompileMaterial("""
#include "llmge/noise-v1.glsl"
uniform sampler2D detail;
void main(){
  vec3 p = vWorldPosition;
  vec3 w = abs(normalize(vNormal));
  vec3 r = vec3(textureNoTile(detail,p.zy).r, textureNoTile(detail,p.xz).r, textureNoTile(detail,p.xy).r);
  gl_FragColor = vec4(vec3(dot(w, r) / max(dot(w, vec3(1)), 0.001)), 1);
}
""");
_ = g.BuildSurface("projection", GlslOutputs.Material(g, rgba));
```

## Example 161

`God rays / light shafts`

[ゲーム側の作例](../examples/skeleton-halfres-shafts/README.md)

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
var graph = new ShaderGraphBuilder();
var glsl = GlslInputs.ScreenPass(graph);
glsl.BindShadow("sunDepth", graph.ShadowCascades2D("sunDepth", RenderShadowFilter.Interpolated));
var rgba = glsl.CompilePass("uniform sampler2D sceneDepth; uniform sampler2DShadow sunDepth; void main() { float z = texture(sceneDepth, vUv).r; gl_FragColor = vec4(shadowVisibility(sunDepth, vec3(0.0,z,0.0))); }");
var targets = new ColorPipelineBuilder();
var rays = targets.GlslScreenTarget("rays", 1);
using var cooker = ShaderDevelopmentCooker.CreateDeclarationCapture();
var package = cooker.Cook(rays.BuildGlslPass(graph, "shadowSample", rgba), RenderShaderKind.Compute).Package;
targets.Compute("ray", package, rays, samples: new System.Collections.Generic.Dictionary<string, ColorSampleBinding> { ["sceneDepth"] = ColorSampleBinding.Depth(), ["sunDepth"] = ColorSampleBinding.ForwardDirectionalShadow("sun") });
_ = targets.Build(targets.ToneMap("tone", targets.SceneColor));
```

## Example 162

`Caustics`

[ゲーム側の作例](../examples/skeleton-stream-techniques/README.md)

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
System.Action<ColorPipelineBuilder, System.Func<ShaderProgram, PostShaderPackage>> configure = (targets, cook) => {
    var field = targets.GlslTarget("caustics", 128, 128, TextureFilter.Linear, TextureAddress.Repeat);
    var g = new ShaderGraphBuilder();
    var pass = GlslInputs.Pass(g);
    var color = pass.CompilePass("void main(){ float x = sin(25.132741*vUv.x); gl_FragColor = vec4(exp(-16.0*x*x),0,0,1); }");
    targets.Compute("caustics", cook(field.BuildGlslPass(g, "caustics", color)), field);
    targets.MaterialField("ground", "caustics", field, address: TextureAddress.Repeat);
};
```

## Example 163

`CSM / Cascaded Shadow Maps / SunLight`

[ゲーム側の作例](../examples/skeleton-stream-techniques/README.md)

```csharp
using Engine.Rendering;
_ = ForwardLightShadow.DirectionalCascades([6f, 18f, 42f]);
```

## Example 164

`ShaderMaterial.uniforms / ShaderPass.uniforms`

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
var graph = new ShaderGraphBuilder();
var glsl = GlslInputs.Post(graph);
glsl.BindResource("noise", graph.PostTexture2D("noise", ShaderSemantic.None));
_ = glsl.CompilePost("uniform sampler2D noise; void mainImage(out vec4 c, in vec2 p) { c = textureLod(noise, vUv, 0.0); }");
var noise = new Texture2DAsset(1, 1, [128, 64, 32, 255], TextureColorSpace.Data);
System.Func<ColorPipelineBuilder, SkeletonPostPass> configure = targets => new(targets.SceneColor,
    Samples: new Dictionary<string, ColorSampleBinding> { ["noise"] = ColorSampleBinding.Texture(noise) });
System.Action<AuthorShaderComposition> setGain = composition => composition.QueuePostShaderValue("gain", ShaderValueType.Float, new(0.8f, 0, 0, 0));
_ = (configure, setGain);
```

## Example 165

`projectionMatrix * viewMatrix in a fragment shader`

```csharp
using Engine.Rendering;
var g = new ShaderGraphBuilder();
var glsl = GlslInputs.Material(g, g.Constant(0f));
glsl.BindMaterialCameraProjection();
var rgba = glsl.CompileMaterial("""
void main() {
    vec4 clip = cameraViewProjection * vec4(vWorldPosition, 1.0);
    gl_FragColor = vec4(vec3(clip.z / max(clip.w, 0.001)), 1.0);
}
""");
_ = g.BuildSurface("clipDepth", GlslOutputs.Material(g, rgba));
```

## Example 166

`OrthographicCamera / DepthTexture.compareFunction`

[ゲーム側の作例](../examples/three-blend-cube/README.md)

```csharp
using Engine.Three;
var renderer = new THREE.WebGLRenderer();
var depth = new THREE.DepthTexture(64, 64, THREE.FloatType) { compareFunction = THREE.LessEqualCompare };
var target = new THREE.WebGLRenderTarget(64, 64, new() { depthTexture = depth, depthBuffer = true });
var camera = new THREE.OrthographicCamera(-2, 2, 2, -2, 0, 8);
camera.position.set(0, 4, 3);
camera.lookAt(0, 0, 0);
renderer.setRenderTarget(target);
renderer.render(new THREE.Scene(), camera);
renderer.setRenderTarget(null);
renderer.render(new THREE.Scene(), new THREE.PerspectiveCamera());
_ = renderer.CaptureDraws();
```

## Example 167

`WebGLRenderTarget.texture / DepthTexture in a later material`

```csharp
using Engine.Rendering;
var g = new ShaderGraphBuilder();
var glsl = GlslInputs.Material(g, g.Constant(0f));
var rgba = glsl.CompileTranslucentMaterial("""
uniform sampler2D opaqueColor;
uniform sampler2D opaqueViewDepth;
void main() {
    float depth = texture(opaqueViewDepth, vScreenUv).r;
    vec3 color = texture(opaqueColor, vScreenUv).rgb;
    gl_FragColor = vec4(color, step(vViewDepth, depth) * 0.5);
}
""");
_ = g.BuildSurface("sampleOpaque", GlslOutputs.TranslucentMaterial(g, rgba));
```

## Example 168

`GLSL refract / reflect`

```csharp
using Engine.Rendering;
var g = new ShaderGraphBuilder();
var glsl = GlslInputs.Material(g, g.Constant(0f));
var rgba = glsl.CompileMaterial("""
void main() {
    vec3 direction = refract(-normalize(vViewDirection), normalize(vNormal), 0.8);
    gl_FragColor = vec4(abs(direction), 1.0);
}
""");
_ = g.BuildSurface("directionColor", GlslOutputs.Material(g, rgba));
```

## Example 169

`LightShadow.mapSize / bias for custom cascades`

```csharp
using Engine.Rendering;
System.Func<RenderDirectionalShadow, ForwardLightShadow> bind = ForwardLightShadow.ProjectedDirectionalCascades;
_ = bind;
```

## Example 170

`PCFSoftShadowMap / LightShadow.radius with cascades`

```csharp
using Engine.Rendering;
_ = ForwardLightShadow.DirectionalCascades([6f, 16f, 42f], mapSize: 2048, pcfRadius: 2);
```

## Example 171

`LightShadow.autoUpdate / needsUpdate`

```csharp
using System.Numerics;
using Engine.Rendering;
var sun = RenderLight.Directional("sun", Vector3.Normalize(new Vector3(.4f, 1, .2f)), Vector3.One, 2, castShadow: true);
var lens = Matrix4x4.CreateOrthographic(80, 80, .5f, 400);
lens.M22 = -lens.M22;
var view = Matrix4x4.CreateLookTo(sun.DirectionToLight * 200, -sun.DirectionToLight, Vector3.UnitY);
// autoUpdate = false: keep the map; increase Revision to draw it again (needsUpdate = true).
var far = new RenderShadowCascade("far", view * lens, 2048, 0, 270, .0004f) { Update = RenderShadowMapUpdate.Manual, Revision = 1 };
var shadow = ForwardLightShadow.ProjectedDirectionalCascades(new RenderDirectionalShadow("sun-maps", "main", sun, ForwardCamera.Patch, [far]));
```

## Example 172

`sampler2DShadow / PCFShadowMap`

```csharp
using System.Numerics;
using Engine.Rendering;
var sun = RenderLight.Directional("sun", Vector3.Normalize(new Vector3(.4f, 1, .2f)), Vector3.One, 2, castShadow: true);
var lens = Matrix4x4.CreateOrthographic(20, 20, .5f, 400);
lens.M22 = -lens.M22;
var view = Matrix4x4.CreateLookTo(sun.DirectionToLight * 200, -sun.DirectionToLight, Vector3.UnitY);
var near = new RenderShadowCascade("near", view * lens, 2048, 0, 10, .0004f, PcfRadius: 1);
// Far maps can use pcfRadius 0: one tap, like a single shadow2D lookup.
var far = new RenderShadowCascade("far", view * lens, 2048, 10, 270, .0004f, PcfRadius: 0);
var shadow = ForwardLightShadow.ProjectedDirectionalCascades(
    new RenderDirectionalShadow("sun-maps", "main", sun, ForwardCamera.Patch, [near, far], .1f, RenderShadowFilter.Interpolated).WithComparisonSampler());
```

## Example 173

`Cheaper shadow lookups while rendering a reflection`

```csharp
using System.Numerics;
using Engine.Rendering;
var plane = new RenderPlanarReflection(700, Vector3.Zero, Vector3.UnitY, .003f);
// One bilinear 2x2 lookup per sampled cascade in the reflection.
var reflection = RenderPlanarReflector.View("water-reflection", plane, RenderViewExtent.Fixed(512, 288))
    with { ShadowPcfRadius = 0 };
```

## Example 174

`Cheaper shadow lookup in one material`

```csharp
using Engine.Rendering;
var foliage = new ForwardMaterial("foliage", new(.2f, .5f, .15f, 1), 0, .8f,
    [255, 255, 255, 255], new string('0', 64), "Foliage") { ShadowPcfRadius = 0 };
```

## Example 175

`object.layers for shadow cascades`

[ゲーム側の作例](../examples/skeleton-retained-forest/README.md)

```csharp
using System.Numerics;
using Engine.Rendering;
var sun = RenderLight.Directional("sun", Vector3.Normalize(new Vector3(.4f, 1, .2f)), Vector3.One, 2, castShadow: true);
var lens = Matrix4x4.CreateOrthographic(20, 20, .5f, 400);
lens.M22 = -lens.M22;
var view = Matrix4x4.CreateLookTo(sun.DirectionToLight * 200, -sun.DirectionToLight, Vector3.UnitY);
// Layer 1 is every unlisted instance. Pebbles (object 201) use layer 2 and are drawn only into the near map.
var near = new RenderShadowCascade("near", view * lens, 2048, 0, 10) { Layers = 1 | 2 };
var far = new RenderShadowCascade("far", view * lens, 2048, 10, 270) { Layers = 1 };
var shadow = new RenderDirectionalShadow("sun-maps", "main", sun, ForwardCamera.Patch, [near, far])
    .WithInstanceLayers([new RenderViewInstanceLayers(201, 2)]);
```

## Example 176

`ShadowMaterial`

[ゲーム側の作例](../examples/skeleton-basic-gaps/README.md)

```csharp
using Engine.Rendering;
using System.Numerics;
var floor = ForwardMaterial.Shadow("floor", new Vector3(0, 0, 0), .5f);
```

## Example 177

`Changing a material uniform before rendering a view`

```csharp
using System.Numerics;
using Engine.Rendering;
// GLSL material: uniform vec4 uRenderView; ... if (uRenderView.x > 0.5) { /* cheaper reflection branch */ }
var plane = new RenderPlanarReflection(700, Vector3.Zero, Vector3.UnitY, .003f);
var reflection = RenderPlanarReflector.View("water-reflection", plane, RenderViewExtent.Fixed(512, 288))
    with { MaterialValues = new Vector4(1, 0, 0, 0) };
```

## Example 178

`Material.alphaToCoverage`

[ゲーム側の作例](../examples/forward-msaa/README.md)

```csharp
using Engine.Rendering;
var g = new ShaderGraphBuilder();
var glsl = GlslInputs.Material(g, g.Constant(0f));
_ = g.BuildAlphaToCoverageSurface("cutout", glsl.CompileLitMaterial("void main() { materialOpacity = vUv.x; }"));
_ = new ForwardRasterState { AlphaToCoverage = true };
```

## Example 179

`HalfFloatType main render target`

[ゲーム側の作例](../examples/forward-msaa/README.md)

```csharp
using Engine.Rendering;
var settings = new RenderPipelineSettings { HdrColor = RenderHdrColorFormat.Rgba16Float };
settings.Validate();
```

## Example 180

`InstancedMesh.setMatrixAt / instanceMatrix.needsUpdate / updateRange / frustumCulled / LOD`

[ゲーム側の作例](../examples/retained-instances/README.md#static-instances-in-the-game-skeleton)

```csharp
using System.Numerics;
using Engine.Rendering;
var scene = new RenderSceneBuilder();
var mesh = scene.CreateGeometry(ForwardGeometry.Quad("tile"));
var material = scene.CreateOpaqueMaterial("paint", Vector4.One);
scene.AddInstances("tiles", mesh.Id, material.Id, [Matrix4x4.Identity, Matrix4x4.Identity], 100);
scene.SetInstanceTransforms("tiles", 1, [Matrix4x4.CreateTranslation(0, 1, 0)]);
```

## Example 181

`Camera.layers / camera.layers.set / customDepthMaterial / shadow proxy LOD`

[ゲーム側の作例](../examples/skeleton-retained-forest/README.md)

```csharp
using System.Numerics;
using Engine.Rendering;
// Register the detailed and optional proxy meshes and both materials before adding the set.
var forest = new RetainedInstanceSet("forest", "tree", "treeColor", [Matrix4x4.Identity], 101)
{
    Layers = 2,
    ShadowCaster = new RetainedShadowCaster("treeDepth", "crossed-cards")
};
var reflection = new RenderView2D("reflection", ForwardCamera.Patch, RenderViewExtent.Fixed(512, 288), Layers: 2);
var views = new RenderViews([reflection]).WithMainLayers(1 | 2);
```

## Example 182

`CanvasTexture / ShaderMaterial.uniforms sampler2D`

[ゲーム側の作例](../examples/glsl-lit-material/README.md)

```csharp
using Engine.Rendering;
var graph = new ShaderGraphBuilder();
var glsl = GlslInputs.Material(graph, graph.Constant(0f));
const string name = "noise";
glsl.BindResource(name, graph.Texture2D(name, ShaderSemantic.None));
var data = new Texture2DAsset(1, 1, [128, 0, 0, 255], TextureColorSpace.Data);
_ = new MaterialProgramBinding("terrain", textures: new Dictionary<string, Texture2DAsset> { [name] = data });
```

## Example 183

`OrthographicCamera`

```csharp
using System.Numerics;
using Engine.Rendering;
var camera = ForwardCamera.Game;
var lens = Matrix4x4.CreateOrthographic(12, 7, .1f, 100);
lens.M22 = -lens.M22;
camera = camera with { Orthographic = true, ViewProjection = Matrix4x4.CreateLookAt(camera.Eye, camera.Eye - camera.ViewDirection, Vector3.UnitY) * lens };
camera.Validate();
```

## Example 184

`Raycaster`

```csharp
using Engine.Rendering;
var ray = PointerInput.Ray(ForwardCamera.Game, new Engine.Rendering.PointerSample(32768, 32768));
```

## Example 185

`MeshSurfaceSampler / scatter / pebbles`

[ゲーム側の作例](../examples/skeleton-surface-scatter/README.md)

```csharp
using Engine.Rendering;
var terrain = new TerrainHeightfield(3, 3, -2000, -2000, 2000, [0, 0, 0, 0, 280, 0, 0, 0, 0]);
var settings = new SurfaceScatterOptions(117u, new(32, 256, 8), new(-.5f, 1, .6f)) {
    Count = 32, MinimumDistance = .16f, MinimumScale = .08f, MaximumScale = .18f,
    NormalAlignment = .9f, MaximumTiltRadians = .1f, MinimumEmbed = .15f, MaximumEmbed = .35f
};
var scatter = SurfaceScatter.Scatter(terrain, settings);
var stones = new RetainedInstanceSet("pebbles", "mesh", "stone", scatter.Transforms.Span, 1);
```

## Example 186

`ImprovedNoise / TerrainGenerator`

[ゲーム側の作例](../examples/skeleton-terrain-height/README.md)

```csharp
using Engine.Rendering;
var terrain = new TerrainHeightfield(3, 3, -2000, -2000, 2000, [0, 0, 0, 0, 280, 0, 0, 0, 0]);
var patch = TerrainMeshBuilder.Patch(terrain, "hills", 0, 0, 2);
```

## Example 187

`InstancedMesh / wind grass`

[ゲーム側の作例](../examples/skeleton-gpu-grass/README.md)

```csharp
using Engine.Rendering;
var ground = new TerrainHeightfield(3, 3, -2000, -2000, 2000, [0, 0, 0, 0, 280, 0, 0, 0, 0]);
_ = new RenderGrassPopulation(ground, 48, 4, 800, 0, 0, 380, 320, new int[3], 0,
    [new("nearA", "green"), new("nearB", "green"), new("nearA", "olive"), new("nearB", "olive")]);
```

## Example 188

`LightProbe / local diffuse probe / reflection probe`

[ゲーム側の作例](../examples/skeleton-static-probe/README.md)

```csharp
using System.Numerics;
using Engine.Rendering.Vulkan;
var capture = new StaticDiffuseProbeCaptureOptions("canopy", new Vector3(0, 1, 0), 5, 24, StaticDiffuseProbeSource.DirectAndEmissionOnly);
// Pass capture, the receiver material, program, sampler and capture scene to SceneDraw.DiffuseProbe.
```

## Example 189

`Volumetric clouds / aerial perspective / cloud shadows`

[ゲーム側の作例](../examples/skeleton-atmosphere-clouds/README.md)

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
var air = (RenderAuthoringComposer c, IRenderScreenOutputs scene, AtmosphereModel model) =>
    AtmosphereAuthoring.Build(c, scene, model, "air", new()).Output;
```

## Example 190

`TRAANode`

[ゲーム側の作例](../examples/taa-render-views/README.md)

```csharp
using Engine.Rendering.Vulkan;
var taa = new ForwardTemporalAntialiasingSettings { AppearancePolicy = ForwardTaaAppearancePolicy.PreserveOnValueChange };
```

## Example 191

`scene.add / scene.remove`

```csharp
using System.Numerics;
using Engine.Rendering;
var scene = new RenderSceneBuilder();
var mesh = scene.CreateGeometry(ForwardGeometry.Quad("tile"));
var material = scene.CreateOpaqueMaterial("paint", Vector4.One);
var actor = scene.CreateInstance("actor", mesh, material, Matrix4x4.Identity, 1);
scene.Remove(actor);
```

## Example 192

`Object3D.position / matrixAutoUpdate`

```csharp
using System.Numerics;
using Engine.Rendering;
var scene = new RenderSceneBuilder();
var mesh = scene.CreateGeometry(ForwardGeometry.Quad("tile"));
var material = scene.CreateOpaqueMaterial("paint", Vector4.One);
var actor = scene.CreateInstance("actor", mesh, material, Matrix4x4.Identity, 1);
scene.SetTransform(actor, Matrix4x4.CreateTranslation(1, 0, 0));
```

## Example 193

`material.needsUpdate`

```csharp
using System.Numerics;
using Engine.Rendering;
var scene = new RenderSceneBuilder();
var material = scene.CreateOpaqueMaterial("paint", Vector4.One);
scene.SetMaterialRoughness(material, .7f);
```

## Example 194

`BufferGeometryUtils.mergeGeometries`

[ゲーム側の作例](../examples/forward-raster-state/README.md#静的メッシュを結合する)

```csharp
using System.Numerics;
using Engine.Rendering;
var merged = ForwardGeometry.MergeMeshes("tiles", [(ForwardGeometry.Quad("left"), Matrix4x4.CreateTranslation(-1, 0, 0)), (ForwardGeometry.Quad("right"), Matrix4x4.CreateTranslation(1, 0, 0))]);
var scene = new RenderSceneBuilder().AddMesh(merged);
scene.AddOpaqueMaterial("paint", Vector4.One).AddInstance("tiles", merged.Id, "paint", Matrix4x4.Identity, 1);
```

## Example 195

`render once to a render target / CanvasTexture / procedural texture bake / DataTexture + generateMipmaps`

[ゲーム側の作例](../examples/skeleton-texture-bake/README.md)

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;
var targets = new ColorPipelineBuilder();
var baked = targets.StaticDataTexture("gravel", 2, 2, "seed=2;generator=v1",
    () => [.1f, 0, 0, 1, .5f, 0, 0, 1, .5f, 0, 0, 1, .1f, 0, 0, 1],
    mipFilter: TextureMipFilter.Linear, address: TextureAddress.Repeat);
targets.MaterialField("ground", "detail", baked, address: TextureAddress.Repeat);
// GPU: declare GlslTarget with mipFilter, Cook its CompilePass, then register
// Compute with RenderComputeUpdateMode.WhenInputsChange and bind via MaterialField.
```

## Example 196

`EffectComposer / half-size render target`

[ゲーム側の作例](../examples/skeleton-halfres-shafts/README.md)

```csharp
using Engine.Three;
using Engine.Three.Addons;
var renderer = new THREE.WebGLRenderer();
var window = THREE.window;
var target = new THREE.WebGLRenderTarget(window.innerWidth / 2, window.innerHeight / 2,
    new() { type = THREE.HalfFloatType, depthBuffer = false, minFilter = THREE.LinearFilter });
var composer = new EffectComposer(renderer, target);
composer.addPass(new RenderPass(new THREE.Scene(), new THREE.PerspectiveCamera()));
composer.addPass(new ShaderPass(new ShaderPassParameters
{
    fragmentShader = "uniform sampler2D tDiffuse; varying vec2 vUv; void main() { gl_FragColor = texture2D(tDiffuse, vUv); }"
}));
composer.addPass(new OutputPass());
renderer.setAnimationLoop(() =>
{
    target.setSize(System.Math.Max(1, window.innerWidth / 2), System.Math.Max(1, window.innerHeight / 2));
    composer.render();
});
_ = renderer.CaptureDraws();
if (target.width != (int)window.innerWidth / 2) throw new System.InvalidOperationException();
```

## Example 197

`ShaderMaterial`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
var material = new Engine.Three.THREE.ShaderMaterial(new() { uniforms = new() { ["uTime"] = new(0f) } });
material.uniforms["uTime"].value = 1f;
```

## Example 198

`setRenderTarget`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
var renderer = new Engine.Three.THREE.WebGLRenderer();
var target = new Engine.Three.THREE.WebGLRenderTarget(256, 256, new() { type = Engine.Three.THREE.HalfFloatType });
renderer.setRenderTarget(target);
```

## Example 199

`InstancedMesh`

[ゲーム側の作例](../examples/three-river-foam/README.md)

```csharp
using Engine.Three;
var material = new THREE.MeshStandardMaterial(new() { transparent = true, opacity = 0.6, depthWrite = false });
var mesh = new THREE.InstancedMesh(new THREE.BoxGeometry(), material, 2);
mesh.setMatrixAt(0, new THREE.Matrix4());
mesh.instanceMatrix.needsUpdate = true;
mesh.setColorAt(0, new THREE.Color(0x90bcc0));
mesh.instanceColor.needsUpdate = true;
```

## Example 200

`Frustum / Plane / Sphere (Three)`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
var camera = new THREE.PerspectiveCamera(50, 1.5, 0.1, 100);
var mesh = new THREE.Mesh(new THREE.BoxGeometry(), new THREE.MeshBasicMaterial());
var frustum = new THREE.Frustum().setFromProjectionMatrix(new THREE.Matrix4().multiplyMatrices(camera.projectionMatrix, camera.matrixWorldInverse));
bool visible = frustum.intersectsObject(mesh);
```

## Example 201

`InstancedInterleavedBuffer / InterleavedBufferAttribute per instance`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
var rows = new float[16 * 8];
var buffer = new THREE.InstancedInterleavedBuffer(rows, 8);
var geometry = new THREE.InstancedBufferGeometry();
geometry.setAttribute("iOffset", new THREE.InterleavedBufferAttribute(buffer, 3, 0));
rows[0] = 1;
buffer.needsUpdate = true;
```

## Example 202

`BufferGeometry.setDrawRange / drawRange`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
var geometry = new THREE.PlaneGeometry(1, 1, 4, 4);
geometry.setDrawRange(0, 6);
```

## Example 203

`Color.setStyle / setHex / getHSL / offsetHSL`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
var color = new THREE.Color("#ff8800").offsetHSL(0.1, 0, 0);
var hsl = color.getHSL(new THREE.HSL());
```

## Example 204

`Box3.setFromObject / expandByObject`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
var group = new Engine.Three.THREE.Group();
group.add(new Engine.Three.THREE.Mesh(new Engine.Three.THREE.BoxGeometry(), new Engine.Three.THREE.ShaderMaterial()));
var box = new Engine.Three.THREE.Box3().setFromObject(group);
var size = box.getSize(new Engine.Three.THREE.Vector3());
```

## Example 205

`Object3D.userData / isMesh / castShadow / receiveShadow`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
var lamp = new Engine.Three.THREE.Object3D();
lamp.userData["base"] = lamp.position.y;
lamp.position.y = lamp.userData["base"] + 0.6;
```

## Example 206

`WebGLRenderer.capabilities.getMaxAnisotropy`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
var renderer = new Engine.Three.THREE.WebGLRenderer();
var anisotropy = renderer.capabilities.getMaxAnisotropy();
_ = (renderer.capabilities.maxTextureSize, renderer.capabilities.maxAttributes, renderer.capabilities.maxTextures, renderer.capabilities.maxSamples);
```

## Example 207

`Matrix4.decompose / Matrix4.compose / Object3D.quaternion`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
var translation = new THREE.Matrix4().makeTranslation(2, 3, 4);
var rotation = new THREE.Matrix4().makeRotationZ(System.Math.PI / 2);
var matrix = new THREE.Matrix4().multiplyMatrices(translation, rotation);
var point = new THREE.Vector3(1, 0, 0).applyMatrix4(matrix);
point.applyMatrix4(matrix.clone().invert());
if (System.Math.Abs(point.x - 1) > 1e-5 || System.Math.Abs(point.y) > 1e-5)
    throw new System.InvalidOperationException();
```

## Example 208

`Uniform.value.set / ShaderPass.uniforms`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
double width = 1280, height = 720;
var material = new Engine.Three.THREE.ShaderMaterial(new() { uniforms = new() { ["resolution"] = new(new Engine.Three.THREE.Vector2()) } });
material.uniforms["resolution"].value.set(1.0 / width, 1.0 / height);
```

## Example 209

`window.location.search`

[ゲーム側の作例](../examples/three-views/README.md)

```csharp
var window = Engine.Three.THREE.window;
string search = window.location.search;
```

## Example 210

`URLSearchParams`

[ゲーム側の作例](../examples/three-views/README.md)

```csharp
using Engine.Three.Addons;
var window = Engine.Three.THREE.window;
var query = new URLSearchParams(window.location.search);
string? view = query.get("view");
bool hasView = query.has("view");
```

## Example 211

`MeshStandardMaterial.roughnessMap / metalnessMap / aoMap`

```csharp
using Engine.Three;
var orm = new THREE.DataTexture(new byte[] { 220, 128, 40, 255 }, 1, 1);
_ = new THREE.MeshStandardMaterial(new() { roughnessMap = orm, metalnessMap = orm, aoMap = orm, aoMapIntensity = .7, metalness = 1 });
```

## Example 212

`Material.alphaTest / alphaMap / polygonOffset`

```csharp
using Engine.Three;
_ = new THREE.MeshBasicMaterial(new() { alphaTest = .5, polygonOffset = true, polygonOffsetFactor = -1, polygonOffsetUnits = -1 });
```

## Example 213

`MeshStandardMaterial.envMap / envMapIntensity`

```csharp
using Engine.Three;
var cube = new THREE.WebGLCubeRenderTarget(64);
_ = new THREE.MeshStandardMaterial(new() { envMap = cube.texture, envMapIntensity = .8 });
```

## Example 214

`Points / PointsMaterial (Three)`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
var geometry = new THREE.BufferGeometry();
geometry.setAttribute("position", new THREE.Float32BufferAttribute(new float[] { 0, 0, 0, 1, 0, 0 }, 3));
var points = new THREE.Points(geometry, new THREE.PointsMaterial(new() { size = 0.1, transparent = true, depthWrite = false, blending = THREE.AdditiveBlending }));
```

## Example 215

`Raycaster`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
var camera = new THREE.PerspectiveCamera(50, 16.0 / 9, 0.1, 100);
var ray = new THREE.Raycaster();
ray.setFromCamera(new THREE.Vector2(0, 0), camera);
var hits = ray.intersectObjects(new THREE.Object3D[] { new THREE.Group() });
```

## Example 216

`Sprite / SpriteMaterial`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
var label = new THREE.Sprite(new THREE.SpriteMaterial(new() { color = new(0xffffff), depthTest = false }));
label.scale.set(1.6, 0.4, 1);
label.center.set(0.5, 0);
```

## Example 217

`LOD`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
var lod = new THREE.LOD();
lod.addLevel(new THREE.Group(), 0);
lod.addLevel(new THREE.Group(), 20);
int level = lod.getCurrentLevel();
```

## Example 218

`BufferGeometry.dispose / Texture.dispose / WebGLRenderTarget.dispose`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
var geometry = new THREE.BoxGeometry(1, 1, 1);
var mesh = new THREE.Mesh(geometry, new THREE.MeshBasicMaterial());
var scene = new THREE.Scene();
scene.add(mesh);
scene.remove(mesh);
geometry.dispose();
```

## Example 219

`Scene.overrideMaterial`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
var scene = new THREE.Scene();
scene.add(new THREE.Mesh(new THREE.BoxGeometry(), new THREE.MeshStandardMaterial()));
var normals = new THREE.MeshNormalMaterial();
var renderer = new THREE.WebGLRenderer();
var target = new THREE.WebGLRenderTarget(256, 256);
var camera = new THREE.PerspectiveCamera();
scene.overrideMaterial = normals;
renderer.setRenderTarget(target); renderer.render(scene, camera);
scene.overrideMaterial = null;
renderer.setRenderTarget(null); renderer.render(scene, camera);
```

## Example 220

`GLSL3 / ShaderMaterial.glslVersion`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
_ = new THREE.ShaderMaterial(new() {
    glslVersion = THREE.GLSL3, uniforms = new() { ["a"] = new(.2), ["b"] = new(.6) },
    vertexShader = "out vec2 vUv; out vec3 vPos; void main(){vUv=uv;vPos=position;gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.0);}",
    fragmentShader = "uniform float a,b; in vec2 vUv; in vec3 vPos; out vec4 col; void main(){col=vec4(vUv,a+b*abs(vPos.y),1.0);}"
});
```

## Example 221

`Vector3.reflect / applyAxisAngle / applyEuler`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
var v = new THREE.Vector3(1, -2, 0);
v.reflect(new(0, 1, 0)).applyAxisAngle(new(0, 0, 1), System.Math.PI).applyEuler(new(0, 0, 0));
if (v.distanceTo(new(-1, -2, 0)) > .00001) throw new System.InvalidOperationException();
```

## Example 222

`Vector2 / Vector3 / Vector4.setComponent`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
_ = new THREE.Vector2().setComponent(1, .5);
_ = new THREE.Vector3().setComponent(2, 1);
_ = new THREE.Vector4().setComponent(3, 0);
```

## Example 223

`BufferGeometry.clone / deleteAttribute`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
var plane = new THREE.PlaneGeometry(1, 1);
var copy = plane.clone().deleteAttribute("uv");
if (copy.getAttribute("uv") != null || plane.getAttribute("uv") == null) throw new System.InvalidOperationException();
```

## Example 224

`BufferAttribute.setXYZW / clone`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
var a = new THREE.BufferAttribute(new float[4], 4);
var b = a.clone().setXYZW(0, .1, .2, .3, 1);
b.needsUpdate = true;
if (a.array[3] != 0 || b.array[3] != 1) throw new System.InvalidOperationException();
```

## Example 225

`InterleavedBuffer / InterleavedBufferAttribute`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
var data = new THREE.InterleavedBuffer(new float[] { 0, 0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 0, 1, 0, 1, 0, 0 }, 6);
var geometry = new THREE.BufferGeometry();
geometry.setAttribute("position", new THREE.InterleavedBufferAttribute(data, 3, 0));
geometry.setAttribute("normal", new THREE.InterleavedBufferAttribute(data, 3, 3));
data.array[0] = .5f;
data.needsUpdate = true;
```

## Example 226

`Camera.projectionMatrixInverse`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
var camera = new THREE.PerspectiveCamera(60, 16.0 / 9, .1, 100);
camera.updateProjectionMatrix();
var rays = new THREE.Matrix4().multiplyMatrices(camera.matrixWorld, camera.projectionMatrixInverse);
```

## Example 227

`PointerEvent.movementX / WheelEvent.shiftKey / window blur`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
var keys = new System.Collections.Generic.HashSet<string>();
var renderer = new THREE.WebGLRenderer();
THREE.window.addEventListener("blur", () => keys.Clear());
renderer.domElement.addEventListener("pointermove", (THREE.PointerEvent e) => { if (e.buttons != 0) _ = e.movementX + e.movementY; });
renderer.domElement.addEventListener("wheel", (THREE.WheelEvent e) => { if (e.shiftKey) _ = e.deltaY != 0 ? e.deltaY : e.deltaX; });
```

## Example 228

`ShaderMaterial.defines (after construction)`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
var material = new THREE.ShaderMaterial(new() { fragmentShader = "void main(){\n#ifdef RIGGING\ngl_FragColor=vec4(1.0);\n#else\ngl_FragColor=vec4(0.0);\n#endif\n}" });
material.defines["RIGGING"] = 1;
```

## Example 229

`ShaderMaterial uniforms not in GLSL / sampler value null`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
var shared = new THREE.Uniforms { ["time"] = new(0.0), ["unusedHere"] = new(1.0), ["mask"] = new(null) };
var pass = new THREE.FullScreenQuad(new THREE.ShaderMaterial(new() { uniforms = shared,
    fragmentShader = "uniform float time; uniform sampler2D mask; uniform sampler2D notInUniforms; void main(){gl_FragColor=texture(mask,vUv)+texture(notInUniforms,vUv)+vec4(time);}" }));
```

## Example 230

`Data3DTexture / sampler3D`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
var volume = new THREE.Data3DTexture(new byte[] {255,0,0,255, 0,255,0,255}, 1, 1, 2)
    { wrapR = THREE.RepeatWrapping, needsUpdate = true };
_ = new THREE.ShaderMaterial(new() {
    uniforms = new() { ["volume"] = new(volume) },
    fragmentShader = "uniform sampler3D volume; void main(){gl_FragColor=texture(volume,vec3(0.5,0.5,1.25));}"
});
```

## Example 231

`DataArrayTexture / sampler2DArray`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
_ = new THREE.DataArrayTexture(new byte[8], 1, 1, 2) { wrapS = THREE.RepeatWrapping, needsUpdate = true };
```

## Example 232

`AnimationMixer`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
var root = new THREE.Group();
var mixer = new THREE.AnimationMixer(root);
var path = new THREE.VectorKeyframeTrack(".position", [0, 1], [0, 0, 0, 2, 0, 0]);
mixer.clipAction(new THREE.AnimationClip("slide", 1, [path])).play();
mixer.update(.25);
```

## Example 233

`WebGLRenderTarget / DepthTexture`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
var rt = new THREE.WebGLRenderTarget(512, 512, new() { depthTexture = new THREE.DepthTexture(512, 512) });
var renderer = new THREE.WebGLRenderer();
renderer.setRenderTarget(rt);
renderer.setRenderTarget(null);
```

## Example 234

`FullScreenQuad / ping-pong`

[ゲーム側の作例](../examples/three-ping-pong/README.md)

```csharp
using Engine.Three;
var a = new THREE.WebGLRenderTarget(64, 64, new() { depthBuffer = false, type = THREE.HalfFloatType });
var b = new THREE.WebGLRenderTarget(64, 64, new() { depthBuffer = false, type = THREE.HalfFloatType });
var step = new THREE.ShaderMaterial(new() { uniforms = new() { ["prev"] = new(a.texture) },
    fragmentShader = "uniform sampler2D prev; void main(){gl_FragColor=texture(prev,vUv)*0.98;}" });
var quad = new THREE.FullScreenQuad(step);
var r = new THREE.WebGLRenderer();
r.setAnimationLoop(() => {
    r.setRenderTarget(b);
    quad.render(r);
    (a, b) = (b, a);
    step.uniforms["prev"].value = a.texture;
    r.setRenderTarget(null);
    // Draw the scene here using a.texture.
});
```

## Example 235

`Clock / setAnimationLoop`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
var clock = new THREE.Clock();
var renderer = new THREE.WebGLRenderer();
renderer.setAnimationLoop(() => { double dt = clock.getDelta(); });
```

## Example 236

`EffectComposer / RenderPass / UnrealBloomPass / ShaderPass / OutputPass`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
using Engine.Three.Addons;
var composer = new EffectComposer(new THREE.WebGLRenderer());
composer.addPass(new RenderPass(new THREE.Scene(), new THREE.PerspectiveCamera()));
composer.addPass(new UnrealBloomPass());
composer.addPass(new ShaderPass(PostShaders.FXAAShader));
composer.addPass(new OutputPass());
```

## Example 237

`OrbitControls`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
using Engine.Three.Addons;
var renderer = new THREE.WebGLRenderer();
var controls = new OrbitControls(new THREE.PerspectiveCamera(), renderer.domElement);
```

## Example 238

`Reflector`

[ゲーム側の作例](../docs/threejs-differences.md)

```csharp
using Engine.Three;
using Engine.Three.Addons;
_ = new Reflector(new THREE.PlaneGeometry(2, 2));
```

## Example 239

`Material.alphaToCoverage`

```csharp
using Engine.Three;
var leaf = new THREE.MeshBasicMaterial(new() { alphaTest = .5, alphaToCoverage = true });
_ = leaf;
```

## Example 240

`Vector2 / Vector3 / Vector4 / Quaternion / Matrix4 数値変換`

```csharp
using Engine.Three;
var obj = new THREE.Group();
var p = obj.position.toNumerics();
obj.position.set(p + System.Numerics.Vector3.UnitY);
var matrix = new THREE.Matrix4().set(System.Numerics.Matrix4x4.CreateTranslation(p));
_ = matrix.toNumerics();
```

## Example 241

`Raycaster.intersectObjects optionalTarget`

```csharp
using Engine.Three;
var caster = new THREE.Raycaster();
var targets = new THREE.Object3D[] { new THREE.Group() };
var hits = new THREE.RaycastResults();
hits.clear();
caster.intersectObjects(targets, true, hits);
if (hits.Count != 0) _ = hits[0].point;
```

## Example 242

`lil-gui の書き方`

```csharp
using Engine.Three;
var gui = new GUI();
var offset = new THREE.Vector3();
gui.addFolder("camera").add(offset, "x", -10, 10, 0.1).name("offset").listen();
```

## Example 243

`GTAOPass`

[ゲーム側の作例](../docs/threejs-reference.md#effectcomposer)

```csharp
using Engine.Three;
using Engine.Three.Addons;
var renderer = new THREE.WebGLRenderer();
var scene = new THREE.Scene();
var camera = new THREE.PerspectiveCamera();
var composer = new EffectComposer(renderer);
composer.addPass(new RenderPass(scene, camera));
var ao = new GTAOPass(scene, camera, 1920, 1080, aoParameters: new() { samples = 16 });
ao.updatePdMaterial(new() { radius = 6 });
composer.addPass(ao);
composer.addPass(new OutputPass());
```

## Example 244

`SSRPass`

[ゲーム側の作例](../docs/threejs-reference.md#effectcomposer)

```csharp
using Engine.Three;
using Engine.Three.Addons;
var renderer = new THREE.WebGLRenderer();
var scene = new THREE.Scene();
var camera = new THREE.PerspectiveCamera();
var composer = new EffectComposer(renderer);
composer.addPass(new RenderPass(scene, camera));
var ssr = new SSRPass(new() { renderer = renderer, scene = scene, camera = camera, selects = null });
ssr.opacity = .7;
composer.addPass(ssr);
composer.addPass(new OutputPass());
```

## Example 245

`ReflectorForSSRPass`

[ゲーム側の作例](../docs/threejs-reference.md#effectcomposer)

```csharp
using Engine.Three;
using Engine.Three.Addons;
var renderer = new THREE.WebGLRenderer();
var scene = new THREE.Scene();
var camera = new THREE.PerspectiveCamera();
var composer = new EffectComposer(renderer);
composer.addPass(new RenderPass(scene, camera));
var ground = new ReflectorForSSRPass(new THREE.PlaneGeometry(8, 8), new() { useDepthTexture = true, resolution = new(1920, 1080) });
ground.rotation.x = -System.Math.PI / 2;
ground.visible = false;
scene.add(ground);
composer.addPass(new SSRPass(new() { renderer = renderer, scene = scene, camera = camera, groundReflector = ground }));
composer.addPass(new OutputPass());
```

## Example 246

`SSAARenderPass`

```csharp
using Engine.Three;
using Engine.Three.Addons;
var scene = new THREE.Scene();
var camera = new THREE.PerspectiveCamera();
var composer = new EffectComposer(new THREE.WebGLRenderer());
composer.addPass(new SSAARenderPass(scene, camera) { sampleLevel = 2 });
composer.addPass(new OutputPass());
```

## Example 247

`TAARenderPass`

```csharp
using Engine.Three;
using Engine.Three.Addons;
var scene = new THREE.Scene();
var camera = new THREE.PerspectiveCamera();
var composer = new EffectComposer(new THREE.WebGLRenderer());
var taa = new TAARenderPass(scene, camera) { sampleLevel = 2, accumulate = true };
composer.addPass(taa);
composer.addPass(new OutputPass());
taa.accumulateIndex = -1;
```

## Example 248

`CSM`

```csharp
using Engine.Three;
using Engine.Three.Addons;
var scene = new THREE.Scene();
var camera = new THREE.PerspectiveCamera();
var csm = new CSM(new() { camera = camera, parent = scene, cascades = 4, maxFar = 80 });
csm.setupMaterial(new THREE.MeshStandardMaterial());
csm.update();
```

## Example 249

`CSMHelper`

```csharp
using Engine.Three;
using Engine.Three.Addons;
var scene = new THREE.Scene();
var csm = new CSM(new() { camera = new THREE.PerspectiveCamera(), parent = scene });
var helper = new CSMHelper(csm) { displayPlanes = false };
scene.add(helper);
csm.update();
helper.update();
```

## Example 250

`Audio / PositionalAudio`

```csharp
using Engine.Three;
var camera = new THREE.PerspectiveCamera();
var listener = new THREE.AudioListener();
camera.add(listener);
var hit = new THREE.PositionalAudio(listener);
hit.setRefDistance(2);
// Call this inside ThreeScene.Create(), where assets are cooked.
System.Action load = () => new THREE.AudioLoader().load("assets/hit.wav", buffer => hit.setBuffer(buffer));
```

