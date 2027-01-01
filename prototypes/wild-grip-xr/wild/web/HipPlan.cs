using System.Numerics;

namespace MeatVolumePrototype;

// Only the topology branches. Cooking history is indexed by grain and remains
// live in MeatHeat. No second simulation clock, input replay or heap snapshot.
public sealed partial class MeatVolume
{
    internal MeatVolume ForkJoint()
    {
        var next = (MeatVolume)MemberwiseClone();
        next.Inside = (bool[])Inside.Clone();
        next.link = link.Fork();
        next.crossings = (Crossing[])crossings.Clone();
        next.DirtyBlocks = (bool[])DirtyBlocks.Clone();
        next.Severed = [];
        return next;
    }

    internal void AdoptJoint(MeatVolume next)
    {
        Inside = next.Inside; link = next.link; crossings = next.crossings;
        crossingCount = next.crossingCount; GrainCount = next.GrainCount;
        Bladed = next.Bladed; CutLinks = next.CutLinks;
        DirtyBlocks = next.DirtyBlocks; Severed = next.Severed;
    }
}

public sealed partial class MeatSurface
{
    internal MeatSurface ForkJoint(MeatVolume next)
    {
        var result = new MeatSurface(next) { Reach = Reach };
        foreach (var (key, patch) in patches) result.patches.Add(key, patch.Fork());
        foreach (var (key, ids) in blockPieces) result.blockPieces.Add(key, ids);
        result.Undrawn.UnionWith(Undrawn);
        return result;
    }
    internal void AdoptJoint(MeatSurface next)
    {
        patches = next.patches; blockPieces = next.blockPieces;
        Changed = next.Changed; Undrawn = next.Undrawn;
    }
}

public sealed partial class MeatSoft
{
    // Only the hanging, stationary, uncarved animal is eligible. Rewire writes
    // cells, corner links, bones and contacts even for a small incision.
    internal bool CanStageHip => !Holding && !Dropping && !UsedSaw && !plateCut &&
        !Opened && Nailed && !LegOff && served.Count == 0 && Pole?.Occupied != true &&
        !wholeCuts && volume.CutLinks == 0 && solid.Count == 0 && !LastSupport(MeatFlank.Near);

    // The automatic trip to the grate can move 8 cm in a single tick.
    // Transport every corner with the tongs, then restore the soft solver.
    private RigidLoad? grateTrip;
    internal void LiftForGrate(int piece)
    {
        if (piece < 0 || !Holding || Carrying || Solid(piece) || IsServed(piece) || piece == NailedPiece) return;
        var load = Take(piece, hand);
        Release();
        for (int i = 0; i < cellCount; i++)
            if (cells[i].Alive && cells[i].Piece == piece) cells[i].Asleep = true;
        Schedule();
        handTurn = Quaternion.Identity;
        carry = grateTrip = load;
    }

    private void EndGrateTrip(RigidLoad load)
    {
        carry = grateTrip = null;
        if (Wake(load.Piece)) Schedule();
        foreach (int i in load.Nodes) v[i] = default;
    }

    // Post-trim cells give an exact count and a tight scan interval for
    // each row of cells. Visit in volume order to preserve heat link IDs.
    internal int[] HipGrainsInOrder(int piece)
    {
        var rows = new (int Start, int End)[cy * cz];
        int count = 0;
        for (int i = 0; i < cellCount; i++)
        {
            ref readonly var cell = ref cells[i];
            if (!cell.Alive || cell.Piece != piece) continue;
            count += cell.Grains;
            ref var row = ref rows[cell.Lattice / cx];
            int start = cell.Lattice % cx * Side;
            if (row.End == 0 || start < row.Start) row.Start = start;
            row.End = Math.Max(row.End, Math.Min(volume.Nx, start + Side));
        }
        var result = new int[count];
        int next = 0;
        for (int z = 0; z < volume.Nz; z++)
        for (int y = 0; y < volume.Ny; y++)
        {
            var row = rows[z / Side * cy + y / Side];
            if (row.End == 0) continue;
            int offset = volume.Index(0, y, z);
            for (int i = offset + row.Start; i < offset + row.End; i++)
                if (volume.Inside[i] && PieceOf(i) == piece) result[next++] = i;
        }
        if (next != count) throw new InvalidOperationException("Hip grain count differs from trimmed cell count");
        return result;
    }

    internal MeatSoft ForkJoint(MeatVolume fork, MeatSurface skin)
    {
        var p = (MeatSoft)MemberwiseClone();
        p.volume = fork; p.surface = skin;
        p.grainCell = grainCell.Fork();
        // Regroup, JoinFace and crumb removal replace the lists they edit.
        // Preserve all untouched lists, including the empty lattice slots.
        p.copies = (List<int>[])copies.Clone();
        p.joins = (List<(int, int)>?[])joins.Clone();
        p.free = new(free.Reverse());
        p.cells = (Cell[])cells.Clone(); p.corners = (int[])corners.Clone();
        p.born = (int[])born.Clone(); p.forms = (Form[])forms.Clone();
        p.blockSamples = new(blockSamples); p.samples = [];
        p.batches = Array.ConvertAll(batches, _ => new List<(int,int)>());
        p.order = []; p.Bones = []; p.boneOf = []; p.legBone = new();
        p.solid = []; p.moved = []; p.cameFrom = [];
        p.calm = []; p.tired = []; p.props = new(props);
        p.slack = []; p.thick = [];
        p.held = []; p.ripping = []; p.parting = []; p.outOf = null; p.outward = [];
        return p;
    }

