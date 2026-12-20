export function hud(demo: boolean) {
  const panel = document.getElementById('hud')!;
  const count = document.getElementById('count')!;
  const state = document.getElementById('state')!;
  const action = document.getElementById('action')!;
  if (demo) {
    document.getElementById('move')!.textContent = '自動デモ';
    action.hidden = true;
  }
  const labels = ['群れ', '集合中', '巨大モルモット', '解散中'];
  let lastCount = -1, lastState = -1;
  return {
    toggle() { panel.hidden = !panel.hidden; },
    update(n: number, mode: number) {
      if (lastCount !== n) {
        count.textContent = n.toString().replace(/\B(?=(\d{3})+(?!\d))/g, ',') + ' 匹';
        lastCount = n;
      }
      if (lastState !== mode) {
        state.textContent = labels[mode];
        action.textContent = mode === 1 || mode === 2 ? 'Space　弾ける' : 'Space　集まる';
        lastState = mode;
      }
    }
  };
}
