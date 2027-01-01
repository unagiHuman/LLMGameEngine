using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

public sealed partial class MeatSoft
{
    // Piece numbers change when another cut is made. Only the grain is stable.
    private int leafAnchor = -1;
    private bool rigidBeforeLeaf;
    internal bool LeafFit(int piece, bool quarter, out Quaternion turn, out Vector3 offset, out Vector3 size)
    {
        turn = quarter ? Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2) : Quaternion.Identity;
        var (lo, hi) = BoundsOf(piece, turn, default);
        offset = (lo + hi) * .5f;
        offset.Y = lo.Y;
        size = hi - lo;
        return size.X <= .24f && size.Z <= .16f;
    }
    internal Vector3 LayOnLeaf(int grain, Vector3 bottom, bool quarter)
    {
        int piece = PieceOf(grain);
        if (!LeafFit(piece, quarter, out var turn, out var offset, out var size)) return default;
        PlaceCut(grain, piece, turn, bottom - offset);
        return size;
    }
    // Aim the heat at the edible volume. Projecting feet and antlers can hang
    // over the edge and must not shift the centre of the cut away from the fire.
    internal (Vector3 Low, Vector3 High) BedBounds(int piece, Quaternion turn, bool wild)
    {
        var box = BoundsOf(piece, turn, default, drawn: !wild);
        return box.High.X >= box.Low.X ? box : BoundsOf(piece, turn, default);
    }
    internal void LayOnBed(int grain, Vector3 bottom, int quarters, bool wild)
    {
        int piece = PieceOf(grain);
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, quarters * (MathF.PI / 2));
        var (lo, hi) = BedBounds(piece, turn, wild);
        var offset = ((lo + hi) * .5f) with { Y = lo.Y };
        PlaceCut(grain, piece, turn, bottom - offset);
    }
    private void PlaceCut(int grain, int piece, Quaternion turn, Vector3 translation)
    {
        if (leafAnchor < 0) rigidBeforeLeaf = Solid(piece);
        leafAnchor = grain;
        solid.Add(piece);
        Move(Take(piece, default), turn, translation);
        for (int n = 0; n < cellCount; n++)
            if (cells[n].Alive && cells[n].Piece == piece) cells[n].Asleep = true;
        Schedule();
    }
    internal void LiftFromLeaf()
    {
        if (leafAnchor < 0) return;
        int piece = PieceOf(leafAnchor);
        leafAnchor = -1;
        if (!rigidBeforeLeaf && piece >= 0) { solid.Remove(piece); if (Wake(piece)) Schedule(); }
    }
}

