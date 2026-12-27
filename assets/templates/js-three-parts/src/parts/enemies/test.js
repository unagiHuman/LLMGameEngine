export default ({part, events, check}) => {
  check(part.count === 3, 'three balls at the start');
  let hits = 0;
  events.on('hit', ({from}) => { hits++; check(Number.isFinite(from.x), 'hit says where it came from'); });
  check.by(1.8, () => hits > 0, 'a ball reaches the player');
  const saved = part.save();
  part.load({...saved, balls: saved.balls.slice(0, 1)});
  check(part.count === 1, 'load() puts back what save() gave');
  part.load({...saved, balls: [[2, 2, 2.6]]}); // near enough to arrive in time, whatever the random places were
};
