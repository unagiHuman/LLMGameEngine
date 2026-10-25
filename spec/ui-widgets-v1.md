# UI階層・Anchor・Button・Focus — v1

2026-10-19。[49カテゴリの目標](../plans/instant-game-capability-roadmap.md)のP0-08／11に対する共通API。[文字とUIの描画契約](text-ui-v1.md)を再利用する。[実検証](../plans/instant-game-ui-widgets-progress.md)／[独立ゲーム](../examples/WidgetUiStarter/README.md)。

## 制作とlayout

`Engine.Gameplay.Scene.UiDocument`はPanel／Image／Buttonの保持型treeを所有する。任意の名前、親、`UiRectTransform`を指定して追加し、Transform／Visible／Enabled／Image／Color／ButtonStyleを変更できる。`UiWidgetHandle`はdocument ID・世代・名前の組であり、削除した名前の再利用は旧handleを復活させない。Removeは子も退役させる。外部owner／古いhandleは拒否する。最大128node／32階層。

`UiRectTransform`は親の正規化AnchorMin／Max＋pixel OffsetMin／Maxを四辺へ解決する。`Fixed`、四辺を追う`Stretch`、anchor／pivot／size／offsetを指定する`Anchored`を提供する。Yは下向き。親が非表示なら子も非表示、Enabledは子へ継承する。clipChildrenは子のclipへ継承する。小さな親で幅／高さが非正となるbranchはlayoutから除外する。

`Layout(width,height)`はowned・不変の`UiLayoutFrame`を返す。後のdocument編集は既存frameに反映しない。親→子、兄弟の追加順でpaintし、後のnodeが前へ出る。HitTestはこの順を逆に辿り、表示範囲と祖先clipを交差した半開矩形を使う。画像alpha単位のhitではない。Image／Panelは既定でpointerを通し、`blocksInput`を明示した矩形とButtonが遮る。無効なButtonも背後へ入力を通さない。

```csharp
var document = new UiDocument();
var panel = document.AddPanel("menu", UiRectTransform.Fixed(20, 20, 400, 240),
    new(0.02f, 0.03f, 0.05f, 0.95f), blocksInput: true);
var start = document.AddButton("start", UiRectTransform.Fixed(16, 80, 360, 64),
    cookedText.Texture, panel);
var hud = document.AddPanel("hud",
    UiRectTransform.Anchored(Vector2.One, Vector2.One, new(320, 80), new(-20, -20)),
    new(0.02f, 0.04f, 0.03f, 0.95f));
var layout = document.Layout(window.Width, window.Height);
```

## 入力のownerと取消

`UiInteraction`は最大32pointer、1つのFocusとaction-submitのarmを所有する。`ProcessPointer(sample, layout, UiViewport)`に既存の順序付き`PointerSample`を渡す。client pixel centerからlayout座標へscaleし、sampleに元Surface寸法があればそれを使用する。UIはFull-clientの表示を想定する。letterboxや独自viewportはhostが座標変換してから渡す。

primary DownがButtonへ入るとFocus／Pressedを発行し、そのpointerのgestureを所有する。同じ生存Button上のUpでReleased／Activatedを発行する。領域外のUpはActivatedを出さない。UIが所有したgestureは外へ出てもHandled、worldが所有したgestureはUIを横切ってもUnhandledを維持する。secondary／middleのDown／UpはUIで消費しない。Cameraは既存Actionを利用できる。

`UiInputResult.Events`はownedな順序event列。Enter／Exit、Pressed／Released／Activated／Cancelled、Focused／Blurredを区別する。Pointerは`PointerKey`を持ち、action由来のeventはPointerがnull。hostはActivatedを任意のgameplay ownerへ渡す。結果の`Handled=false`のsampleだけを既存world pointer処理へ流す。CancelAllは他のworld pointerも失効させるため必ずUnhandledを返す。

削除／世代交換、非表示／無効化、layoutの捕捉矩形・clip変更、layout／physical surface寸法の変更でpointer pressを取消す。最後のUpまではUIのgesture所有を維持し、世界へ孤立したUpを流さない。`Refresh(layout, viewport)`は入力のないframeでもこれを検査し、hover／focusを再照合する。CancelAll／focus lossはarmとFocusを解除する。0寸法のsurfaceでも取消できる。

```csharp
Handle(ui.Refresh(layout, surface));
foreach (var sample in window.TakePointerEvents())
{
    var result = ui.ProcessPointer(sample, layout, surface);
    Handle(result); // Activated等をゲームへ接続する
    if (!result.Handled) RouteToWorld(sample);
}
Handle(ui.ProcessActions(actions, layout, surface));
presenter.Present(frame with { Overlay = layout.Draw(ui) });
```

`UiLayoutFrame.Draw(ui)`は同じ矩形／clipからUiCanvasを作り、normal／hover／pressed／disabledの背景とFocus輪郭を描く。ButtonのColorは各状態色・Label・Focusへの共通tint。Labelはnative texture寸法で中央へ配置し、padding領域でclipする。Labelのparagraph配置はText Cook側の設定を使う。rootのvirtual extentと実出力が異なれば描画もscaleする。UiCanvasの32texture／512quad上限は引き続き適用する。

## FocusとAction

`UiInteraction.DefaultBindings`はTab／Down→next、Up→previous、Shift→reverse、Enter／Space→submit、Esc→cancel。`UiActionNames`で任意のAction名へ変更でき、InputActionMapへGamepad等のbindingを追加できる。未知Actionはsilent zeroにせず拒否する。

Focus候補は現在の表示範囲を持つ有効Button。TabIndex昇順、同値はpaint順で巡回し、-1は巡回対象外だが明示Focus／clickが可能。`Focus(handle, layout)`でgame側から変更できる。SubmitのPressedで現在Focusへarmし、Releasedで一度だけActivated。保持やkey repeatで連続実行しない。Focus交換・取消・無効化で古いarmを解除し、別Buttonへ引き継がない。Escはpointer pressも取消す。

InputActionSnapshotはframe単位の集約なので、keyboardとpointerのnative event同士の完全な時刻順を復元する形式ではない。標準の処理順はRefresh→順序Pointer→Actions。modifierを使う操作はsnapshotでreverse ActionがActiveな間に行う。元の順序Pointer／Action／surfaceの記録・再生では、この同じ処理順とdocumentの初期状態をhostが再構築する。

## 確認範囲と継続

Windows CoreCLR／NativeAOTのDLL-only fixtureでlayout／pointer／Focus／semantic replayを確認し、独立DLLゲームの実Win32 messageとVulkan PresentでButtonとLogic Score、3D選択、右drag Camera、resize／Anchorを確認した。Webと実Touch／Gamepadは未確認。UI transient stateの保存形式、完全game checkpoint、Modal Focus scope、automatic stack/grid layout、scroll、Text edit／IME、accessibility、Event bubbling、drag widgetは後続。paragraph cacheとSDK接続は[Text cache](text-cache-v1.md)／[scene-ui SDK](scene-ui-sdk-v1.md)で扱う。rendererの対応範囲は前契約を継承し、UI全機能の全Target完成とは扱わない。
