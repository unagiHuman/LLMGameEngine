export default ({part, events, check}) => {
  const press = (type, code) => window.dispatchEvent(new KeyboardEvent(type, {code}));
  press('keydown', 'KeyD');
  check.by(0.5, () => part.position.x > 1, 'D moves it to the right');
  let hits = 0, saved = null;
  check.by(1.8, () => hits === 3 && part.lives === 2, 'three hits at once cost one life');
  return {
    update(seconds, time) {
      if (time > 1 && hits < 3) { events.tell('hit', {from: part.position}); hits++; }
      if (time > 1.2 && !saved) {
        press('keyup', 'KeyD');
        saved = part.save();
        part.load({place: [0, 0.4, 0], lives: 1});
        check(part.position.x === 0 && part.lives === 1, 'load() puts it back');
        part.load(saved);
      }
    },
  };
};