    internal void AdoptJoint(MeatSoft p)
    {
        grainCell = p.grainCell; copies = p.copies; joins = p.joins; free = p.free;
        cells = p.cells; cellCount = p.cellCount; CellCount = p.CellCount;
        corners = p.corners; born = p.born; forms = p.forms;
        blockSamples = p.blockSamples; samples = p.samples; sampleCount = p.sampleCount;
        x = p.x; v = p.v; before = p.before; w = p.w; tilt = p.tilt; nodeCount = p.nodeCount;
        still = p.still; metIn = -1; batches = p.batches; order = p.order; Bones = p.Bones; boneOf = p.boneOf;
        solid = p.solid; moved = p.moved; cameFrom = p.cameFrom;
        calm = p.calm; tired = p.tired; props = p.props; sinceLook = 0;
        slack = p.slack; thick = p.thick;
        UsedSaw = p.UsedSaw; wholeCuts = p.wholeCuts; nailed = p.nailed;
        Opened = p.Opened; Swept = p.Swept; Pieces = p.Pieces; Version = p.Version;
        trails = []; left = []; EndPull();
        held = p.held; fist = p.fist; led = p.led;
        strain = ease = idle = 0;
        hand = p.hand; handTurn = p.handTurn; carry = p.carry;
    }
}

internal sealed partial class MeatScene
{
    internal int ShankSlot(int side)
    {
        string leg = side > 0 ? "hunt-leg-0" : "hunt-leg-1";
        // HuntSlots substitutes a pooled ID before the presenter assigns
        // the numeric slot. Resolve both names against the last drawing.
        var id = huntSlots is null ? leg : huntSlots.BoundName(leg);
        return id == null ? 0 : Engine.Rendering.Vulkan.ForwardWindowPresenter.MeshSlot(id);
    }

    internal sealed record HipRecipe(HipPlan Plan, MeatSoft.Forecast Cut, MeatCutPath Route,
        Vector2[] Line, Vector3[] Points, (Vector3 On, Vector3 Way, bool Air)[] Steps);

    internal sealed record HipPlan(MeatScene Split, int Count, int Side, Func<bool> Valid,
        MeatHeat.HipGraph Graph);

    internal HipPlan? StageHip(MeatSoft.Forecast forecast, Func<bool> valid)
    {
        if (!Soft.CanStageHip || !Heat.CanStageHip ||
            forecast is not { Unsafe: false, Bow: false, Parts: [{ Leg: true } leg] } ||
            leg.Grain != Soft.Thigh) return null;
        var staged = (MeatScene)MemberwiseClone();
        staged.volume = volume.ForkJoint();
        staged.surface = surface.ForkJoint(staged.volume);
        staged.Soft = Soft.ForkJoint(staged.volume, staged.surface);
        staged.meshes = new(meshes);
        int count = staged.Soft.Apply(forecast, pull: leg.Own);
        if (count == 0 || !staged.Soft.LegOff || staged.Soft.PieceOf(leg.Grain) < 0 ||
            !staged.Soft.GrabMiddle(leg.Grain, true)) return null;
        staged.Soft.Loosened(350);
        staged.OpenHip();
        staged.Refresh();
        var graph = MeatHeat.HipGraph.Build(staged.volume, staged.Soft, leg.Grain);
        return graph.Grains.Length > 0 ? new(staged, count, MeatFlank.Near, valid, graph) : null;
    }

    internal void AdoptHip(HipPlan plan)
    {
        var p = plan.Split;
        volume.AdoptJoint(p.volume); surface.AdoptJoint(p.surface);
        Soft.AdoptJoint(p.Soft); Heat.AdoptHip(plan.Graph);
        meshes = p.meshes; hipOpen = true;
        version = looked = -1; drawnAt++;
    }
}

public sealed partial class MeatHeat
{
    internal sealed record HipGraph(int Version, int Piece, int[] Grains, byte[] Links, Face[] Faces, float[] Fill)
    {
        internal static HipGraph Build(MeatVolume volume, MeatSoft soft, int thigh)
        {
            int piece = soft.PieceOf(thigh);
            var grains = soft.HipGrainsInOrder(piece);
            var links = new byte[grains.Length];
            var open = new List<Face>(grains.Length / 4);
            var fill = new float[grains.Length];
            for (int k = 0; k < grains.Length; k++)
                links[k] = GrainShape(volume, grains[k], open, out fill[k]);
            return new(soft.Version, piece, grains, links, [..open], fill);
        }
    }

    private HipGraph? hip;
    internal bool IsPreparedHip(int piece) => hip?.Version == soft.Version && hip.Piece == piece;
    internal bool CanStageHip => active.Length == 0 && hot.Count == 0 && !Busy;
    internal int HipGrains => hip?.Version == soft.Version ? hip.Grains.Length : 0;
    internal int HipFaces => hip?.Version == soft.Version ? hip.Faces.Length : 0;
    internal void AdoptHip(HipGraph graph)
    {
        hip = graph;
        // No warm or cooking pieces at this revision. The first actual
        // grate contact will bind the cached samples to live thermal fields.
        seenVersion = soft.Version;
        shapeVersion = -1; heatGraph = 0; ActiveRevision++;
    }
}
