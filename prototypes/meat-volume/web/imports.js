// The way from the game to draw.js: numbers, and places in the game's memory.
mergeInto(LibraryManager.library, {
  // The start of a game, shared among a few workers: see Ahead.cs and ahead.ts.
  web_ahead_share: function () { return Module['page'].ahead.share; },
  web_ahead_give: function (what, number, at, bytes) { Module['page'].ahead.give(what, number, HEAPU8.slice(at, at + bytes)); },
  web_ahead_take: function (what, number, into) {
    const some = Module['page'].ahead.find(what, number, !!into);
    if (!some) return -1;
    if (into) HEAPU8.set(some, into);
    return some.length;
  },
  web_cook_timers: function (facts) { return Module['page'].host.display.timers(facts); },
  web_cook_advice: function (facts) { return Module['page'].host.display.rackAdvice(facts); },
  web_cook_box: function (action, site, mode, row, dest) {
    HEAP32.set(Module['page'].host.display.box(action, site, mode, row), dest >>> 2);
  },
  web_cook_oven: function (facts, width) { return Module['page'].host.display.oven(facts, width); },
  web_cook_visible: function (ratio, shaft, previous) { return +Module['page'].host.display.visible(ratio, shaft, previous); },
  web_cook_priority: function (bits, left) { return Module['page'].host.display.priority(bits, left); },
  web_cook_caption: function (op, flags, bits, n, a, b, c, dest, capacity) {
    const label = Module['page'].host.display.caption(op, flags, bits, n, a, b, c);
    const state = typeof label === 'string' ? label : label.state;
    const time = typeof label === 'string' ? '' : label.time;
    if (state.length + time.length > capacity) return -1;
    const start = dest >>> 1;
    for (let i=0; i<state.length; i++) HEAPU16[start+i] = state.charCodeAt(i);
    for (let i=0; i<time.length; i++) HEAPU16[start+state.length+i] = time.charCodeAt(i);
    return state.length | (time.length << 8) | ((label.mood || 0) << 16);
  },
  web_cook_limit: function (index) { return Module['page'].host.cooking.limits[index]; },
  web_cook_read: function (core, up, down, darkest, black, brown) {
    return Module['page'].host.cooking.read(core, up, down, darkest, black, brown);
  },
  web_play_shaft: function (f, dx, dy) { return Module['page'].host.play.shaft(f, dx, dy); },
  web_play_pull: function (f, distance, age) { return Module['page'].host.play.pull(f, distance, age); },
  web_play_peel: function (f, age) { return Module['page'].host.play.peel(f, age); },
  web_play_fold: function (f, age) { return Module['page'].host.play.fold(f, age); },
  web_play_drag: function (f, distance) { return Module['page'].host.play.drag(f, distance); },
  web_play_canRecover: function (f, hand) { return Module['page'].host.play.canRecover(f, hand); },
  web_play_recover: function (f, grams, x, z, aboveBoard, aboveGround) { return Module['page'].host.play.recover(f, grams, x, z, aboveBoard, aboveGround); },
  web_play_observe: function (view) { return Module['page'].host.play.observe(view); },
  web_play_navigate: function (request, f) { return Module['page'].host.play.navigate(request, f); },
  web_play_closer: function (hit) { return Module['page'].host.play.closer(hit); },
  web_play_back: function (nailed) { return Module['page'].host.play.back(nailed); },
  web_play_astray: function (f, distance, angle, zoom) { return Module['page'].host.play.astray(f, distance, angle, zoom); },
  web_play_plate: function (f, food) { return Module['page'].host.play.plate(f, food); },
  web_play_oven: function (f, s) { return Module['page'].host.play.oven(f, s); },
  web_play_station: function (f, s, heat) { return Module['page'].host.play.station(f, s, heat); },
  web_play_press: function (f, hit) { return Module['page'].host.play.press(f, hit); },
  web_play_grip: function (f, offset) { return Module['page'].host.play.grip(f, offset); },
  web_play_cancel: function (f) { return Module['page'].host.play.cancel(f); },
  web_play_drop: function (f, distance) { return Module['page'].host.play.drop(f, distance); },
  web_play_step: function (f) { return Module['page'].host.play.step(f); },
  web_play_settle: function (f, frames, duration, distance) { return Module['page'].host.play.settle(f, frames, duration, distance); },
  web_play_landed: function (f) { return Module['page'].host.play.landed(f); },
  web_cook_speed: function (event, a, b, c, at) {
    return Module['page'].host.cooking.speed(event, a, b, c, HEAP32, at >>> 2);
  },
  web_verdict: function (data, length, result) {
    const host = Module['page'].host;
    host.score(host.cooking, HEAPF64.subarray(data >>> 3, (data >>> 3) + length),
      HEAPF64.subarray(result >>> 3, (result >>> 3) + 8));
  },
  web_hunt_aim: function (facts) { return Module['page'].host.session.hunt.aim(facts); },
  web_hunt_edge: function (open, bare, finger, handle, distance) {
    return Module['page'].host.session.hunt.edge(open, bare, finger, handle, distance);
  },
  web_hunt_gate: function (op, flags) { return +Module['page'].host.session.hunt.gate(op, flags); },
  web_hunt_change: function (op, f) { return Module['page'].host.session.hunt.change(op, f); },
  web_hunt_cuts: function (f) { return Module['page'].host.session.hunt.cuts(f); },
  web_hunt_menu: function (f) { return Module['page'].host.session.hunt.menu(f); },
  web_hunt_sides: function (f) { return Module['page'].host.session.hunt.sides(f); },
  web_hunt_food: function (f) { return Module['page'].host.session.hunt.food(f); },
  web_hunt_zone: function (view, f, distance, beside) { return Module['page'].host.session.hunt.zone(view, f, distance, beside); },
  web_camera_duration: function (around, yaw) { return Module['page'].host.camera.duration(around, yaw); },
  web_camera_project: function (data, elapsed, duration) {
    return Module['page'].host.camera.project(HEAPF32, data >>> 2, elapsed, duration);
  },
  web_camera_contact: function (facts, age, after) { return Module['page'].host.camera.contact(facts, age, after); },
  web_camera_pinch: function (facts, width, next, rotation) {
    return Module['page'].host.camera.pinch(facts, width, next, rotation);
  },
  web_hunt_motion: function (op, view, f, a, b) { return Module['page'].host.session.hunt.motion(op, view, f, a, b); },
  web_interaction: function (event, value, detail, distance, at) {
    return Module['page'].host.session.interaction.dispatch(event, value, detail, distance, HEAP32, at >>> 2);
  },
  web_result_menu: function (album, workshop) {
    return Module['page'].host.session.resultMenu(album, workshop);
  },
  web_session: function (event, value, at) {
    return Module['page'].host.session.dispatch(event, value, HEAP32, at >>> 2);
  },
  web_forest: function (current, same) { return Module['page'].host.session.forest(current, !!same); },
  web_routes: function (deer, back, astray, atDeer, selecting) {
    return Module['page'].host.session.routes(!!deer, !!back, !!astray, !!atDeer, !!selecting);
  },
  web_editor_advice: function (facts, above) { return Module['page'].host.yard.editor.advice(facts, above); },
  web_editor_start: function (phase, facts) { return Module['page'].host.yard.editor.start(phase, facts); },
  web_editor: function (event, a, b, c, d, out) {
    return Module['page'].host.yard.editor.handle(event, a, b, c, d, HEAP32, out >>> 2);
  },
  web_editable: function (kind, facts) {
    return +Module['page'].host.yard.editor.editable(kind, facts);
  },
  web_tools: function (wild, rubbing, placing, editable, suspended) {
    return Module['page'].host.yard.editor.tools(!!wild, !!rubbing, !!placing, !!editable, !!suspended);
  },
  web_seat: function (request, kind, wild, tripod, meat, gap, under, surface) {
    return Module['page'].host.yard.editor.seat(request, kind, !!wild, !!tripod, !!meat, !!gap, !!under, !!surface);
  },
  web_yard_reset: function () { Module['page'].host.yard.reset(); Module['page'].host.plans.close(); },
  web_history: function (op, a, b, c, parts, grid, cells, origin, count, result) {
    return Module['page'].host.yard.editor.layout(op, a, b, c, HEAP32, HEAPF32,
      parts >>> 2, grid >>> 2, cells, origin >>> 2, count, result >>> 2);
  },
  web_install: function (id, order, revision, onBed, orders, count) {
    return Module['page'].host.yard.editor.install(id, order, revision, !!onBed,
      HEAP32.subarray(orders >>> 2, (orders >>> 2) + count));
  },
  web_initial_target: function (tripod, hot, slab) {
    return Module['page'].host.yard.editor.initialTarget(!!tripod, hot, slab);
  },
  web_choices: function (facts, kind, wood, rubbing, meat, level, out, capacity) {
    return Module['page'].host.yard.choices(facts, kind, wood, rubbing, meat, level, HEAP32, out >>> 2, capacity);
  },
  web_craft: function (state, x, y, z, bottom) { Module['page'].craftState(state, x, y, z, bottom); },
  web_rub_reset: function () { Module['page'].host.yard.stopRubbing(); },
  web_rub: function (delta, valid, done, lifted) { return Module['page'].host.yard.rub(delta, !!valid, !!done, !!lifted); },
  web_tinder: function (loaded, hot, rackWood, dry, fire, hanging, canHang, lastWood) {
    return Module['page'].host.yard.tinder(!!loaded, !!hot, rackWood, !!dry, !!fire, !!hanging, !!canHang, lastWood);
  },
  web_whole_version: function (version) { Module['page'].host.yard.rememberWhole(version); },
  web_whole: function (meat, loaded, pieces, nailed, version) {
    return +Module['page'].host.yard.wholeAvailable(!!meat, !!loaded, pieces, !!nailed, version);
  },
  web_rig: function (op, state, arg, ptr, length) {
    return Module['page'].host.yard.rig(op, state, arg, HEAP32.subarray(ptr >>> 2, (ptr >>> 2) + length));
  },
  web_cooking_action: function (op, a, b, c, x, y, z, ptr) {
    return Module['page'].host.yard.action(op, a, b, c, x, y, z, HEAP32, HEAPF32, ptr >>> 2);
  },
  web_rack_hot: function (loaded, fire, prepared, heat) {
    return +Module['page'].host.yard.rackHot(!!loaded, !!fire, !!prepared, !!heat);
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
  web_mesh: function (slot, vertices, count, capacity, indices, many, colors, tinted, guides, length) { Module['page'].mesh(HEAPU8, slot, vertices, count, capacity, indices, many, colors, tinted, guides, length); },
  web_free_mesh: function (slot) { Module['page'].freeMesh(slot); },
  web_draw: function (view, items, many, lamps, lit, corners, points, runs, count) { Module['page'].draw(HEAPU8, HEAP32, HEAPF32, view, items, many, lamps, lit, corners, points, runs, count); },
  web_photo__deps: ['$webText'],
  web_photo: function (text, length, yaw, pitch, distance, x, y, z) { Module['page'].photo(webText(text, length), [yaw, pitch, distance, x, y, z]); },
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
  web_run: function (frame, pointer, key, wheel, renew, hear, command, pose) {
    const page = Module['page'], samples = getWasmTableEntry(hear);
    page.memory = () => HEAPU8.length;
    const execute = getWasmTableEntry(frame);
    page.host.run(page, () => page.host.loop.frame(execute), getWasmTableEntry(pointer),
      getWasmTableEntry(key), getWasmTableEntry(wheel), getWasmTableEntry(renew), getWasmTableEntry(command),
      frames => {
        const at = samples(frames) >> 1;
        return HEAP16.slice(at, at + frames * 2);
      }, getWasmTableEntry(pose));
  },
  web_files__deps: ['$FS', '$ENV', '$webText'],
  web_files__postset: "ENV['TZ'] = 'Here'; ENV['TZDIR'] = '/zone';", // see store.js
  web_plan_menu: function (event, value, example, out) {
    return Module['page'].host.plans.menu(event, value, example, HEAP32, out >>> 2);
  },
  web_lesson_tap: function (distance) { return +Module['page'].host.plans.canAdvance(distance); },
  web_deer_outline: function (which, into, capacity) {
    const numbers = Module['page'].host.deer.outline(which);
    if (numbers.length <= capacity) HEAPF64.set(numbers, into >>> 3);
    return numbers.length;
  },
  web_deer_faces: function (part, x, y, z, counts, places, faces) {
    const {v, i} = Module['page'].host.deer.faces(part, [x, y, z]), count = v.length / 8;
    HEAP32[counts >>> 2] = count; HEAP32[(counts >>> 2) + 1] = i.length;
    if (!places) return;
    for (let n = 0, at = places >>> 2; n < count; n++) for (let k = 0; k < 3; k++) HEAPF32[at++] = v[n * 8 + k];
    HEAPU32.set(i, faces >>> 2);
  },
  web_deer_pigment: function (x, y, z) { return Module['page'].host.deer.pigment(x, y, z); },
  web_deer_nap: function (x, y, z) { return Module['page'].host.deer.nap(x, y, z); },
  web_guide__deps: ['$webText'],
  web_guide: function (request, flags, kind, count, drag, a, b, c, name, length, dest, capacity) {
    const text = Module['page'].host.guide.caption(request, flags, kind, count, drag, a,b,c,
      length ? webText(name, length) : '');
    if (text.length > capacity) return -1;
    for (let i = 0; i < text.length; i++) HEAPU16[(dest >>> 1) + i] = text.charCodeAt(i);
    return text.length;
  },
  web_layout: function (op, index, earth, cells, items, count, kinds, size, rx, rz, rackZ, side, back) {
    const page = Module['page'];
    return page.host.plans.exchange(page.store, op, index, HEAPF32.subarray(earth >>> 2, (earth >>> 2) + cells),
      new DataView(HEAPU8.buffer, items >>> 0, count * 16), count, HEAPU8.subarray(kinds, kinds + size),
      rx, rz, rackZ, side, back);
  },
  web_files: function (folder, length) { Module['page'].files(FS, webText(folder, length)); }
});
