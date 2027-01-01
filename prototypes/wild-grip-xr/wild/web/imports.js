// The way from the game to draw.js: numbers, and places in the game's memory.
mergeInto(LibraryManager.library, {
  web_xr_read: function (p) {
    const frame=Module['page'].xrHand;
    if (!frame) return 0;
    if (frame.length!==21) return 0;
    HEAPF32.set(frame,p>>>2);
    HEAPF32[(p>>>2)+21]=Module['page'].xrPreparedDraw ? 1 : 0;
    return 1;
  },
  web_xr_ack: function (p) {
    Module['page'].xrGrip=Array.from(HEAPF32.subarray(p>>>2,(p>>>2)+52));
  },
  web_solver_now: function () { return Module['page'].solverClock?.() ?? performance.now(); },
  web_solver_stats: function (steps,subs,total,search,contacts,constraints,sheet,meat,setup,sweep,grid,query,organise,resolve,edges,pairs) {
    Module['page'].solverStats={steps,subs,total,search,contacts,constraints,sheet,meat,setup,sweep,grid,query,organise,resolve,edges,pairs};
  },
  web_heat_ready: function () { return Module['page'].thermal?.ready() ? 1 : 0; },
  web_heat_start: function (graph,n,sy,sz,fine,a,b,c,d) {
    return Module['page'].thermal.begin(HEAPU8,graph,n,sy,sz,fine,a,b,c,d);
  },
  web_heat_finish: function (id,n,address) {
    return Module['page'].thermal.finish(HEAPU8,id,n,address);
  },
  web_xr_stats: function (coarseSteps,coarsePoints,coarseLinks,coarseActive,heatBatches,heatSeconds,heatJobs,heatLocal,heatRejected,heatMaxGrains) {
    Module['page'].xrMetrics={coarseSteps,coarsePoints,coarseLinks,coarseActive,heatBatches,heatSeconds,heatJobs,heatLocal,heatRejected,heatMaxGrains};
  },
  web_skin_ready: function () { return Module['page'].skinPool?.ready() ? 1 : 0; },
  web_skin_contacts: function (n, f, m, q, cap, pos, prior, rest, sheets, planes, start, index, ids, out) {
    return Module['page'].skinPool.search(HEAPU8, n, f, m, q, cap, pos, prior, rest, sheets, planes, start, index, ids, out);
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
  web_mesh: function (slot, vertices, count, indices, many, colors, tinted, recolor) { Module['page'].mesh(HEAPU8, slot, vertices, count, indices, many, colors, tinted, recolor); },
  web_fur_ready: function () { return Module['page'].renderer?.gpuHair === true ? 1 : 0; },
  web_fur: function (slot, poses, faces, guides, density) { Module['page'].fur(HEAPU8, slot, poses, faces, guides, density); },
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
  web_files: function (folder, length) { Module['page'].files(FS, webText(folder, length)); }
});
