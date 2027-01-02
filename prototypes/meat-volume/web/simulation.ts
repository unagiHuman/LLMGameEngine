// The main thread owns all browser surfaces. Only complete, ordered simulation
// replies can change the scene, and only at the start of an animation frame.
async function runSimulation(api: SimulationApi, page: MeatPage, host: MeatBrowser, module: WebAssembly.Module) {
  const worker = new Worker('worker.js', {name: 'wild-cooking'});
  let events: InputEventData[] = [];
  let displayed = 0, memory = 0;
  let last: PackedScene | undefined;
  let retained: ArrayBuffer | undefined, spare: ArrayBuffer | undefined;
  let ready = false, renew = false, restoring = false;
  let commandPending = false, awaitingCommand = false;
  const actions: number[] = [];
  const blocked = () => page.gone || page.album.open || page.studio.active || restoring || page.craft.active;
  const command: SendCommand = request => {
    if (request === -1) {
      commandPending = false;
      events.push(['command', -1, displayed]);
      return 0;
    }
    if (commandPending || awaitingCommand) return 0;
    if (!request) {
      let mask = 0, duplicates = 0;
      for (const bit of actions) if (bit > 0) { duplicates |= mask & bit; mask |= bit; }
      return mask & ~duplicates;
    }
    const handle = displayedHandle(request);
    if (!actions.includes(handle) || (request > 0 && actions.indexOf(request) !== actions.lastIndexOf(request))) return 0;
    if (page.craft.takes(request)) return 1;
    page.stats?.command(request);
    events.push(['command', request, displayed]);
    commandPending = true;
    return 1;
  };
  const pointer: SendPointer = (...args) => {
    page.stats?.point(args[1]);
    // Preserve the actual stroke and every press/release, even while a
    // previous cut is running. Only adjacent mouse hover samples coalesce.
    const prev = events.at(-1);
    if (!host.input.pointing && args[1] === PointerKind.Move &&
        prev?.[0] === 'pointer' && prev[1][1] === PointerKind.Move && prev[1][0] === args[0]) events.pop();
    events.push(['pointer', args]);
  };
  function apply(packet: GamePacket, id: number) {
    memory = packet.memory;
    page.holds = packet.holds;
    displayed = id;
    ready = packet.end === 0;
    awaitingCommand = false;
    // A context loss can leave one pre-loss snapshot in flight. Consume
    // its resource and HUD changes, then request all meshes from the solver.
    if (restoring && !renew) restoring = false;
    let presented = false;
    for (const change of packet.changes) {
      const [op, args] = change;
      switch (op) {
        case 'program': page.program(...args); break;
        case 'material': page.material(...args); break;
        case 'texture': page.texture(...args); break;
        case 'text': page.text(...args); break;
        case 'freeTexture': page.freeTexture(...args); break;
        case 'freeMesh': page.freeMesh(...args); break;
        case 'upload': if (!restoring) page.upload(...args); break;
        case 'present':
          if (restoring) break;
          last = args[0];
          page.present(last);
          presented = true;
          break;
        case 'photo': if (!restoring) page.photo(...args); break;
        case 'craftState': page.craftState(...args); break;
        case 'album': page.album.all(); break;
        case 'note': host.ui.note(...args); break;
        case 'stage':
          host.input.stage(...args);
          events = [];
          commandPending = false;
          break;
        case 'button':
          // Disabled buttons and hold-only controls aren't commands.
          const [slot, action, , flags, , , , , , , reason] = args;
          actions[slot] = reason || (flags & 2) ? 0 : action;
          host.hud.button(...args);
          break;
        case 'timer': host.hud.timer(...args); break;
        case 'label': host.hud.label(...args); break;
        case 'trim': actions.length = args[0]; host.hud.trim(...args); break;
      }
    }
    host.hud.finishFrame();
    if (packet.pcm) page.sound.play(packet.pcm);
    // The last draw may run again if a solver step overruns. Its views
    // stay valid until a newer picture supersedes them.
    if (presented) {
      spare = retained;
      retained = packet.recycle;
    } else spare = packet.recycle;
    if (page.stats) {
      page.stats.workerMs = packet.workerMs;
      page.stats.transfer = packet.bytes;
      if (presented) page.stats.applied(packet.inputAt);
    }
  }
  // RAF timestamps may be a little early even on a steady 60 Hz display.
  const sim = api.createSimulation<BootGame, StepGame, GamePacket>(worker, {hz: 60, toleranceMs: 2, apply, timeoutMs: 90000});
  const asked = new URLSearchParams(location.search).get('ahead'); // to compare: 0 alone, a number of helpers, or new for nothing kept
  const program = asked === null || asked === 'check' ? page.mark : undefined;
  const ahead = asked === '0' ? [] : (program && await keptAhead(program)) ||
    await workAhead(module, host.options, Number(asked) || undefined, program);
  await sim.start({module, options: host.options, font: host.ui.cardFont, ahead}, ahead.map(([, bytes]) => bytes.buffer));
  if (page.stats) page.stats.asyncMode = true;
  page.memory = () => memory;
  page.renew = () => { last = retained = undefined; restoring = renew = true; };
  const progress = host.progress = new BrowserProgress(command,
    () => !ready || blocked() || document.hidden || host.input.pointing);
  progress.shortcuts();
  const cancel = host.input.attach(host.canvas, blocked, pointer,
    (...args) => events.push(['key', args]), (...args) => events.push(['wheel', args]), () => progress.cancel());
  window.addEventListener('pagehide', () => worker.postMessage({flush: true}));
  page.craft.settle(host.woods);
  page.craft.cancel = cancel;
  page.craft.send = request => { events.push(['command', request, displayed]); return 1; };
  host.input.onStage = () => page.craft.again();
  let before = 0, paused = false, started = false;
  function round(now: number) {
    if (page.gone || page.album.open || document.hidden) {
      if (!paused) cancel();
      paused = true;
      before = now;
      requestAnimationFrame(round);
      return;
    }
    const studio = page.studio, from = performance.now();
    if (studio.active && !paused) cancel();
    paused = studio.active;
    try {
      const state = sim.begin(now);
      if (studio.active) {
        // The game stands still. Only the eye goes about.
        if (!state.fresh && last) page.present(last);
        const pose = state.ready && studio.take(renew);
        if (pose && sim.submit({events: [], renew, font: host.ui.cardFont, audio: 0, recycle: spare, pose}, spare ? [spare] : [])) { renew = false; spare = undefined; }
        else if (state.ready) studio.still();
        before = now;
        page.sent = 0;
        requestAnimationFrame(round);
        return;
      }
      if (!state.fresh && last) page.present(last);
      if (!started && page.pictures) { started = true; page.first(); }
      if (state.ready && (state.due || events.length || renew) && !page.album.open) {
        const input = {
          events, renew, font: host.ui.cardFont, audio: started ? page.sound.demand() : 0,
          recycle: spare, inputAt: page.stats?.takeInput(),
        };
        if (sim.submit(input, spare ? [spare] : [])) {
          events = [];
          awaitingCommand = commandPending;
          renew = commandPending = false;
          spare = undefined;
        }
      }
      const elapsed = performance.now() - from;
      if (started) {
        if (page.stats) {
          page.stats.reused = !state.fresh;
          page.stats.ageMs = state.ageMs;
          page.stats.record(now - before, elapsed, page);
        }
        if (page.keep) page.times.push([now - before, elapsed, page.sent, page.drawn, page.heard]);
      }
      before = now;
      page.sent = 0;
      requestAnimationFrame(round);
    } catch (error) {
      sim.stop();
      page.stopped(error);
    }
  }
  page.round = round;
  requestAnimationFrame(round);
}
