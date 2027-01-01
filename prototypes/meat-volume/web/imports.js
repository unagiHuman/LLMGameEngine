// The way from the game to draw.js: numbers, and places in the game's memory.
mergeInto(LibraryManager.library, {
  web_cook_limit: function (index) { return Module['page'].host.cooking.limits[index]; },
  web_cook_read: function (core, up, down, darkest, black, brown) {
    return Module['page'].host.cooking.read(core, up, down, darkest, black, brown);
  },
  web_fire_access: function (oven, busy, nearView, yard, wild, rack) {
    return Module['page'].host.cooking.access(!!oven, !!busy, !!nearView, !!yard, !!wild, !!rack);
  },
  web_cook_speed: function (event, a, b, c, at) {
    return Module['page'].host.cooking.speed(event, a, b, c, HEAP32, at >>> 2);
  },
  web_verdict: function (data, length, result) {
    const host = Module['page'].host;
    host.score(host.cooking, HEAPF64.subarray(data >>> 3, (data >>> 3) + length),
      HEAPF64.subarray(result >>> 3, (result >>> 3) + 8));
  },
  web_session: function (event, value, at) {
    return Module['page'].host.session.dispatch(event, value, HEAP32, at >>> 2);
  },
  web_forest: function (current, same) { return Module['page'].host.session.forest(current, !!same); },
  web_routes: function (deer, back, astray, atDeer, selecting) {
    return Module['page'].host.session.routes(!!deer, !!back, !!astray, !!atDeer, !!selecting);
  },
  web_adjust: function (command, move, step, degrees, value) {
    return Module['page'].host.yard.adjust(command, !!move, step, degrees, value);
  },
  web_yard_reset: function () { Module['page'].host.yard.reset(); Module['page'].host.plans.close(); },
  web_choices: function (facts, selected, kind, wood, rubbing, meat, level, out, capacity) {
    return Module['page'].host.yard.choices(facts, selected, kind, wood, rubbing, meat, level, HEAP32, out >>> 2, capacity);
  },
  web_rub_reset: function () { Module['page'].host.yard.stopRubbing(); },
  web_rub: function (delta, valid, done, lifted) { return Module['page'].host.yard.rub(delta, !!valid, !!done, !!lifted); },
  web_tinder: function (loaded, hot, rackWood, selected, dry, creating, fire, hanging, canHang, lastWood) {
    return Module['page'].host.yard.tinder(!!loaded, !!hot, rackWood, selected, !!dry, !!creating, !!fire, !!hanging, !!canHang, lastWood);
  },
  web_whole_version: function (version) { Module['page'].host.yard.rememberWhole(version); },
  web_whole: function (meat, loaded, pieces, nailed, version) {
    return +Module['page'].host.yard.wholeAvailable(!!meat, !!loaded, pieces, !!nailed, version);
  },
  web_assemble: function (wild, rack, meat, branches, tripod) {
    return +Module['page'].host.yard.canAssemble(!!wild, !!rack, !!meat, branches, !!tripod);
  },
  web_rack_hot: function (loaded, fire, prepared, heat) {
    return +Module['page'].host.yard.rackHot(!!loaded, !!fire, !!prepared, !!heat);
  },
  web_rack_block: function (whole, fire, obstructed, power) {
    return Module['page'].host.yard.rackBlock(!!whole, !!fire, !!obstructed, power);
  },
  $webText: function (at, length) { return new TextDecoder('utf-16le').decode(HEAPU8.subarray(at, at + length * 2)); },
  web_program__deps: ['$webText'],
  web_program: function (name, length, glsl, size, lit, lamps) { Module['page'].program(webText(name, length), webText(glsl, size), lit, lamps); },
  web_material__deps: ['$webText'],
  web_material: function (number, line, length, clear) { Module['page'].material(number, webText(line, length), clear); },
  web_texture: function (number, width, height, rgba, srgb, mips, repeat) { Module['page'].texture(number, width, height, HEAPU8.subarray(rgba, rgba + width * height * 4), srgb, mips, repeat); },
  web_free_texture: function (number) { Module['page'].freeTexture(number); },
  web_text__deps: ['$webText'],
  web_text: function (number, text, length, size, width, height, middle, weight) { Module['page'].text(number, webText(text, length), size, width, height, middle, weight); },
  web_mesh: function (slot, vertices, count, capacity, indices, many, colors, tinted) { Module['page'].mesh(HEAPU8, slot, vertices, count, capacity, indices, many, colors, tinted); },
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
  web_plan_menu: function (event, value, out) {
    return Module['page'].host.plans.menu(event, value, HEAP32, out >>> 2);
  },
  web_plan_block: function (meat, whole) { return Module['page'].host.plans.block(!!meat, !!whole); },
  web_layout: function (op, index, earth, cells, items, count, kinds, size, rx, rz, rackZ, side, back) {
    const page = Module['page'];
    return page.host.plans.exchange(page.store, op, index, HEAPF32.subarray(earth >>> 2, (earth >>> 2) + cells),
      new DataView(HEAPU8.buffer, items >>> 0, count * 16), count, HEAPU8.subarray(kinds, kinds + size),
      rx, rz, rackZ, side, back);
  },
  web_files: function (folder, length) { Module['page'].files(FS, webText(folder, length)); }
});
