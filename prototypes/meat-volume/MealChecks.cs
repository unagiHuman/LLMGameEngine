using System.Numerics;
using System.Text;

namespace MeatVolumePrototype;

/// <summary>Numerical checks of eating. No GPU.</summary>
public static class MealChecks
{
    public static bool Run(string? report)
    {
        var text = new StringBuilder(); bool all = true; object gate = new();
        void Check(string name, bool ok, string detail) { lock (gate) { all &= ok; string s = $"{(ok ? "ok  " : "FAIL")} {name}: {detail}"; Console.WriteLine(s); text.AppendLine(s); } }
        Vector3 eye = new(0, .40f, .55f), target = new(0, 0, 0);
        Taste Served(float core, float salt, float fibre) => new(30, core, .5f, 0, .6f, salt, fibre); var plain = new Taste(30, 56, .5f, 0, .6f);
        Check("salt and the cut count at the plate only", plain.Stars == 3 && Served(56, 0, 25).Stars == 2 && Served(56, .8f, 25).Stars == 3 && Served(56, 3, 25).Stars == 2 && Served(62, .8f, 25).Stars == 2 && Served(62, .8f, 9).Stars == 3 && Served(62, 0, 9).Stars == 2 && Served(75, .8f, 9).Stars == 2 && Served(40, .8f, 9).Stars == 0, $"{plain.Words} | {Served(56, 0, 25).Words} | {Served(56, .8f, 9).Words} | {Served(56, 3, 9).Words} | {Served(75, .8f, 25).Words}");
        Book(Check);
        Parallel.Invoke(
        () => {
            // One mouthful out of a slice 20 mm thick.
            var (v, s, soft) = HeatChecks.Steak(.010); HeatChecks.OnPlate(soft); for (int n = 0; n < 40; n++) soft.Step(); var heat = new MeatHeat(v, soft); var meal = new MeatMeal(v, soft, heat); var was = (bool[])v.Inside.Clone(); int grains = was.Count(b => b); double whole = Surface(s).Volume;
            var answer = meal.Begin(Middle(v), eye, target); int steps = 0; while (!meal.Due && steps++ < 200) { meal.Step(); soft.Step(); } var held = soft.Measure(); var at = Enumerable.Range(0, was.Length).Where(i => was[i]).ToDictionary(i => i, soft.At); var taste = meal.Bite();
            int gone = grains - v.Inside.Count(b => b), added = Enumerable.Range(0, was.Length).Count(i => v.Inside[i] && !was[i]); var after = Surface(s); double unit = v.H * v.H * v.H * 1e6;
            var lost = at.Where(p => !v.Inside[p.Key]).Select(p => p.Value).ToArray(); var middle = lost.Aggregate(Vector3.Zero, (a, b) => a + b) / Math.Max(1, lost.Length); float wide = lost.Max(p => p.X) - lost.Min(p => p.X), far = lost.Max(p => Vector3.Distance(p, middle));
            Check("one mouthful", answer == MeatMeal.Answer.Yes && taste is not null && gone * unit is > 12 and < 36 && added == 0 && wide is > .045f and < .068f && far < .042f, $"{gone * unit:F1} cm3 of {grains * unit:F0}, {wide * 1000:F0} mm wide, nothing gone further than {far * 1000:F0} mm from its middle, after {steps} steps");
            Check("the bitten lump stays closed", after.Open == 0 && Math.Abs(after.Volume / whole - (grains - gone) / (double)grains) < .02 && soft.Pieces.Count <= 3, $"open edges {after.Open}, drawn volume {after.Volume / whole * 100:F1} % and grains {(grains - gone) * 100.0 / grains:F1} % of before, {soft.Pieces.Count} lumps");
            float fastest = 0; int inverted = 0; while (meal.Active && steps++ < 700) { meal.Step(); soft.Step(); if (steps % 10 == 0) inverted += soft.Measure().Inverted; } for (int n = 0; n < 90; n++) soft.Step(); var end = soft.Measure(); fastest = end.Fastest;
            Check("it is put back and lies still", !meal.Active && !soft.Holding && inverted == 0 && fastest < .03f && end.Highest < soft.PlateTop + .035f, $"after {steps} steps, highest point {(end.Highest - soft.PlateTop) * 1000:F0} mm above the plate, fastest {fastest * 1000:F1} mm/s, inverted cells {inverted}");
        },
        () => {
            // Bite after bite until nothing is left.
            var (v, s, soft) = HeatChecks.Steak(.010); HeatChecks.OnPlate(soft); for (int n = 0; n < 40; n++) soft.Step(); var meal = new MeatMeal(v, soft, new(v, soft)); int start = v.Inside.Count(b => b), last = start, open = 0, inverted = 0, steps = 0; bool less = true; double eaten = 0;
            while (!meal.Finished && steps++ < 6000)
            {
                if (!meal.Active) { int any = Array.FindIndex(v.Inside, b => b); if (any < 0 || meal.Begin(any, eye, target) != MeatMeal.Answer.Yes) break; } else if (meal.Since == 45) meal.Begin(0, eye, target);
                meal.Step(); if (meal.Due && meal.Bite() is { } t) { int now = v.Inside.Count(b => b); less &= now < last; last = now; eaten += t.Grams; open += Surface(s).Open; } soft.Step(); if (steps % 20 == 0) inverted += soft.Measure().Inverted;
            }
            double grams = start * v.H * v.H * v.H * 1.06e6; for (int n = 0; n < 60; n++) soft.Step();
            Check("eaten up", meal.Finished && less && open == 0 && inverted == 0 && meal.Bites is > 3 and < 20 && last * v.H * v.H * v.H * 1.06e6 < .15 * grams && eaten > .85 * grams, $"{meal.Bites} bites, {eaten:F0} of {grams:F0} g in the mouth, {last * v.H * v.H * v.H * 1.06e6:F1} g of scraps left, open edges {open}, inverted cells {inverted}, {steps} steps");
        },
        () => {
            // One fault named, and the one that cost the most.
            {
                var good = new Taste(30, 56, .5f, 0, .7f, .8f, 20); var cases = new (Taste[] Eaten, string Has)[]
                {
                    ([good], ""), ([good with { Core = 39 }, good with { Core = 41 }, good], "60 g が生焼け"), ([good with { Charred = .6f }], "黒こげ"), ([good with { Salt = .1f }, good], "30 g が塩不足"), ([good with { Salt = 2.5f }], "塩のかけすぎ"),
                    ([good with { Core = 59.5f, Fibre = 12 }, good with { Core = 60, Fibre = 30 }], "30 g が厚くてかため"),
                    ([good with { Core = 75 }], "焼きすぎ"), ([good with { Core = 61, Fibre = 28 }], "厚くてかため"), ([good with { Crust = .05f }], "焼き目"), ([good with { Core = 49 }], "レア"), ([good with { Core = 61, Fibre = 28, Salt = null }], "少し焼きすぎ"), ([good with { Core = 61, Fibre = 28, Salt = .1f }], "塩不足"), ([good with { Core = 39 }, good with { Salt = .1f }], "生焼け"),
                };
                var wrong = cases.Where(c => c.Has.Length == 0 ? Taste.Why(c.Eaten).Length > 0 : !Taste.Why(c.Eaten).Contains(c.Has)).Select(c => $"{c.Has} <- {Taste.Why(c.Eaten)}").ToArray(); Check("the reason for lost stars", wrong.Length == 0, wrong.Length == 0 ? $"{cases.Length} cases" : string.Join(" | ", wrong));
            }
            // The whole haunch is not lifted to the mouth.
            var (v, s) = MeatChecks.Make(MeatShapes.Size, .002, MeatShapes.Haunch); var soft = new MeatSoft(v, s); var meal = new MeatMeal(v, soft, new(v, soft)); var answer = meal.Begin(Middle(v), eye, target); Check("too big to bite", answer == MeatMeal.Answer.TooBig && !soft.Holding && !meal.Active, $"{answer}, {v.GrainCount * v.H * v.H * v.H * 1060:F1} kg");
        },
        () => {
            // The same steak, fried for longer and longer on both sides.
            float[] times = [0, 45, 75, 105, 125, 150, 210, 480]; var tastes = new (Taste Taste, float Middle)[times.Length]; var wet = new float[times.Length];
            Parallel.For(0, times.Length, new ParallelOptions { MaxDegreeOfParallelism = 3 }, k =>
            {
                var (v, _, soft) = HeatChecks.Steak(.010); HeatChecks.OnPlate(soft); for (int n = 0; n < 20; n++) soft.Step(); var heat = new MeatHeat(v, soft); int middle = Middle(v); if (times[k] > 0) { HeatChecks.Fry(soft, heat, times[k]); HeatChecks.Turn(soft, middle); HeatChecks.Fry(soft, heat, times[k]); }
                var meal = new MeatMeal(v, soft, heat); meal.Begin(middle, eye, target); for (int n = 0; n < 200 && !meal.Due; n++) { meal.Step(); soft.Step(); } tastes[k] = (meal.Bite() ?? default, heat.Peak[middle]); heat.Advance(.1f); wet[k] = heat.Vents.Sum(x => x.Bleeding);
            });
            string list = string.Join(" | ", times.Select((t, k) => $"{t:F0} s a side: {tastes[k].Taste.Doneness}{(tastes[k].Taste.Burnt ? ", burnt" : "")}, core {tastes[k].Taste.Core:F0}, crust {tastes[k].Taste.Crust:F2}, black {tastes[k].Taste.Charred:F2}, juice {tastes[k].Taste.Juice:F2}, stars {tastes[k].Taste.Stars}")); var kinds = tastes.Select(t => t.Taste.Doneness).ToArray();
            Check("longer means more done", kinds.Zip(kinds.Skip(1)).All(p => p.First <= p.Second) && tastes.Zip(tastes.Skip(1)).All(p => p.First.Taste.Core < p.Second.Taste.Core && p.First.Taste.Crust <= p.Second.Taste.Crust + .02f) && kinds[0] == Doneness.Raw && kinds[^1] == Doneness.WellDone, list);
            Check("warm meat bleeds where it is bitten", wet[0] == 0 && wet[4] is > .25f and < 3, string.Join(", ", wet.Select(w => $"{w:F2} g")));
            Check("every doneness can be had, and too long burns", Enum.GetValues<Doneness>().All(kinds.Contains) && !tastes[4].Taste.Burnt && tastes[^1].Taste.Burnt && tastes[0].Taste.Stars == 0 && tastes[^1].Taste.Stars == 0 && tastes.Any(t => t.Taste.Stars == 3), string.Join(", ", tastes.Select(t => t.Taste.Title)));
        });
        if (report is not null) File.WriteAllText(report, text.ToString()); return all;
        static void Book(Action<string, bool, string> check)
        {
            string at = Path.Combine(Path.GetTempPath(), $"meat-book-{Environment.ProcessId}-{Guid.NewGuid():N}");
            try
            {
                var shot = new byte[860 * 574 * 4]; for (int i = 0; i < shot.Length; i++) shot[i] = i % 4 == 3 ? (byte)255 : (byte)(i * 7 % 251 / 8 + i / 9000); var photo = new Engine.Rendering.Texture2DAsset(860, 574, shot);
                MeatBook.Page P(int stars, string part, bool? thin = false, int seconds = 600, float burnt = 5, params string[] kinds) => new(new(2026, 12, 25, 20, 0, 0), stars, "ミディアムの" + part, [part], kinds.Length > 0 ? kinds : ["ミディアム"], 60, 120, burnt, seconds, thin, "ちょうどいい");
                var book = new MeatBook(at); var goals = new List<string>(); bool first = book.Pages.Count == 0 && !Directory.Exists(at), met = true;
                // An evening that does what was asked, every time; none may be asked for again once it is done.
                var nights = new[] { P(1, "シキンボ"), P(2, "シキンボ"), P(2, "シンタマ"), P(2, "シキンボ", true), P(3, "シキンボ"), P(1, "内モモ"), P(1, "外モモ"), P(2, "シキンボ", false, 600, 5, "レア", "ミディアム"), P(2, "ランプ"), P(2, "スネ"), P(3, "シキンボ", true, 600, 0), P(3, "シキンボ", true, 500, 0), P(3, "シキンボ", true, 400, 0) };
                foreach (var night in nights) { string goal = book.Goal.Text; goals.Add(goal); var page = book.Add(night, goals.Count == 1 ? photo : null); met &= goals.Count == 1 ? page is { Goal: "", Met: false } : page.Met && page.Goal == goal; }
                check("the book asks for one new thing after another", first && met && goals.Distinct().Count() == goals.Count && book.PartsEaten.Length == 6, string.Join(" > ", goals)); var missed = new MeatBook(Path.Combine(at, "missed")); missed.Add(P(2, "シキンボ"), null); string asked = missed.Goal.Text; check("a goal that was missed stays", !missed.Add(P(2, "シキンボ"), null).Met && missed.Goal.Text == asked, asked);
                var again = new MeatBook(at); var a = book.Photo(book.Pages[0])!; var b = again.Photo(again.Pages[0]); check("the book is the same when it is opened again", JsonSame(book.Pages, again.Pages) && b is not null && a.Rgba.SequenceEqual(b.Rgba) && a.Rgba.Distinct().Count() > 20 && again.Goal.Text == book.Goal.Text, $"{again.Pages.Count} pages, photograph {b?.Width} x {b?.Height}");
                { string older = Path.Combine(at, "older"); Directory.CreateDirectory(older); var rows = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(at, "book.json")))!.AsArray(); foreach (var row in rows) { row!.AsObject().Remove("Guest"); row.AsObject().Remove("Review"); } File.WriteAllText(Path.Combine(older, "book.json"), rows.ToJsonString()); var read = new MeatBook(older); check("a book from before the reviews opens", read.Pages.Count == book.Pages.Count && read.Pages.All(p => p is { Guest: "", Review: "" }), $"{read.Pages.Count} pages"); }
                File.WriteAllBytes(Path.Combine(at, again.Pages[0].Photo), File.ReadAllBytes(Path.Combine(at, again.Pages[0].Photo))[..900]); var torn = new MeatBook(at); bool gone = torn.Photo(torn.Pages[0]) is null; string index = Path.Combine(at, "book.json"); File.WriteAllText(index, "[{\"Stars\":"); var broken = new MeatBook(at); bool aside = Directory.GetFiles(at, "book-unreadable-*.json") is [var kept] && File.ReadAllText(kept) == "[{\"Stars\":"; broken.Add(P(2, "スネ"), photo);
                check("a torn photograph or list does no harm", gone && broken.Pages.Count == 1 && aside && new MeatBook(at).Pages.Count == 1, $"photograph left out {gone}, the old list set aside {aside}");
                string file = Path.Combine(at, "file"); File.WriteAllText(file, ""); var nowhere = new MeatBook(Path.Combine(file, "book")); nowhere.Add(P(2, "スネ"), photo); check("where nothing can be written the evening still counts", nowhere.Pages.Count == 1 && nowhere.Trouble.Length > 0 && nowhere.Photo(nowhere.Pages[0]) is not null, nowhere.Trouble);
            }
            finally { if (Directory.Exists(at)) Directory.Delete(at, true); }
            static bool JsonSame(object x, object y) => System.Text.Json.JsonSerializer.Serialize(x) == System.Text.Json.JsonSerializer.Serialize(y);
        }
        static int Middle(MeatVolume v) => v.Index(v.Nx / 2, v.Ny / 2, v.Nz / 2);
        static (int Open, double Volume) Surface(MeatSurface s) { int open = 0; double volume = 0; foreach (int piece in s.Patches.Keys.Select(k => k.Piece).Distinct()) { var m = MeatChecks.Measure(s, piece, _ => 0); open += m.Open; volume += m.Volume; } return (open, volume); }
    }
}
