# G6 Dialogue / Choice / 分岐・表示 v1

公開型は`Engine.Gameplay.Scene`。不変の会話graph、typed変数、条件付き選択肢、分岐／event、grapheme文字送り、保存と日本語UiDocument panelを扱う。[確認結果](../plans/instant-game-dialogue-progress.md)／[独立DLL例](../examples/DialogueStarter/README.md)を参照する。

## 定義

`DialogueScript(id,entry,nodes,variables)`は1～128node・最大64変数。IDは小文字ASCII英数字と`.`／`-`／`_`の1～64文字。重複ID・存在しない遷移先・型の合わない条件／actionを構築時に拒否する。node／変数はordinal順に所有し、同じ意味の入力順でfingerprintが変わらない。choice／branch／actionの順序は作者順を保持する。

|node factory|挙動|
|---|---|
|`DialogueNode.Line(id,speaker,text,next,actions?)`|1つの文章。全文表示後のNextで次へ|
|`DialogueNode.Choice(id,speaker,text,choices,actions?)`|1～8choice。全文表示後だけ選択可能|
|`DialogueNode.Branch(id,branches,fallback,actions?)`|最大8条件を作者順に評価し、最初の成立先またはfallbackへ自動進行|
|`DialogueNode.End(id,speaker?,text?,actions?)`|全文を表示してCompletedへ。閉じる操作まで表示を保持|

node本文は最大4096 UTF-16 code unit、speakerは128、choice labelは512。日本語・改行・結合文字・emojiを許可し、不正surrogateと不要な制御文字を拒否する。speaker文字列は表示名であり、参加者のEntityを自動切替する機能ではない。

`DialogueChoice(id,text,next,condition?,hideWhenUnavailable=false,actions?)`は、不成立をdisabled表示するか非表示にする。entry action／choice actionは各最大8個。graphの循環は許可するが、自動進行はsession予算で止める。静的に全経路の到達性／終端を証明するものではない。

## 変数と条件

`DialogueVariable.Bool`／`Int`は初期値、int範囲、`external`を定義する。内部変数はsessionに保存する。外部変数は毎回の`DialogueContext`へ全項目をexactに供給し、会話actionから書き換えられない。型／範囲・不足／未知keyを拒否する。例はInventoryの実Gem数量を外部変数へ渡す。

`DialogueCondition.Bool(key,expected)`、`Int(key,comparison,value)`、`Event(GameplayEventCondition)`を`All`／`Any`／`Not`で合成する。比較はEqual／NotEqual／Less／AtMost／Greater／AtLeast。合成は各16子、全128node／深さ12まで。既存Event条件はその契約の上限にも従う。

Event batch未供給はunknownで、Notでもunknownのまま。Allはfalse優先、Anyはtrue優先、残りのunknownを維持し、最終trueだけを成立とする。明示した空batchなら「eventがない」を検査できる。contextは読み取り専用の所有copyで、snapshotには含めない。

`DialogueAction.Set`／`Add`は内部変数を変更し、同じ遷移内の後続branchから見える。型と範囲を検査し、checked加算する。`Emit(signal,value=1,once=false)`は外部effectへの宣言。onceのkeyはsession全体で共有し、最大128種。異なるnodeで同じonce keyを使えば、先に到達した1件だけを発行する。

## Sessionと選択の寿命

`DialogueSession(scope,script,speaker,listener,settings?)`は完全なUUID／ECS handleの2参加者を持つ。writer threadを固定し、callbackからの再入を拒否する。

- `Start(context,isCurrent)`：Idle／Completed／Cancelledからentryへ。内部変数／once履歴を保持する。最初からやり直す場合は新sessionを構築する。
- `Next(context,isCurrent)`：文字送り中は全文表示だけを行い、次のNextでLineの遷移先へ。Choice全文表示後は選択が必須。
- `Choose(handle,context,isCurrent)`：handleのsession instance／revision／restore epochを確認し、現在contextで条件を再評価する。取得時にenabledでも現在不成立なら失敗する。
- `Cancel()`：Active／Completedから表示を閉じる。pause中／参加者消滅後も解除できる。
- `Set(key,value)`：内部変数だけを明示変更し、古いchoice handleを無効にする。
- `SetPaused(bool)`：Activeでのみ切替。停止中の進行と文字送りを拒否／停止する。

