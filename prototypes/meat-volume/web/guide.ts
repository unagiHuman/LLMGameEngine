// WebGuide.cs supplies geometry and measured values. Keep advice independent of
// the renderer and use the same restrictions as the corresponding actions.
const enum GuideKind { Site, Fire, Rack, RackBlock, Meter, Step, Lesson, Plan, Slot, Save, Restriction }
const enum SiteFlag {
  Wild=1, Rack=2, Loaded=4, Hot=8, Whole=16, Nailed=32, Tinder=64, Fire=128,
  Meat=256, Wrapped=512, Suspended=1024, Fits=2048, Hang=4096, Tripod=8192,
  Pit=16384, OverFire=32768, Soil=65536, Buried=131072, Roof=262144,
  Sides=524288, Slab=1048576, Suggest=2097152, Upright=4194304, HalfTurn=8388608,
  SelectedWrap=16777216, Unplaced=33554432, Plate=67108864, Heating=134217728,
  Near=268435456, Obstructed=536870912, Side=1073741824
}
const enum DragFlag { Holding=1, Food=2, Wrap=4, Rock=8, Ghost=16, Placing=32 }
const enum MeterSample { Radiation, Selected, Earth, Inside, Air }
const rackReasons = ['', '一頭の鹿が必要', '先に火を起こそう', '竿の下を空けよう', '火を竿の真下へ'];

function meterCaption(sample: MeterSample, kind: number, name: string, heat: number, capacity: number, reflection: number) {
  const round = (n: number) => Math.round(Math.fround(n));
  const temperature = round(20 + Math.fround(260 * heat));
  switch (sample) {
    case MeterSample.Radiation: return '放射　直達 ' + round(heat) + '　反射 ' + round(capacity) + ' W/m²';
    case MeterSample.Selected: return name + ' ' + temperature + '℃　熱容量 ' + round(capacity) + ' J/K　反射 ' + round(100*reflection) + '%';
    case MeterSample.Earth: return '地中　高さを変えるか、穴の位置をタップ';
    case MeterSample.Inside: return '測定点は' + name + 'の中　' +
      (kind === MaterialKind.Stone || kind === MaterialKind.Slab ? temperature + '℃' : '高さを変更');
    case MeterSample.Air: return '熱気 ' + round(20 + Math.fround(196*heat)) + '℃　空いた場所をタップして測定';
  }
}

class CookingGuide {
  constructor(private readonly yard: CookingYard, private readonly plans: CookingPlans) {}

  caption(request: GuideKind, flags: number, kind: number, count: number, drag: number,
          a: number, b: number, c: number, name: string): string {
    switch (request) {
      case GuideKind.Meter: return meterCaption(flags, kind, name, a,b,c);
      case GuideKind.Step: return this.plans.stepTitle(kind, flags, a);
      case GuideKind.Lesson: return this.plans.lessonTitle(kind, flags, a);
      case GuideKind.Plan: return this.plans.description(flags, count);
      case GuideKind.Slot: return this.plans.slotTitle(flags, count, kind);
      case GuideKind.Save: return this.plans.saveTitle(kind, count);
      case GuideKind.Restriction: return ['', '肉を岩へ戻そう', '切る前の鹿が必要'][this.plans.block(!!flags, !!kind)];
      case GuideKind.RackBlock: return this.block(flags,b);
      case GuideKind.Rack: return this.rack(flags,b);
      case GuideKind.Fire: return this.fire(flags, count, drag, a,b,c);
      case GuideKind.Site: return this.site(flags, kind, count, drag, a,b,c);
    }
  }

  private block(f: number, power: number) {
    return rackReasons[this.yard.rackBlock(!!(f & SiteFlag.Whole), !!(f & SiteFlag.Fire), !!(f & SiteFlag.Obstructed), power)];
  }

