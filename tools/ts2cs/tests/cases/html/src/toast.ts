let current: HTMLDivElement | null = null;

/** One line of text at the right edge, made by the script. */
export function toast(text: string) {
  if (current) current.remove();
  const el = document.createElement('div');
  const s = el.style;
  s.position = 'fixed';
  s.right = '16px';
  s.bottom = '16px';
  s.padding = '8px 14px';
  s.backgroundColor = 'rgba(0, 0, 0, 0.6)';
  s.borderLeft = '4px solid #ffd166';
  s.pointerEvents = 'none';
  el.textContent = text;
  document.body.appendChild(el);
  current = el;
}