各明示遷移は、変数・once集合・node・文字状態・eventを候補へ用意してから一括公開する。actorが古い、条件失敗、callback例外、型／範囲超過、自動branch予算超過では旧状態を保持し、成功prefixを公開しない。既存snapshotをRestoreした場合も旧handleは無効。

`DialogueSettings(CharactersPerSecond=30,BranchBudget=32)`は速度0～120、遷移予算1～32。予算はその操作で入った全node数であり、Line／Endも数える。自動循環で尽きた場合は途中eventも返さない。

## 文字送りと表示

`Step(Fix64 seconds)`のdtは0～0.25秒。Q32.32 remainderを保存し、`StringInfo`のtext element単位で表示する。結合accent・surrogate pair・ZWJ sequenceを途中で切らない。速度0は即時全文表示、Endは速度に関わらず全文。pause／dt0／非Activeは時計を進めない。Stepは文章を表示するだけで、勝手に次nodeへ進めない。

`View(context)`はnode／speaker／表示済みText／FullText／Revealed／Pauseとchoiceを所有した読み取り結果。文字送りだけではchoiceのrevisionを進めず、選択時に現在の全文表示と条件を再確認する。

```csharp
var view = dialogue.View(context);
if (view.Revealed && view.Choices.FirstOrDefault(c => c.Enabled) is { } option)
{
    var result = dialogue.Choose(option.Handle, context, e => e.IsCurrent(physics));
    var events = result.ToEvents(logic.CreateInput().Tick, "story");
    // candidate上でInventory等へeffectを適用し、LogicEventBindingsへ渡す。
}
```

`DialoguePanel(document,id,cache?,settings?)`は既存TextAssetCache／DirectWriteとUiDocumentの本物のbuttonを使う。底面中央のanchor、speaker／本文、最大8choice、全文表示／次へ／閉じるbuttonを構成する。文字／labelをすべてCookしてからUIへ反映し、Cook失敗時に旧UIを変えない。本文の自動paging・省略はしないため、作者が選んだ幅／高さに収まる文章を用意する。

`Refresh(view,interaction)`はnode／revision／restore epoch／choice availabilityが変わると押下／focusを取消す。Restore前に押したままのbuttonを別の選択へ引き継がない。`Resolve(uiEvents)`はActivatedをNext／Choose／Closeへ変換する。UiInteractionは会話用として使うか、他panelへのCancelAllの影響を明示的に管理する。session instance全体をゲームcandidateへ交換・復元する場合は、ゲームもUI captureを明示取消する。

## Gameplay接続

resultは`dialogue.started/entered/revealed/choice/signal/completed/cancelled`の共通Eventを所有する。Phaseはscript／node／choice／signal ID、Valueは1またはsignal値、Source／Targetは完全な参加者寿命。`ToEvents(tick,scope)`で明示tickへ接続する。session revisionとLogic tickは別で、eventを自動投入・再発行しない。

sessionの原子性は外部Inventory／Logic／Physicsの自動rollbackではない。実例は4domainをcandidateへ復元し、選択→結晶消費＋Potion報酬→event経由Score／扉の削除→文字送りが全部成功した場合だけ交換する。報酬失敗なら会話の選択／変数／once履歴も旧状態を維持する。

## 保存と範囲

`DIALOG01`／最大16KiB。script／scope／参加者／settings fingerprint、revision・status／node・表示grapheme数／remainder・pause、内部typed変数、発火済みonce keyとSHA256を保存する。不正phase／node／個数／状態／未知once key・破損／別定義を検査してから交換する。SHA256は破損検知で、改ざん認証ではない。

未投入event／choice handle、外部context、UI focus／pointer、Camera／音声は保存しない。一般game checkpoint、外部翻訳table／markup／voice／lip sync、分岐editor・字幕paging、SDK template／Webは後続。自然な人物表情・描画品質と、機能動作の確認は区別する。