  private rack(f: number, power: number) {
    if (f & SiteFlag.Loaded) return f & SiteFlag.Hot ? '鹿をタップして竿から下ろせます' : '火が消えた　「火を起こす」で再点火';
    if (!(f & SiteFlag.Whole)) return '丸焼きには切る前の鹿が必要　別の見本を選べます';
    if (!this.yard.editor.creating) {
      if (!(f & SiteFlag.Nailed)) return '一頭のままなら鹿をタップして再び竿にくくれます';
      return f & SiteFlag.Fire ? '「調理場を作る」→「鹿をくくる」' : '「火を起こす」で焚き火を作り、鹿を竿にくくろう';
    }
    if (this.yard.editor.selection >= 0) return '空いた地面をタップして竿の操作に戻ろう';
    if (!(f & SiteFlag.Fire)) return f & SiteFlag.Tinder ? '「火を起こす」のあと「鹿をくくる」' : '奥の竿の下に枯れ枝を横に並べよう';
    return this.block(f,power) || '「鹿をくくる」で胴と脚を竿に固定して回す';
  }

  private fire(f: number, sticks: number, drag: number, level: number, power: number, percent: number) {
    const editor = this.yard.editor;
    if (percent >= 0) return editorCaption(EditorAdvice.Rub, '', percent, 0, 0);
    if (editor.diggingSoil) return '土をなぞって穴を掘る';
    if ((f & SiteFlag.Wild) && !editor.creating && (drag & DragFlag.Food))
      return drag & DragFlag.Wrap ? '離して葉を開く' : drag & DragFlag.Rock ? 'ここで離す' :
        drag & DragFlag.Ghost ? '離して置く' : '岩か調理場まで引っぱる';
    if (drag & DragFlag.Holding) return drag & DragFlag.Ghost ? 'ここで離す' : '土の上まで引っぱる';
    if (drag & DragFlag.Placing) return '肉を焼きたい所で離す';
    if (f & SiteFlag.Unplaced) return '引っぱって土の上に置く';
    if (f & SiteFlag.Rack) return this.rack(f,power);
    if ((f & SiteFlag.Tripod) && (f & SiteFlag.Fire)) return '小さな肉を岩で選んで「枝に吊るす」';
    if (f & SiteFlag.Tinder) return '「火を起こす」を押して、左右にこする';
    if (!(f & (SiteFlag.Fire | SiteFlag.Heating))) return f & SiteFlag.Near ?
      '短い枯れ枝を広場の好きな所へ引っぱる' : '「火を起こす」で、焼くための焚き火を作れる';
    if (f & (SiteFlag.Suspended | SiteFlag.Wrapped)) return '';
    if (!(f & SiteFlag.Meat)) return f & SiteFlag.Plate ? '岩の肉を選んで「火の上へ」' : '「鹿を切る」で肉を切り出そう';
    if (level < Math.fround(.035)) return '火の近くに肉を移そう';
    if ((f & SiteFlag.Wild) && !editor.creating) return '肉を岩までドラッグして戻す';
    if (!(f & SiteFlag.Fits)) return editor.creating ? '肉をタップして回転　ドラッグで移動' : '';
    if (f & SiteFlag.Hang) return '';
    return sticks < 3 ? '吊るし焼きには長い枝をあと' + (3-sticks) + '本' : '吊るすには広場の内側に足場を空けよう';
  }

