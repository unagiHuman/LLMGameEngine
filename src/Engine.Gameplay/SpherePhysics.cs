using Engine.Core.Numerics.Prototypes;
using Engine.Core.Timing;
using System.Globalization;

namespace Engine.Gameplay;

/// <summary>One dynamic sphere, mass 1, static floor/AABBs, ordered discrete contacts. No CCD or general constraint solver.</summary>
public static class SpherePhysics
{
    public const string Contract = "gravity-gate-one-sphere-static-aabb-q32.32-v1";
    public const string Fixed50Contract = "gravity-gate-one-sphere-static-aabb-q32.32-fixed50-v2";
    public static int TicksPerSecond(string contract) => contract switch
    {
        Fixed50Contract => FixedStepLoop.DefaultTickHz,
        Contract => 64,
        _ => throw new GameException("SAVE_NUMERIC")
    };
    public static string ContractForRate(int tickHz) => tickHz switch
    {
        FixedStepLoop.DefaultTickHz => Fixed50Contract,
        64 => Contract,
        _ => throw new GameException("PHYSICS_FIXED_RATE")
    };
    public const long DtRaw = 67_108_864, GravityRaw = -34_359_738_368, DriveAccelerationRaw = 34_359_738_368,
        MaximumHorizontalRaw = 17_179_869_184, MaximumVerticalRaw = 68_719_476_736, MaximumPositionRaw = 4_398_046_511_104;
    private static Fix64 F(long raw) => Fix64.FromRaw(raw);
    public static void Validate(SphereBody body)
    {
        if (body.RadiusRaw <= 0 || body.RadiusRaw > 16 * Fix64.Scale) throw new GameException("PHYSICS_RADIUS");
        if (!PositionValid(body.Position) || Int128.Abs(body.Velocity.XRaw) > MaximumHorizontalRaw || Int128.Abs(body.Velocity.YRaw) > MaximumVerticalRaw || Int128.Abs(body.Velocity.ZRaw) > MaximumVerticalRaw) throw new GameException("PHYSICS_BOUNDS");
    }
    public static bool PositionValid(RawVector value) => Int128.Abs(value.XRaw) <= MaximumPositionRaw && Int128.Abs(value.YRaw) <= MaximumPositionRaw && Int128.Abs(value.ZRaw) <= MaximumPositionRaw;
    public static void Validate(StaticBox box)
    {
        if (box is null || !Guid.TryParseExact(box.Id, "D", out _) || !PositionValid(box.Center) || box.Half.XRaw <= 0 || box.Half.YRaw <= 0 || box.Half.ZRaw <= 0 || !PositionValid(box.Half)) throw new GameException("PHYSICS_BOX");
    }
    public static void ValidateRest(in SphereBody body,ReadOnlySpan<StaticBox> boxes)
    {
        Validate(body);if(body.Position.YRaw<body.RadiusRaw-2||body.Grounded&&(Int128.Abs((Int128)body.Position.YRaw-body.RadiusRaw)>2||body.Velocity.YRaw!=0))throw new GameException("PHYSICS_REST");
        if(body.LastContactId=="floor"&&Int128.Abs((Int128)body.Position.YRaw-body.RadiusRaw)>2)throw new GameException("PHYSICS_CONTACT_ID");
        bool known=body.LastContactId is null or "floor";
        // LastContactId describes the previous accepted Tick, so an existing disabled collider is still a known historic ID.
        // Penetration validation remains restricted to currently enabled colliders.
        foreach(var box in boxes){Validate(box);if(box.Id==body.LastContactId)known=true;if(!box.Enabled)continue;if((Int128)SqrtNearest(SquaredDistance(body.Position,Closest(body.Position,box)))<body.RadiusRaw-2)throw new GameException("PHYSICS_STATIC_CONFLICT");}
        if(!known)throw new GameException("PHYSICS_CONTACT_ID");
    }
    public static PhysicsStep Advance(in SphereBody body, ReadOnlySpan<StaticBox> boxes, long driveRaw)
        => AdvanceDuration(body, boxes, driveRaw, DtRaw);