internal sealed partial class MeatEarthOven(MeatScene scene, MeatWildSite site)
{
    private enum Hand { None, Dig, Stone, Leaf, Fold, Cover, Clear, Open, Food }
    private enum Place { Bank, Coals, Pit }
    private readonly Place[] places = new Place[2];
    private readonly Vector2[] spot = new Vector2[2];
    private readonly float[] heat = new float[2];
    private Hand hand;
    private bool touchedMeat, fingerDrag;
    private int stone;
    private Vector2 from;
    private Vector3 held;
    private float progress, vapour, liquid;
    private bool wrapped, cleared, opened, ready;
    internal MeatWildSite Site => site;
    internal float Ground => scene.Fire!.Ground;
    internal Vector3 Pit => new(1.005f, Ground + .078f, -.17f);
    internal Vector3 Pile => new(1.015f, Ground + .046f, -.418f);
    internal Vector3 MeatBase => Pit with { Y = Ground + .059f };
    internal Vector3 Leaf => hand == Hand.Leaf ? held : Lined ? MeatBase : new(1, Ground + .012f, .085f);
    internal Vector3 Size { get; private set; }
    internal int Grain { get; private set; } = -1;
    internal int Piece => Grain < 0 ? -1 : scene.Soft.PieceOf(Grain);
    internal int StoneCount => site.SmallStones ? 2 : 1;
    internal int DragStone => hand == Hand.Stone ? stone : -1;
    internal bool Dragging => hand != Hand.None;
    internal int Revision { get; private set; }
    internal int[] PlateGrains { get; private set; } = [];
    private readonly Dictionary<int, float> drippings = [];
    internal float PlateJuice(int grain) => drippings.GetValueOrDefault(grain);
    internal bool Dug { get; private set; }
    internal bool Lined { get; private set; }
    internal bool Highlight { get; private set; }
    internal bool Covered { get; private set; }
    internal bool Opening { get; private set; }
    internal bool Wet { get; private set; }
    internal bool Hidden => wrapped && (!Opening || Reveal < .36f);
    internal bool OnLeaf => Grain >= 0 && !wrapped && !Opening;
    internal bool Vacant => Grain < 0 && Lined;
    internal bool Wrapped => wrapped && !Covered && !cleared && !Opening;
    internal bool Opened => opened;
    internal bool HasStone => places[0] == Place.Pit || places[1] == Place.Pit;
    internal float Dig => Dug ? 1 : hand == Hand.Dig ? progress : 0;
    internal float Fold => Opening ? 1 - Math.Clamp((Reveal - .12f) * 1.75f, 0, 1) :
        hand == Hand.Open ? 1 - progress * .09f : wrapped ? 1 : hand == Hand.Fold ? progress : 0;
    internal float Soil => hand == Hand.Clear ? 1 - progress : Covered ? 1 : hand == Hand.Cover ? progress : 0;
    internal float Reveal { get; private set; }
    internal float Steam => Opening ? vapour * MathF.Sin(MathF.PI * Reveal) : Covered ? vapour : 0;
    internal float Juice => liquid * Math.Clamp((Reveal - .48f) * 2.5f, 0, 1);
    internal float Heat(int i) => heat[i];
    internal Vector3 Coals(int i)
    {
        var c = scene.Fire!.Middle;
        return new(c.X + (site.SmallStones ? (i == 0 ? -.078f : .078f) : 0), Ground + .082f, c.Y + .068f);
    }
    internal Vector3 Stone(int i) => DragStone == i ? held : places[i] switch
    {
        Place.Coals => Coals(i),
        Place.Pit => new(spot[i].X, Ground + .055f - (site.SmallStones ? .027f : .04f), spot[i].Y),
        _ => new(.436f + i * .16f, Ground + (site.SmallStones ? .027f : .04f), -.66f)
    };
    private float Power(int i) => places[i] == Place.Pit && heat[i] > .2f ? heat[i] : 0;
    internal bool Ready => ready;
    private (int Piece, int Version, bool Fits, bool Quarter)? fit;
    internal void ForgetFit() => fit = null;
    internal (bool Fits, bool Quarter) Fit(int piece)
    {
        var soft = scene.Soft;
        if (fit is { } last && last.Piece == piece && last.Version == soft.Version) return (last.Fits, last.Quarter);
        bool turn = !soft.LeafFit(piece, false, out _, out _, out _);
        bool fits = !turn || soft.LeafFit(piece, true, out _, out _, out _);
        fit = (piece, soft.Version, fits, turn);
        return (fits, turn);
    }
    internal bool Hot => Math.Max(Power(0), Power(1)) > .2f;
    internal string Status => !Hot ? "石が冷めた" : ready ? "そろそろ" : "蒸している";
#if WEB
    internal string Hint => Caption(false);
#else
    internal string Hint => Highlight ? Covered ? "土を横に払う" : "光る土をなぞる" :
        Covered ? Status : cleared ? "葉の端を引いて開く" : Wrapped ? "土の山を包みへ引く" :
        OnLeaf ? opened ? "肉を押して取り出す" : "葉の端を反対側へ引く" :
        Lined ? "岩の肉を選んで葉で包む" :
        hand == Hand.Stone ? "火で焼く　穴に置く" :
        (places[0] == Place.Coals && heat[0] < .99f || places[1] == Place.Coals && heat[1] < .99f) ? "石を焼いている" :
        HasStone ? "葉を穴に敷く" : Dug ? "石を穴へ引く" : "石を火へ引く";
#endif
    internal void Arm() { Highlight = !Highlight; Revision++; }
    internal void Back()
    {
        if (Highlight) Highlight = false;
        else if (Vacant) Lined = false;
        else if (Wrapped) wrapped = false;
        Revision++;
    }
    internal void Rewrap()
    {
        wrapped = true; opened = false; Reveal = 0;
        Revision++;
    }
    internal bool Put(int grain, bool quarter)
    {
        scene.CookOn(true);
        var size = scene.Soft.LayOnLeaf(grain, MeatBase, quarter);
        if (size == default) { ForgetFit(); return false; }
        Size = size;
        Grain = grain; fit = null; Revision++;
        return true;
    }
    internal void Remove(bool plate)
    {
        scene.CookOn(true);
        if (plate && opened)
        {
            foreach (int g in PlateGrains)
                if (!scene.Soft.IsServed(scene.Soft.PieceOf(g))) drippings.Remove(g);
            drippings[Grain] = Juice;
            PlateGrains = [.. drippings.Keys];
        }
        scene.Soft.LiftFromLeaf();
        Grain = -1; Size = default; opened = Wet = false;
        liquid = vapour = Reveal = 0; Revision++;
    }
    internal void Step(float dt, MeatChat chat, int tick, MeatSound? sound)
    {
        for (int i = 0; i < StoneCount; i++)
        {
            float old = heat[i];
            heat[i] = places[i] == Place.Coals ? Math.Min(1, old + dt / 6) : MeatSteamHeat.Cool(old, dt, site.SmallStones);
            if ((int)(old * 32) != (int)(heat[i] * 32)) Revision++;
        }
        if (Opening)
        {
            Reveal = Math.Min(1, Reveal + dt / 1.5f);
            if (Reveal >= 1) { Opening = wrapped = cleared = false; opened = true; }
            Revision++;
        }
        if (!Covered)
        {
            if (cleared && !Opening) vapour = Math.Max(0, vapour - dt / 20);
            return;
        }
        scene.Heat.Steam = new MeatSteamHeat(Grain, MeatBase, site.LongLeaf, site.SmallStones,
            spot[0], Power(0), spot[1], Power(1));
        ready = MeatGauge.Read(scene.Heat.SteamCore).Ready;
        if (Hot && !Wet) { Wet = true; chat.Earth(MeatChat.About.Steam, tick, sound); Revision++; }
        vapour = Math.Min(vapour + dt * .7f, Math.Clamp((Math.Max(Power(0), Power(1)) - .2f) * 2, 0, 1));
    }

