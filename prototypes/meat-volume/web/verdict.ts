// Result codes select the shared Japanese captions in MeatVerdict.cs.
// A single call receives surface totals, two directional spreads and one (cold-quarter mean, mass)
// pair per piece, including small slices that fell between normal samples.
const enum Inside { None, Raw, Partial, Over, Rare, MediumRare, Medium, Well }
const enum Outside { None, Juicy, Moist, Dry, Burnt, Pale, Patchy, Almost, Golden, Bare, OneSide }
const enum Advice {
  Bone, Reheat, SteamLonger, SteamLessFire, Unwrap, Seal, SteamBest, SteamGood,
  Golden, CookThrough, TurnSoon, RemoveSoon, TurnEvenly, WarmCore, Good, WholeLight, WholeSpin
}
const enum Dish { Bone, Whole, Slices, Cut }

// The native game rounds midpoint ties to the nearest even integer.
function roundPoints(value: number) {
  const floor = Math.floor(value);
  return value - floor === .5 && floor % 2 === 0 ? floor : Math.round(value);
}

function scoreDish(rules: CookingRules, data: Float64Array, result: Float64Array) {
  const [grain, stride, open, brown, black, grilled, toasted, steamed, wrapped, juice, around, along] = data;
  const count = (data.length - 12) / 2;
  // The plate samples every seventh grain. Allow one degree for the coarser sample.
  const ready = rules.ready - 1, late = rules.late + .5;
  let grams = 0, core = 0, good = 0, raw = 0, over = 0;
  for (let i = 12; i < data.length; i += 2) {
    const middle = data[i], mass = data[i+1];
    grams += mass;
    core += middle * mass;
    if (middle < rules.rare) raw += mass;
    if (middle >= rules.over) over += mass;
    good += mass * (middle < rules.rare ? 0 : middle < ready
      ? .45 + .35 * Math.fround(middle - rules.rare) / (ready - rules.rare)
      : middle < late ? 1 : middle < rules.over ? .8 : .45);
  }
  if (grams < 1) {
    result.set([1, 0, 0, 0, Inside.None, Outside.None, Advice.Bone, Dish.Bone]);
    return;
  }
  core /= grams;
  good /= grams;
  // A cut made after grilling exposes new pale surfaces. Cap the denominator
  // at the estimated surface of the same mass before cutting.
  const lump = 8 * Math.pow(grams / grain, 2/3) / stride;
  const share = Math.fround(Math.min(1, brown / Math.max(1, Math.min(open, lump))));
  const burnt = brown > 0 ? Math.fround(black / brown) : 0;
  const fraction = Math.min(1, steamed * stride * grain / grams);
  const water = wrapped > 0 ? juice / wrapped : 0;
  const moist = steamed > 0 ? Math.max(0, Math.min(1, (water - .55) / .35)) *
    Math.min(1, wrapped / (.8 * steamed)) : 0;
  const grill = steamed === 0 ? share :
    toasted / Math.max(1, Math.min(grilled, lump * Math.pow(1 - fraction, 2/3)));
  const finish = fraction * moist + (1 - fraction) * Math.min(1, grill / .7);
  const isRaw = raw > .3 * grams;
  const charred = burnt > Math.fround(.30), dark = burnt > Math.fround(.12);
  const stars = isRaw ? ((steamed === 0 ? share : finish) > .5 ? 2 : 1)
    : Math.min(raw > 0 ? 4 : 5, Math.max(1, 1 + roundPoints(2.5 * good + 1.5 * finish)
      - (charred ? 2 : dark ? 1 : 0)));
  const dish = count === 1 && grams > 8000 ? Dish.Whole : count > 1 ? Dish.Slices : Dish.Cut;
  const inside = raw > .95 * grams ? Inside.Raw : raw > 0 ? Inside.Partial :
    over > .5 * grams ? Inside.Over : core < ready ? Inside.Rare : core < late ? Inside.MediumRare :
    core < rules.over ? Inside.Medium : Inside.Well;
  let outside = steamed > 0 ? moist >= .75 ? Outside.Juicy : moist >= .4 ? Outside.Moist : Outside.Dry
    : charred ? Outside.Burnt : brown === 0 ? Outside.Bare : share < Math.fround(.06) ? Outside.Pale :
      share < Math.fround(.40) ? Outside.Patchy : share < Math.fround(.70) ? Outside.Almost : Outside.Golden;
  let advice = raw > 0 && !isRaw ? Advice.Reheat :
    steamed > 0 ? isRaw || core < ready ? Advice.SteamLonger : dark ? Advice.SteamLessFire :
      over > .5 * grams ? Advice.Unwrap : moist < .75 ? Advice.Seal :
      stars === 5 ? Advice.SteamBest : Advice.SteamGood
    : stars === 5 ? Advice.Golden : isRaw ? Advice.CookThrough : dark ? Advice.TurnSoon :
      over > .5 * grams ? Advice.RemoveSoon :
      dish === Dish.Whole && core >= ready && (outside === Outside.Pale || outside === Outside.Bare) ? Advice.WholeLight :
      share < Math.fround(.70) ? Advice.TurnEvenly : core < ready ? Advice.WarmCore : Advice.Good;
  if (dish === Dish.Whole && (advice === Advice.TurnEvenly || advice === Advice.TurnSoon) && around > along)
    advice = Advice.WholeSpin;
  // The browned share of a deer is counted against a lump of its weight, so one side alone can fill it.
  if (dish === Dish.Whole && steamed === 0 && around > along && around > .30) {
    advice = Advice.WholeSpin;
    if (outside === Outside.Almost || outside === Outside.Golden) outside = Outside.OneSide;
  }
  result.set([stars, core, share, burnt, inside, outside, advice, dish]);
}