  private site(f: number, kind: number, sticks: number, drag: number, level: number, power: number, percent: number) {
    if ((f & SiteFlag.Rack) && kind < 0) return this.rack(f,power);
    if (f & SiteFlag.Tinder) return '「火を起こす」を押して、左右にこする';
    if ((f & SiteFlag.Pit) && (f & SiteFlag.OverFire) && (kind < 0 || kind === MaterialKind.Soil || kind === MaterialKind.Food)) {
      if (f & SiteFlag.Buried) return '穴焼き　土を動かすと肉を取り出せます';
      return f & SiteFlag.Soil ? '穴焼き　土を肉の上に移そう' : '穴焼き　左下の「土」を肉にかぶせよう';
    }
    if (kind === MaterialKind.Branch) {
      if (sticks < 3) return '吊るし焼き　長い枝 ' + sticks + '/3本　あと' + (3-sticks) + '本置こう';
      if (f & SiteFlag.Tripod) return '小肉用の三脚　「完了」で肉を取りに行こう';
      if (!(f & SiteFlag.Meat)) return '空いた地面をタップ　丸焼きなら「竿を組む」';
      if (f & SiteFlag.Suspended) return '肉は吊るし焼き中　地面をタップで高さ調整へ';
      if (f & SiteFlag.Wrapped) return '吊るすには先に葉を開こう';
      if (!(f & SiteFlag.Fits)) return '吊るすには肉を小さく切り分けよう';
      return f & SiteFlag.Hang ? '空いた地面をタップして「枝で吊るす」' : '肉を中央に寄せ、周りの石をどけよう';
    }
    if (f & SiteFlag.SelectedWrap) return '葉包みを選択中　「葉を開く」で中を確認';
    if (kind === MaterialKind.Food) return f & SiteFlag.Suspended ? '地面をタップして吊るす高さを調整' :
      f & SiteFlag.HalfTurn ? '縦には収まらないので、前後を入れ替えます' : '肉をドラッグで移動　「90°回す」で向きを調整';
    if (kind === MaterialKind.Stone) {
      if ((f & SiteFlag.Fire) && (f & SiteFlag.Slab)) {
        if ((f & SiteFlag.Sides) && !(f & SiteFlag.Roof)) return 'かまどにするなら石の間に平石を渡そう';
        if (f & SiteFlag.Suggest) return '反対側にも石を置こう　重ねると高くなる';
      }
      return '石をドラッグで移動　上に石を置くと積める';
    }
    if (kind === MaterialKind.Slab) return f & SiteFlag.Upright ? '火に面した壁が熱を反射　空いた地面で選択解除' :
      f & SiteFlag.Side ? '平石を動かして火との隙間を調整しよう' : '「横から」で平石の傾きや隙間を確認';
    if (kind === MaterialKind.Coal) return '火をドラッグで移動　素材に戻すと消火';
    if (kind >= 0) return 'ドラッグで移動　空いた地面をタップで選択解除';
    if (this.yard.editor.showingDetails) return '「閉じる」で素材の配置に戻る';
    if (!(f & SiteFlag.Fire)) return '左の枯れ枝を置こう　迷ったら「保存・見本」';
    if (!(f & SiteFlag.Meat)) {
      if (f & SiteFlag.Roof) return '「完了」で岩に戻り、肉を選んで「火の上へ」';
      if (f & SiteFlag.Pit) return '「完了」で小さな肉を取り、穴の火にのせよう';
      if (f & SiteFlag.Tripod) return '「完了」→ 岩で小さな肉を選択 →「枝に吊るす」';
      if (sticks >= 3) return '丸焼きは「竿を組む」　小さな肉は「完了」で取りに行く';
      return (f & SiteFlag.Sides) && (f & SiteFlag.Slab) ? '石の間に平石を渡すか「完了」で肉を取りに行こう' :
        '火の両側に石を置くか「完了」で肉を取りに行こう';
    }
    if (f & SiteFlag.Suspended) return '肉の高さを変えて火加減を調整';
    if (f & SiteFlag.Hang) return '「枝で吊るす」で肉を火から離す';
    if (f & SiteFlag.Roof) return '石のかまど　焼き加減を見て「完了」で岩へ戻ろう';
    if (sticks >= 3 && !(f & SiteFlag.Fits)) return '吊るすには肉を小さく切り分けよう';
    return this.fire(f,sticks,drag,level,power,percent) || '素材をタップで選択　ドラッグで移動';
  }
}
