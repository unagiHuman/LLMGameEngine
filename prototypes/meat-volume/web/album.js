// The photographs: taken by the game, kept in the browser, saved or shared by the player. While the album is open the game stands still.
'use strict';
class MeatAlbum {
  constructor(tell, studio) {
    this.tell = tell; this.studio = studio; this.urls = []; this.kept = []; const box = this.box = document.createElement('div'); box.id = 'album'; box.hidden = true; document.body.append(box);
    // Keys pressed here are not the game's.
    for (const type of ['keydown', 'keyup']) addEventListener(type, e => { if (box.hidden) return; e.stopImmediatePropagation(); if (type === 'keydown' && e.key === 'Escape') this.close(); }, { capture: true });
  }
  get open() { return !this.box.hidden; }
  base() {
    return this.opening ??= new Promise((ok, no) => { const r = indexedDB.open('wild-cooking-album', 1); r.onupgradeneeded = () => r.result.createObjectStore('photos', { keyPath: 'key', autoIncrement: true }); r.onsuccess = () => { r.result.onversionchange = () => r.result.close(); ok(r.result); }; r.onerror = () => no(r.error); setTimeout(() => no(Error('no answer')), 3000); });
  }
  async ask(mode, work) { const b = await this.base(); return new Promise((ok, no) => { const t = b.transaction('photos', mode), r = work(t.objectStore('photos')); t.oncomplete = () => ok(r.result); t.onerror = t.onabort = () => no(t.error); }); }
  // Pixels: 1920 by 1080, lowest row first, as WebGL hands them out.
  async take(pixels, text) {
    const w = 1920, h = 1080, c = document.createElement('canvas'); c.width = w; c.height = h; const image = new ImageData(w, h);
    for (let y = 0; y < h; y++) image.data.set(pixels.subarray((h - 1 - y) * w * 4, (h - y) * w * 4), y * w * 4); c.getContext('2d', { willReadFrequently: true }).putImageData(image, 0, 0);
    this.box.hidden = false; this.box.replaceChildren(this.word('写真を現像しています'));
    try {
      const blob = await new Promise(ok => c.toBlob(ok, 'image/jpeg', .92)); c.width = c.height = 0; if (!blob) throw Error('no picture');
      const photo = { when: Date.now(), text, bytes: await blob.arrayBuffer() }; let trouble = '';
      try { photo.key = await this.ask('readwrite', s => s.add(photo)); } catch (e) { console.warn('the photograph is not kept: ' + e); trouble = e?.name === 'QuotaExceededError' ? 'アルバムがいっぱいです。この写真は「端末に保存」で残せます' : 'このブラウザではアルバムに残せません。「端末に保存」で残せます'; }
      this.one(photo, trouble || 'アルバムに入れました');
    } catch (e) { console.warn(e); this.close(); this.tell('写真を撮れませんでした'); }
  }
  // The camera waits behind the picture that was just taken.
  more() { return this.studio?.active && this.button('もう一枚撮る', () => this.close()); }
  leave() { this.close(); if (this.studio?.active) this.studio.close(); }
  word(text) { const p = document.createElement('p'); p.textContent = text; return p; }
  button(text, act) { const b = document.createElement('button'); b.textContent = text; b.onclick = act; return b; }
  row(...all) { const d = document.createElement('div'); d.className = 'row'; d.append(...all.filter(Boolean)); return d; }
  picture(photo) { const i = new Image(), url = URL.createObjectURL(new Blob([photo.bytes], { type: 'image/jpeg' })); this.urls.push(url); i.src = url; i.alt = photo.text; i.draggable = false; return i; }
  clear() { for (const u of this.urls) URL.revokeObjectURL(u); this.urls = []; }
  close() { this.box.hidden = true; this.box.replaceChildren(); this.clear(); this.kept = []; }
  name(photo) { const d = new Date(photo.when), two = n => String(n).padStart(2, '0'); return `wild-cooking-${d.getFullYear()}${two(d.getMonth() + 1)}${two(d.getDate())}-${two(d.getHours())}${two(d.getMinutes())}${two(d.getSeconds())}.jpg`; }

