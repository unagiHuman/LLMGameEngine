import {colors} from '../../look.js';

export function create({uses}) {
  const box = document.createElement('div');
  box.style.cssText = `position: absolute; top: 12px; left: 14px; font: 20px sans-serif; color: ${colors.text};`;
  document.body.appendChild(box);
  let time = 0, shown = '';
  return {
    update(seconds) {
      const {lives} = uses.player;
      if (lives > 0) time += seconds;
      const text = lives > 0 ? `Lives ${lives} \u00b7 ${Math.floor(time)} s` : `The end: ${Math.floor(time)} s`;
      if (text !== shown) box.textContent = shown = text;
    },
    save() { return {time}; },
    load(data) { time = data.time; },
    dispose() { box.remove(); },
  };
}
