// Explicit wire IDs, independent of the ordering of the C# enums.
// WebCommands.cs returns the available bits on 0, cancels a request on -1.
const commands = {
  visit: 1 << 0, side: 1 << 1, overhead: 1 << 2,
  hang: 1 << 3, raise: 1 << 4, lower: 1 << 5, untie: 1 << 6, undo: 1 << 7,
  fast: 1 << 8, normal: 1 << 9, bench: 1 << 10, deer: 1 << 11,
  plate: 1 << 12, finish: 1 << 13, continue: 1 << 14,
  review: 1 << 15, closeReview: 1 << 16, resume: 1 << 17,
  sameForest: 1 << 18, otherForest: 1 << 19, restart: 1 << 20
} as const;
type GameCommand = keyof typeof commands;
type SendCommand = (request: number) => number;

class BrowserProgress {
  constructor(private send: SendCommand, private blocked: () => boolean) {}

  available(): GameCommand[] {
    if (this.blocked()) return [];
    const mask = this.send(0);
    return (Object.keys(commands) as GameCommand[]).filter(name => (mask & commands[name]) !== 0);
  }

  // Success means accepted for the next frame. The target is checked again there.
  request(name: GameCommand): boolean {
    return Object.hasOwn(commands, name) && this.activate(commands[name]);
  }

  // Buttons outside the named set get a temporary handle for their displayed slot.
  activate(action: number): boolean {
    return !this.blocked() && this.send(action) === 1;
  }

  cancel() { this.send(-1); }

  shortcuts() {
    const keys: Record<string, GameCommand[]> = {
      KeyB: ['visit'], KeyV: ['side', 'overhead'], KeyH: ['hang', 'raise', 'lower'],
      KeyU: ['undo'], KeyP: ['plate'], KeyI: ['review', 'closeReview'],
      KeyC: ['continue', 'resume']
    };
    window.addEventListener('keydown', event => {
      if (event.defaultPrevented || event.isComposing || event.metaKey || event.ctrlKey || event.altKey ||
          event.target instanceof Element && event.target.closest('button,input,textarea,select,[contenteditable]')) return;
      const choices = event.shiftKey ? (event.code === 'Enter' ? ['finish'] as const : null) : keys[event.code];
      if (!choices || this.blocked()) return;
      event.preventDefault();
      if (event.repeat) return;
      const active = this.available();
      const name = choices.find(name => active.includes(name));
      if (name) this.request(name);
    });
  }
}