  one(photo, said = '') {
    this.clear(); const file = new File([photo.bytes], this.name(photo), { type: 'image/jpeg' }), told = this.word(said), send = { files: [file], text: photo.text }; let can = false; try { can = !!navigator.canShare?.(send); } catch {}
    const save = this.button('端末に保存', () => { const a = document.createElement('a'), url = URL.createObjectURL(file); a.href = url; a.download = file.name; a.click(); setTimeout(() => URL.revokeObjectURL(url), 20000); told.textContent = '端末に保存しました'; });
    const share = can && this.button('シェア', async () => { try { await navigator.share(send); told.textContent = ''; } catch (e) { if (e?.name !== 'AbortError') { console.warn(e); share.hidden = true; told.textContent = 'ここではシェア画面を開けません。「端末に保存」か「Xに投稿」を使ってください'; } } });
    const post = this.button('Xに投稿', () => this.post(photo, told));
    const drop = photo.key === undefined ? null : this.button('消す', async () => { if (drop.textContent === '消す') { drop.textContent = '本当に消す'; return; } try { await this.ask('readwrite', s => s.delete(photo.key)); this.all(); } catch (e) { console.warn(e); told.textContent = '消せませんでした'; } });
    this.box.replaceChildren(this.picture(photo), told, this.row(save, share, post, this.button('アルバム', () => this.all()), drop, this.more(), this.button('ゲームに戻る', () => this.leave())));
  }
  // A post cannot carry the picture by its address, so the picture goes to the clipboard, to be pasted.
  async post(photo, told) {
    const address = 'https://x.com/intent/post?text=' + encodeURIComponent(photo.text); let copied = false;
    try { await navigator.clipboard.write([new ClipboardItem({ 'image/png': this.png(photo) })]); copied = true; } catch (e) { console.warn('not copied: ' + e); }
    told.textContent = copied ? '写真をコピーしました。投稿の画面で貼り付けてください　' : '「端末に保存」した写真を、投稿の画面で付けてください　';
    const w = window.open(address, '_blank'); if (w) w.opener = null; else { const a = document.createElement('a'); a.href = address; a.target = '_blank'; a.rel = 'noopener'; a.textContent = '投稿の画面を開く'; told.append(a); }
  }
  async png(photo) { const i = await createImageBitmap(new Blob([photo.bytes], { type: 'image/jpeg' })), c = document.createElement('canvas'); c.width = i.width; c.height = i.height; c.getContext('2d').drawImage(i, 0, 0); i.close(); return new Promise(ok => c.toBlob(ok, 'image/png')); }

  // Six to a leaf, the newest first: only those are read and unpacked.
  async all(leaf = 0) {
    this.box.hidden = false; let keys = []; const each = 6; try { keys = (await this.ask('readonly', s => s.getAllKeys())).reverse(); leaf = Math.max(0, Math.min(leaf, Math.ceil(keys.length / each) - 1)); this.kept = await Promise.all(keys.slice(leaf * each, leaf * each + each).map(k => this.ask('readonly', s => s.get(k)))); } catch (e) { console.warn(e); this.kept = []; }
    if (this.box.hidden) return; this.clear(); const sheet = document.createElement('div'); sheet.className = 'sheet';
    for (const photo of this.kept) { const i = this.picture(photo), b = document.createElement('button'), d = new Date(photo.when), s = document.createElement('span'); s.textContent = `${d.getMonth() + 1}/${d.getDate()} ${d.getHours()}:${String(d.getMinutes()).padStart(2, '0')}`; b.append(i, s); b.onclick = () => this.one(photo); sheet.append(b); }
    this.box.replaceChildren(this.word(keys.length ? `アルバム　${keys.length}枚` : 'アルバムには、まだ写真がありません'), sheet, this.row(leaf > 0 && this.button('新しい写真', () => this.all(leaf - 1)), (leaf + 1) * each < keys.length && this.button('古い写真', () => this.all(leaf + 1)), this.more(), this.button('ゲームに戻る', () => this.leave())));
  }
}