    // Nothing below commits on Move. The preview is derived from hand and progress,
    // so cancellation cannot rewind the other dishes or the stones' thermal clock.
    private static readonly Vector2 Canvas = new(1920, 1080);
    private Vector3 At(Vector2 p, float y)
    {
        var ray = scene.Ray(p);
        return ray.Origin + ray.Direction * ((y - ray.Origin.Y) / Math.Min(-.001f, ray.Direction.Y));
    }
    private static bool Near(Vector3 p, Vector3 centre, float x, float z) =>
        MathF.Abs(p.X - centre.X) <= x && MathF.Abs(p.Z - centre.Z) <= z;
    internal bool Begin(Vector2 p, Func<Vector3, Vector2> screen, bool food, bool finger, Func<Vector2, bool>? occupied = null)
    {
        if (Dragging || Opening) return false;
        float Distance(Vector3 v) => ((p - screen(v)) * Canvas).Length();
        bool Touch(Vector3 v) => Distance(v) <= (finger ? 62 : 43);
        // Only the extra finger margin yields to nearby meat and other work surfaces.
        // The original direct hit stays available even on top of the coals.
        bool Margin(Vector3 v) => finger && Distance(v) <= 84 && occupied?.Invoke(p) != true;
        bool pit = Near(At(p, Pit.Y), Pit, .142f, .106f) || Touch(Pit) ||
            ((Highlight || Lined) && Margin(Pit));
        if (food && OnLeaf) hand = opened ? Hand.Food : Hand.Fold;
        else if (pit && Highlight) hand = Covered ? Hand.Clear : Hand.Dig;
        else if (Wrapped && (Touch(Pile) || Near(At(p, Pile.Y), Pile, .11f, .071f))) hand = Hand.Cover;
        else if (Lined && !Covered && !Wrapped && Grain >= 0 &&
            (pit || Near(At(p, MeatBase.Y), Pit, .145f, .116f)))
            hand = cleared ? Hand.Open : opened ? Hand.None : Hand.Fold;
        else if (!Lined)
        {
            stone = StoneCount == 2 && Distance(Stone(1)) < Distance(Stone(0)) ? 1 : 0;
            var v = Stone(stone);
            if (Touch(v) || Near(At(p, v.Y), v, .046f, .046f) || Margin(v)) { held = v; hand = Hand.Stone; }
            else if (Dug && HasStone && (Touch(Leaf) || Near(At(p, Leaf.Y), Leaf, .115f, .085f)))
            { held = Leaf; hand = Hand.Leaf; }
        }
        if (hand == Hand.None) return false;
        touchedMeat = food; fingerDrag = finger;
        from = p; progress = 0; Revision++;
        return true;
    }
    private void Drop(Vector2 point, Func<Vector3,Vector2> screen, MeatSound? sound)
    {
        var at = At(point, Pit.Y);
        var coal = Coals(stone);
        if (((point - screen(coal)) * Canvas).Length() < 104 || Near(At(point, coal.Y), coal, .18f, .16f))
            places[stone] = Place.Coals;
        else if (Dug && (Near(at, Pit, .16f, .125f) || fingerDrag && ((point - screen(Pit)) * Canvas).Length() < 92))
        {
            float x = Math.Clamp(at.X - Pit.X, -.08f, .08f), z = Math.Clamp(at.Z - Pit.Z, -.04f, .04f);
            var centre = new Vector2(Pit.X + x, Pit.Z + z);
            if (places[1 - stone] == Place.Pit && Vector2.Distance(centre, spot[1 - stone]) < .055f)
                centre.X = spot[1 - stone].X + (spot[1 - stone].X < Pit.X ? .057f : -.057f);
            spot[stone] = centre; places[stone] = Place.Pit;
        }
        else return;
        sound?.OnStone();
    }
    internal bool Stroke(Vector2 p, bool done, bool accept, Func<Vector3, Vector2> screen,
        MeatChat chat, int tick, MeatSound? sound)
    {
        var d = (p - from) * Canvas;
        if (hand is Hand.Stone or Hand.Leaf) held = At(p, Pit.Y + .065f);
        progress = Math.Clamp(hand == Hand.Cover ? 1 - ((p - screen(Pit)) * Canvas).Length() /
            Math.Max(1, ((from - screen(Pit)) * Canvas).Length()) : (hand == Hand.Clear ? MathF.Abs(d.X) : d.Length()) / 110, 0, 1);
        if (hand == Hand.Fold)
        {
            // Pull towards the opposite lip, in any camera orientation.
            var inward = (screen(MeatBase) - from) * Canvas;
            progress = Math.Clamp(Vector2.Dot(d, inward) / (Math.Max(22, inward.Length()) * 110), 0, 1);
        }
        Revision++;
        if (!done) return false;
        var action = hand; hand = Hand.None;
        if (!accept || p.X is < 0 or > 1 || p.Y is < 0 or > 1) return false;
        if (action == Hand.Stone && d.Length() > 14) Drop(p, screen, sound);
        else if (action == Hand.Leaf && Near(At(p, Pit.Y), Pit, .17f, .13f)) { Lined = true; sound?.PickGreens(); }
        else if (touchedMeat && d.Length() < 18 && OnLeaf) return true;
        else if (progress >= .56f)
        {
            switch (action)
            {
                case Hand.Dig:
                    Highlight = false; Dug = true; chat.Earth(MeatChat.About.Dig, tick, sound); break;
                case Hand.Fold:
                    Rewrap(); chat.Earth(MeatChat.About.Wrap, tick, sound); break;
                case Hand.Cover:
                    Covered = true; ready = false; sound?.OnStone(); break;
                case Hand.Clear:
                    scene.CookOn(true);
                    liquid = Wet ? Math.Clamp(scene.Heat.SteamJuice * .6f, .15f, 1) : 0;
                    scene.Heat.Steam = null;
                    Highlight = Covered = false; cleared = true; sound?.PickGreens(); break;
                case Hand.Open:
                    Opening = true; Reveal = 0; chat.Earth(MeatChat.About.Open, tick, sound); break;
            }
        }
        return false;
    }
}

internal sealed partial class MeatWords
{
    private (string Text, int X, int Y, int Font, UiLayer Layer)? ovenCard;
    internal UiLayer EarthCard(string text, Vector2 at)
    {
        int font = CardFont;
        int width = (int)Row(null, text, font, 0, 0, Pale) + 38;
        int x = Math.Clamp((int)(at.X * Width) - width / 2, 12, Width - width - 12);
        int y = Math.Clamp((int)(at.Y * Height) - font - 28, 160, 910);
        if (ovenCard is { } last && last.Text == text && last.X == x && last.Y == y && last.Font == font)
            return last.Layer;
        var c = new UiCanvas(Width, Height);
        c.AddPanel(new(x, y, width, font + 24), new(.014f, .009f, .005f, .81f));
        c.AddPanel(new(x, y, 5, font + 24), new(Gold, 1));
        Row(c, text, font, x + 21, y + 2, Pale);
        var layer = c.Build();
        ovenCard = (text, x, y, font, layer);
        return layer;
    }
}
