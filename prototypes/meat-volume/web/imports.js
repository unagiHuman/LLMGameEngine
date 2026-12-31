// The way from the game to draw.js: numbers, and places in the game's memory.
mergeInto(LibraryManager.library, {
  $webText: function (at, length) { return new TextDecoder('utf-16le').decode(HEAPU8.subarray(at, at + length * 2)); },
  web_program__deps: ['$webText'],
  web_program: function (name, length, glsl, size, lit, lamps) { Module['page'].program(webText(name, length), webText(glsl, size), lit, lamps); },
  web_material__deps: ['$webText'],
  web_material: function (number, line, length, clear) { Module['page'].material(number, webText(line, length), clear); },
  web_texture: function (number, width, height, rgba, srgb, mips, repeat) { Module['page'].texture(number, width, height, HEAPU8.subarray(rgba, rgba + width * height * 4), srgb, mips, repeat); },
  web_free_texture: function (number) { Module['page'].freeTexture(number); },
  web_text__deps: ['$webText'],
  web_text: function (number, text, length, size, width, height, middle, weight) { Module['page'].text(number, webText(text, length), size, width, height, middle, weight); },
  web_mesh: function (slot, vertices, count, indices, many, colors, tinted) { Module['page'].mesh(HEAPU8, slot, vertices, count, indices, many, colors, tinted); },
  web_free_mesh: function (slot) { Module['page'].freeMesh(slot); },
  web_draw: function (view, items, many, lamps, lit, corners, points, runs, count) { Module['page'].draw(HEAPU8, HEAP32, HEAPF32, view, items, many, lamps, lit, corners, points, runs, count); },
  web_photo__deps: ['$webText'],
  web_photo: function (text, length) { Module['page'].photo(webText(text, length)); },
  web_hud_button__deps: ['$webText'],
  web_hud_button: function (slot, action, style, flags, forest, x, y, w, h, name, n, reason, m) {
    Module['page'].host.hud.button(slot, action, style, flags, forest, x, y, w, h, webText(name, n), webText(reason, m));
  },
  web_hud_label__deps: ['$webText'],
  web_hud_label: function (slot, text, n, x, y, value) {
    Module['page'].host.hud.label(slot, webText(text, n), x, y, value);
  },
  web_hud_timer__deps: ['$webText'],
  web_hud_timer: function (slot, x, y, w, h, tipX, tipY, selected, mood, at, ends, count, state, n, time, m, font) {
    Module['page'].host.hud.timer(slot, x, y, w, h, tipX, tipY, !!selected, mood, at,
      HEAPF32.subarray(ends >> 2, (ends >> 2) + count), webText(state, n), webText(time, m), font);
  },
  web_hud_trim: function (buttons, timers) { Module['page'].host.hud.trim(buttons, timers); },
  // Logical font size chosen by the browser UI when the play area resizes.
  web_card_font: function () { return Module['page'].host.ui.cardFont; },
  web_options: function () { return Module['page'].host.options; },
  web_input_mode: function (multi, outside) { Module['page'].host.input.stage(!!multi, !!outside); },
  web_album: function () { Module['page'].album?.all(); },
  web_read: function (rgba) { Module['page'].read(HEAPU8.subarray(rgba, rgba + 1920 * 1080 * 4)); },
  web_run__deps: ['$getWasmTableEntry'],
  web_run: function (frame, pointer, key, wheel, renew, hear, command) {
    const page = Module['page'], samples = getWasmTableEntry(hear);
    page.memory = () => HEAPU8.length;
    page.host.run(page, getWasmTableEntry(frame), getWasmTableEntry(pointer),
      getWasmTableEntry(key), getWasmTableEntry(wheel), getWasmTableEntry(renew), getWasmTableEntry(command),
      frames => {
        const at = samples(frames) >> 1;
        return HEAP16.slice(at, at + frames * 2);
      });
  },
  web_files__deps: ['$FS', '$ENV', '$webText'],
  web_files__postset: "ENV['TZ'] = 'Here'; ENV['TZDIR'] = '/zone';", // see store.js
  web_keep_layout: function (slot) { return Module['page'].store.keepLayout(slot); },
  web_files: function (folder, length) { Module['page'].files(FS, webText(folder, length)); }
});