    /// <summary>Advances one accepted fixed Tick; absolute integer boundaries avoid 50 Hz rounding drift.</summary>
    public static PhysicsStep Advance(in SphereBody body, ReadOnlySpan<StaticBox> boxes, long driveRaw,
        long tick, int fixedTicksPerSecond = FixedStepLoop.DefaultTickHz)
    {
        _ = ContractForRate(fixedTicksPerSecond);
        return AdvanceDuration(body, boxes, driveRaw,
            FixedStepTime.IntervalRaw(tick, fractionBits: 32, tickHz: fixedTicksPerSecond));
    }

    private static PhysicsStep AdvanceDuration(in SphereBody body, ReadOnlySpan<StaticBox> boxes, long driveRaw, long dtRaw)
    {
        Validate(body); if (driveRaw < -Fix64.Scale || driveRaw > Fix64.Scale) throw new GameException("PHYSICS_INPUT");
        string? previous = null;
        foreach (var box in boxes) { Validate(box); if (previous is not null && string.CompareOrdinal(previous, box.Id) >= 0) throw new GameException("PHYSICS_BOX_ORDER"); previous = box.Id; }
        try
        {
            var velocity = new RawVector(Math.Clamp(checked(body.Velocity.XRaw + (F(DriveAccelerationRaw) * F(driveRaw) * F(dtRaw)).Raw), -MaximumHorizontalRaw, MaximumHorizontalRaw),
                checked(body.Velocity.YRaw + (F(GravityRaw) * F(dtRaw)).Raw), body.Velocity.ZRaw);
            var position = new RawVector(checked(body.Position.XRaw + (F(velocity.XRaw) * F(dtRaw)).Raw), checked(body.Position.YRaw + (F(velocity.YRaw) * F(dtRaw)).Raw), checked(body.Position.ZRaw + (F(velocity.ZRaw) * F(dtRaw)).Raw));
            var candidate = body with { Position = position, Velocity = velocity, Grounded = false, LastContactId = null };
            var contacts = new List<ContactObservation>();
            if (position.YRaw <= body.RadiusRaw)
            {
                var corrected = position with { YRaw = body.RadiusRaw }; var stopped = velocity.YRaw < 0 ? velocity with { YRaw = 0 } : velocity;
                contacts.Add(new("floor", new(0, Fix64.Scale, 0), position, corrected, velocity, stopped, "0", "0", 1));
                candidate = candidate with { Position = corrected, Velocity = stopped, Grounded = stopped.YRaw == 0, LastContactId = "floor" };
            }
            foreach (var box in boxes) { if (!box.Enabled) continue; var contact = ResolveContact(candidate, box); candidate = contact.Body; contacts.AddRange(contact.Contacts); }
            Validate(candidate); if(candidate.Position.YRaw < candidate.RadiusRaw - 2) throw new GameException("PHYSICS_FLOOR_CONFLICT"); ValidateRest(candidate,boxes); return new(candidate, [..contacts]);
        }
        catch (OverflowException) { throw new GameException("PHYSICS_OVERFLOW"); }
    }
    public static UInt128 SquaredDistance(RawVector left, RawVector right)
    {
        var dx = (Int128)left.XRaw - right.XRaw; var dy = (Int128)left.YRaw - right.YRaw; var dz = (Int128)left.ZRaw - right.ZRaw;
        return checked((UInt128)(dx * dx) + (UInt128)(dy * dy) + (UInt128)(dz * dz));
    }
    /// <summary>Raw squared distances remain Q64.64 integers; exactly one nearest integer square root, per frozen P6 details.</summary>
    public static ulong SqrtNearest(UInt128 value)
    {
        UInt128 remainder = value, root = 0, bit = (UInt128)1 << 126;
        while (bit > remainder) bit >>= 2;
        while (bit != 0) { if (remainder >= root + bit) { remainder -= root + bit; root = (root >> 1) + bit; } else root >>= 1; bit >>= 2; }
        if (value - root * root > root) root++;
        return checked((ulong)root);
    }
    public static RawVector Closest(RawVector point, StaticBox box) => new(Math.Clamp(point.XRaw, checked(box.Center.XRaw - box.Half.XRaw), checked(box.Center.XRaw + box.Half.XRaw)), Math.Clamp(point.YRaw, checked(box.Center.YRaw - box.Half.YRaw), checked(box.Center.YRaw + box.Half.YRaw)), Math.Clamp(point.ZRaw, checked(box.Center.ZRaw - box.Half.ZRaw), checked(box.Center.ZRaw + box.Half.ZRaw)));
    public static PhysicsStep ResolveContact(in SphereBody body, StaticBox box)
    {
        Validate(body); Validate(box); if (!box.Enabled) return new(body, []);
        try
        {
            var closest = Closest(body.Position, box); UInt128 squared = SquaredDistance(body.Position, closest);
            UInt128 radiusSquared = (UInt128)body.RadiusRaw * (UInt128)body.RadiusRaw;
            if (squared > radiusSquared) return new(body, []);
            long distance = checked((long)SqrtNearest(squared)); RawVector normal, corrected;
            int corrections = 1;
            if (distance == 0)
            {
                long[] p = [body.Position.XRaw, body.Position.YRaw, body.Position.ZRaw], c = [box.Center.XRaw, box.Center.YRaw, box.Center.ZRaw], h = [box.Half.XRaw, box.Half.YRaw, box.Half.ZRaw];
                long best = long.MaxValue; int axis = 0, sign = -1;
                for (int a = 0; a < 3; a++) { long negative = checked(p[a] - (c[a] - h[a])), positive = checked(c[a] + h[a] - p[a]); if (negative < best) { best = negative; axis = a; sign = -1; } if (positive < best) { best = positive; axis = a; sign = 1; } }
                long[] n = [0, 0, 0]; n[axis] = sign * Fix64.Scale; p[axis] = checked(c[axis] + sign * checked(h[axis] + body.RadiusRaw));
                normal = new(n[0], n[1], n[2]); corrected = new(p[0], p[1], p[2]);
            }
            else
            {
                normal = Normal(body.Position, closest, distance); corrected = Radial(closest, normal, body.RadiusRaw);
                while ((Int128)SqrtNearest(SquaredDistance(corrected, Closest(corrected, box))) < (Int128)body.RadiusRaw - 2 && corrections < 4)
                {
                    closest = Closest(corrected, box); long d = checked((long)SqrtNearest(SquaredDistance(corrected, closest))); if (d <= 0) throw new GameException("PHYSICS_CONTACT_UNRESOLVED");
                    normal = Normal(corrected, closest, d); corrected = Radial(closest, normal, body.RadiusRaw); corrections++;
                }
                if ((Int128)SqrtNearest(SquaredDistance(corrected, Closest(corrected, box))) < (Int128)body.RadiusRaw - 2) throw new GameException("PHYSICS_CONTACT_UNRESOLVED");
            }
            long dot = (F(body.Velocity.XRaw) * F(normal.XRaw) + F(body.Velocity.YRaw) * F(normal.YRaw) + F(body.Velocity.ZRaw) * F(normal.ZRaw)).Raw;
            var velocity = dot < 0 ? new RawVector(checked(body.Velocity.XRaw - (F(dot) * F(normal.XRaw)).Raw), checked(body.Velocity.YRaw - (F(dot) * F(normal.YRaw)).Raw), checked(body.Velocity.ZRaw - (F(dot) * F(normal.ZRaw)).Raw)) : body.Velocity;
            var candidate = body with { Position = corrected, Velocity = velocity, LastContactId = box.Id }; Validate(candidate);
            return new(candidate, [new(box.Id, normal, body.Position, corrected, body.Velocity, velocity, squared.ToString(CultureInfo.InvariantCulture), distance.ToString(CultureInfo.InvariantCulture), corrections)]);
        }
        catch (OverflowException) { throw new GameException("PHYSICS_OVERFLOW"); }
    }
    private static RawVector Normal(RawVector p, RawVector c, long distance) => new((F(checked(p.XRaw - c.XRaw)) / F(distance)).Raw, (F(checked(p.YRaw - c.YRaw)) / F(distance)).Raw, (F(checked(p.ZRaw - c.ZRaw)) / F(distance)).Raw);
    private static RawVector Radial(RawVector c, RawVector n, long radius) => new(checked(c.XRaw + (F(n.XRaw) * F(radius)).Raw), checked(c.YRaw + (F(n.YRaw) * F(radius)).Raw), checked(c.ZRaw + (F(n.ZRaw) * F(radius)).Raw));
}
