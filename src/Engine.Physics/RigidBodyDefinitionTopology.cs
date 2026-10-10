using System;
using System.Collections.Generic;
using System.Linq;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

/// <summary>
/// Authored primitive definition in canonical raw units. Sphere dimensions are
/// (radius,0,0), Box dimensions are half extents, and Capsule dimensions are
/// (radius,half segment,0). A zero-half-segment Capsule retains its declared Kind.
/// MassRaw follows the existing bounded physics mass contract.
/// </summary>
public readonly record struct RigidPrimitiveDefinition(RigidGeometryKind Kind,
    PhysicsVector3 Dimensions, long MassRaw);

/// <summary>
/// A value compare-and-swap for one existing Body ID. Expected compares declared
/// kind, raw dimensions, and raw mass; it does not compare moving pose or v/L.
/// This numeric API has no Body lifetime or revision allocator. A Session must
/// additionally validate its UUID and complete ECS handle at queue and apply.
/// </summary>
public readonly record struct BodyDefinitionChange(uint Id,
    RigidPrimitiveDefinition Expected, RigidPrimitiveDefinition Replacement);

/// <summary>
/// An independently owned complete candidate and owned structural Trigger
/// Enter/Exit observations at the unchanged current Tick. Unchanged pairs do
/// not emit Stay; Tick zero retains the existing empty-pair/event convention.
/// </summary>
public readonly record struct BodyDefinitionChangeResult(RigidDynamicsWorld World,
    TriggerEvent[] TriggerEvents);

public sealed partial class RigidDynamicsWorld
{
    public const string BodyDefinitionContractId =
        "physics-bodydefinition-cas64-primitive3-pose-v-momentum-flags-affectedwarm-wakeactual-currenttrigger-atomic-v1";

