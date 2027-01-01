// The record book writes files as on the Mac, into the memory of the page. They are read from the store of the browser before the game starts and put there after every dish.
// A store that is full, shut or slow costs the book, never the game: the player is told once, and the next dish tries again.
'use strict';
class MeatStore {
  constructor(tell) { this.tell = tell; this.found = new Map(); this.kept = new Set(); this.seen = new Map(); this.round = 0; }
  async open() {
    try {
      this.base = await Promise.race([new Promise((ok, no) => { const r = indexedDB.open('wild-cooking', 1); r.onupgradeneeded = () => r.result.createObjectStore('files'); r.onsuccess = () => ok(r.result); r.onerror = () => no(r.error); }), new Promise((_, no) => setTimeout(() => no(Error('no answer')), 3000))]);
      this.base.onversionchange = () => this.base.close();
      await new Promise((ok, no) => { const t = this.base.transaction('files'), r = t.objectStore('files').openCursor(); r.onsuccess = () => { const c = r.result; if (c) { this.found.set(c.key, c.value); c.continue(); } }; t.oncomplete = ok; t.onerror = t.onabort = () => no(t.error); });
    } catch (e) { this.trouble = e; console.warn('the book is not kept: ' + e); }
  }
  files(FS, home) {
    // The date on a page: .NET looks for a file with the name of the zone (TZif, here with the one offset of today).
    const zone = new DataView(new ArrayBuffer(54)); [0x54, 0x5a, 0x69, 0x66].forEach((b, n) => zone.setUint8(n, b)); zone.setInt32(36, 1); zone.setInt32(40, 4); zone.setInt32(44, -60 * new Date().getTimezoneOffset()); [0x4c, 0x4f, 0x43, 0].forEach((b, n) => zone.setUint8(50 + n, b)); FS.mkdirTree('/zone'); FS.writeFile('/zone/Here', new Uint8Array(zone.buffer));
    this.FS = FS; this.root = home.slice(0, home.lastIndexOf('/')); FS.mkdirTree(this.root);
    for (const [path, bytes] of this.found) if (path.startsWith(this.root + '/')) { FS.mkdirTree(path.slice(0, path.lastIndexOf('/'))); FS.writeFile(path, bytes); this.kept.add(path); } this.found.clear();
    for (const list of this.lists()) this.seen.set(list, this.mark(list));
  }
  // Layouts can be overwritten. Commit just that slot immediately, even if
  // the player reloads before the next periodic record-book scan.
  readLayout(slot) {
    const path = this.root + '/book-layouts/' + slot + '.plan';
    return this.FS.analyzePath(path).exists ? this.FS.readFile(path) : null;
  }
  writeLayout(slot, bytes) {
    const folder = this.root + '/book-layouts', path = folder + '/' + slot + '.plan';
    this.FS.mkdirTree(folder);
    this.FS.writeFile(path + '.new', bytes);
    this.FS.rename(path + '.new', path);
    try {
      if (!this.base) return false;
      const t = this.base.transaction('files', 'readwrite');
      t.objectStore('files').put(bytes, path);
      t.onabort = () => this.tell('調理場を保存できませんでした。ページを閉じると変更が消えます');
      return true;
    } catch (e) { console.warn('layout was not saved', e); return false; }
  }
  lists() { const FS = this.FS; return FS.readdir(this.root).filter(n => n[0] !== '.').map(n => `${this.root}/${n}/book.json`).filter(p => FS.analyzePath(p).exists); }
  mark(path) { const s = this.FS.stat(path); return +s.mtime + ' ' + s.size; }
  // Called with every picture; looks twice a second whether the game has written a page.
  picture() { if (this.FS && ++this.round % 30 === 0) this.look(); }
  look() { for (const list of this.lists()) { const mark = this.mark(list); if (this.seen.get(list) !== mark) { this.seen.set(list, mark); this.keep(list); } } }
  keep(list) {
    const FS = this.FS, folder = list.slice(0, list.lastIndexOf('/')), names = FS.readdir(folder).filter(n => n[0] !== '.' && !n.endsWith('.new')).map(n => folder + '/' + n).filter(p => p === list || !this.kept.has(p));
    try {
      if (!this.base) throw this.trouble ?? Error('no store'); const t = this.base.transaction('files', 'readwrite'), s = t.objectStore('files'); for (const p of names) s.put(FS.readFile(p), p); // all of a dish or nothing
      t.oncomplete = () => { for (const p of names) this.kept.add(p); this.saved = (this.saved ?? 0) + 1; }; t.onabort = () => this.fail(t.error);
    } catch (e) { this.fail(e); }
  }
  fail(e) { console.warn('the book is not kept: ' + e); if (!this.told) { this.told = true; this.tell(e?.name === 'QuotaExceededError' ? '保存する場所がいっぱいで、記録帳を残せません。ページを閉じると、新しい記録は消えます' : 'このブラウザでは記録帳を残せません。ページを閉じると、記録は消えます'); } }
}