    /// <summary>
    /// Builds an owned candidate without advancing Tick or mutating this world.
    /// Edits declared Sphere, Box, or Capsule kind, dimensions, and/or mass while
    /// retaining the Body ID, raw COM pose, linear velocity, angular momentum,
    /// static/kinematic modes, CCD IDs, filters, and pending kinematic targets.
    /// </summary>
    /// <remarks>
    /// Expected is checked even for an identical replacement. Duplicate IDs are
    /// rejected rather than forming an implicit sequential edit in one batch.
    /// The new inertia tensor is derived from replacement geometry and mass;
    /// angular momentum is retained, so angular velocity may change. The normal
    /// angular-speed bound is revalidated. Linear velocity is retained, so this
    /// authoring transaction does not claim conservation of linear momentum or
    /// energy when mass changes, and it performs no compensating impulse.
    ///
    /// Only bodies whose declared kind/dimensions/mass actually change lose
    /// touching contact cache and endpoint Joint warm state. Joint definitions,
    /// unrelated warm state, all body raw dynamics, and mode/filter/target data
    /// remain intact. Actual changes rebuild islands and wake all dynamic bodies
    /// with quiet count zero. An empty batch or all-value-no-op batch returns a
    /// Load(Save()) clone with all bytes, including Sleep, warm and pending,
    /// preserved. A legacy null-Geometry primitive is not converted on a no-op;
    /// an actual definition edit explicitly creates owned primitive geometry.
    ///
    /// ContactManifoldCcdProfile is retained. The existing complete numeric
    /// snapshot already owns body definitions and geometry; this API adds no
    /// numeric snapshot layout. The separate Session v14 profile/codec must own
    /// queued edits and lifetime validation. All construction, state, Trigger,
    /// activity, and canonical Save/Load checks finish before publication. A
    /// failure, including failed input enumeration, leaves this world untouched.
    /// This API does not guarantee the subsequent Step succeeds for arbitrary
    /// overlap, mass ratio, CCD, or Joint configurations.
    /// </remarks>
    /// <exception cref="RigidBodyException">
    /// BODY_DEFINITION_BATCH_COUNT: more than BodyCapacity requested edits (64 by default, 256 in Test256);
    /// BODY_DEFINITION_ID: zero Body ID;
    /// BODY_DEFINITION_DUPLICATE: repeated Body ID in the batch;
    /// BODY_DEFINITION_UNKNOWN: ID is not an existing Body (Plane/Mesh excluded);
    /// BODY_DEFINITION_COMPOUND: current Body has Compound geometry;
    /// BODY_DEFINITION_KIND: Expected or Replacement is not a supported primitive;
    /// BODY_DEFINITION_EXPECTED: current declared raw definition differs from CAS;
    /// BODY_DEFINITION_BODY_CANONICAL: construction would alter authored raw state;
    /// BODY_DEFINITION_SNAPSHOT_CANONICAL: complete candidate does not round-trip.
    /// Existing SHAPE_DIMENSIONS / SHAPE_BODY_DEFINITION / RIGID_ANGULAR_SPEED
    /// and existing body, Joint, CCD, filter, activity and target diagnostics are
    /// propagated. Null input is an ArgumentNullException.
    /// </exception>
    public BodyDefinitionChangeResult WithBodyDefinitionChanges(IEnumerable<BodyDefinitionChange> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var requested = changes.Take(BodyCapacity + 1).ToArray();
        if (requested.Length > BodyCapacity)
            throw new RigidBodyException("BODY_DEFINITION_BATCH_COUNT");

        var requestedIds = new HashSet<uint>();
        var changedIds = new HashSet<uint>();
        var bodies = (ContactBody[])_bodies.Clone();
        foreach (var change in requested)
        {
            if (change.Id == 0) throw new RigidBodyException("BODY_DEFINITION_ID");
            if (!requestedIds.Add(change.Id)) throw new RigidBodyException("BODY_DEFINITION_DUPLICATE");
            if (!_indices.TryGetValue(change.Id, out int index))
                throw new RigidBodyException("BODY_DEFINITION_UNKNOWN");
            var body = _bodies[index];
            if (body.Geometry?.ShapeKind == RigidGeometryKind.Compound
                || body.State.Definition.Shape == RigidShape.Compound)
                throw new RigidBodyException("BODY_DEFINITION_COMPOUND");
            if (!DefinitionPrimitive(change.Expected.Kind) || !DefinitionPrimitive(change.Replacement.Kind))
                throw new RigidBodyException("BODY_DEFINITION_KIND");
            var current = DefinitionOf(body);
            if (current != change.Expected) throw new RigidBodyException("BODY_DEFINITION_EXPECTED");
            if (current == change.Replacement) continue;

            var geometry = new RigidGeometry(change.Replacement.Kind, change.Replacement.Dimensions);
            var definition = new RigidBodyDefinition(change.Id, (RigidShape)geometry.ShapeKind,
                change.Replacement.MassRaw, geometry.Dimensions);
            // Preserve the original record, including the internal kinematic
            // mode, and replace only the authored definition/owned geometry.
            var replacement = body with { State = body.State with { Definition = definition }, Geometry = geometry };
            RigidContactSolver.Validate(replacement);
            bodies[index] = replacement;
            changedIds.Add(change.Id);
        }

        if (changedIds.Count == 0) return new(Load(Save()), []);

        var candidate = new RigidDynamicsWorld(bodies, _planes, _settings, _joints, _continuousBodies,
            _sleepSettings, _meshes, _collision, _kinematicBodies, ContactManifoldCcdProfile,
            _materialProfileEnabled ? _materialBindings : null, _jointTypesProfileEnabled, _scaleProfile);
        PreserveDiscreteJointPosition64(candidate);
        PreserveConvergedBoxPosition16(candidate);
        candidate._stabilizationV19Enabled = _stabilizationV19Enabled;
        candidate.ValidateStabilizationV19Profile();
        if (!candidate._bodies.SequenceEqual(bodies))
            throw new RigidBodyException("BODY_DEFINITION_BODY_CANONICAL");
        candidate.Tick = Tick;
        candidate._cache = _cache.Where(p => !changedIds.Contains(p.BodyA) && !changedIds.Contains(p.BodyB)).ToArray();
        candidate._jointStates = _joints.Select((joint, index) =>
            changedIds.Contains(joint.BodyA) || changedIds.Contains(joint.BodyB)
                ? new JointState(joint.Id, default, default, 0, 0)
                : _jointStates[index]).ToArray();
        candidate.SetKinematicTargets(_pendingKinematicTargets);
        // The constructor derives candidate islands from replacement geometry
        // and marks every dynamic body awake, retaining its raw velocity and L.
        candidate._triggerPairs = Tick == 0 ? [] : candidate.FindTriggerPairs(candidate._bodies);
        var priorPairs = _triggerPairs.ToHashSet();
        var currentPairs = candidate._triggerPairs.ToHashSet();
        var events = candidate._triggerPairs.Where(p => !priorPairs.Contains(p))
            .Select(p => new TriggerEvent(Tick, p, TriggerEventKind.Enter))
            .Concat(_triggerPairs.Where(p => !currentPairs.Contains(p))
                .Select(p => new TriggerEvent(Tick, p, TriggerEventKind.Exit)))
            .OrderBy(e => e.Pair.ColliderA).ThenBy(e => e.Pair.ColliderB).ThenBy(e => e.Kind).ToArray();
        candidate.ValidateState(candidate._bodies, candidate._cache, candidate._jointStates);
        candidate.ValidateActivity(candidate._bodies, candidate._sleepStates, candidate.Tick);
        candidate.ValidateTriggerState();
        var bytes = candidate.Save();
        var loaded = Load(bytes);
        if (!loaded.Save().AsSpan().SequenceEqual(bytes))
            throw new RigidBodyException("BODY_DEFINITION_SNAPSHOT_CANONICAL");
        return new(loaded, events);
    }

    private static bool DefinitionPrimitive(RigidGeometryKind kind)
        => kind is RigidGeometryKind.Sphere or RigidGeometryKind.Box or RigidGeometryKind.Capsule;

    private static RigidPrimitiveDefinition DefinitionOf(ContactBody body)
        => new(body.Geometry?.ShapeKind ?? (RigidGeometryKind)body.State.Definition.Shape,
            body.State.Definition.Dimensions, body.State.Definition.MassRaw);
}

