using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    public const string MaterialContractId = PhysicsMaterial.ContractId + "|collider96-cas-affectedcache-wakeactual-preservejointwarm-v1";
    private bool _materialProfileEnabled;
    private ColliderMaterialBinding[] _materialBindings = [];
    public bool MaterialProfileEnabled => _materialProfileEnabled;
    public ColliderMaterialBinding[] MaterialBindings => (ColliderMaterialBinding[])_materialBindings.Clone();
    public PhysicsMaterial? MaterialFor(uint colliderId)
    {
        if (!KnownCollider(colliderId)) throw new RigidBodyException("MATERIAL_UNKNOWN_ID");
        foreach (var binding in _materialBindings) if (binding.ColliderId == colliderId) return binding.Material;
        return null;
    }
    public PhysicsMaterial ResolveContactMaterial(uint colliderA, uint colliderB)
    {
        var a = MaterialFor(colliderA); var b = MaterialFor(colliderB);
        var fallback = new PhysicsMaterial(_settings.FrictionRaw, _settings.FrictionRaw, _settings.RestitutionRaw);
        return a is null && b is null ? fallback : PhysicsMaterial.Combine(a ?? fallback, b ?? fallback);
    }
    private PhysicsMaterial ContactMaterial(RigidContact contact) => ResolveContactMaterial(contact.BodyA, contact.BodyB);
    private bool AuthoredContactMaterial(RigidContact contact)
    {
        foreach (var binding in _materialBindings)
            if (binding.ColliderId == contact.BodyA || binding.ColliderId == contact.BodyB) return true;
        return false;
    }
    private PhysicsMaterial[]? ContactMaterials(RigidContact[] contacts) => _materialProfileEnabled ? contacts.Select(ContactMaterial).ToArray() : null;
    private bool AnyContactFriction => _settings.FrictionRaw != 0 || _materialBindings.Any(b => b.Material.StaticFrictionRaw != 0);
    private bool NoContactRestitution => _settings.RestitutionRaw == 0 && _materialBindings.All(b => b.Material.RestitutionRaw == 0);
    private void SolveContactFriction(ref ContactBody a, ref ContactBody b, RigidContact contact, long normal,
        ref PhysicsVector3 tangent, bool deferAngularSpeed = false)
    {
        if (AuthoredContactMaterial(contact))
        {
            var material = ContactMaterial(contact);
            RigidFrictionSolver.SolveMaterial(ref a, ref b, contact, normal, material.StaticFrictionRaw,
                material.DynamicFrictionRaw, ref tangent, deferAngularSpeed);
        }
        else RigidFrictionSolver.Solve(ref a, ref b, contact, normal, _settings.FrictionRaw, ref tangent, deferAngularSpeed);
    }
    private void SolveContactFrictionPrepared(ref ContactBody a, ref ContactBody b, RigidContact contact,
        long normal, ref PhysicsVector3 tangent, bool deferAngularSpeed, ref RigidFrictionSolver.PreparedMetric prepared)
    {
        if (AuthoredContactMaterial(contact))
        {
            var material = ContactMaterial(contact);
            RigidFrictionSolver.SolveMaterial(ref a, ref b, contact, normal, material.StaticFrictionRaw,
                material.DynamicFrictionRaw, ref tangent, deferAngularSpeed, ref prepared);
        }
        else RigidFrictionSolver.Solve(ref a, ref b, contact, normal, _settings.FrictionRaw,
            ref tangent, deferAngularSpeed, ref prepared);
    }
    private FrictionImpactResult ResolveMaterialImpact(ContactBody a, ContactBody b, RigidContact contact)
    {
        if (!AuthoredContactMaterial(contact)) return RigidFrictionSolver.ResolveImpact(a, b, contact, _settings.RestitutionRaw, _settings.FrictionRaw, _angularClamps);
        var material = ContactMaterial(contact);
        return RigidFrictionSolver.ResolveMaterialImpact(a, b, contact, material, _angularClamps);
    }
    private ColliderMaterialBinding[] ValidateMaterialBindings(IEnumerable<ColliderMaterialBinding>? bindings)
    {
        var owned = (bindings ?? []).Take(ColliderCapacity + 1).OrderBy(b => b.ColliderId).ToArray();
        if (owned.Length > ColliderCapacity) throw new RigidBodyException("MATERIAL_COUNT");
        uint previous = 0;
        foreach (var binding in owned)
        {
            if (binding.ColliderId <= previous) throw new RigidBodyException("MATERIAL_DUPLICATE_ID");
            if (!KnownCollider(binding.ColliderId)) throw new RigidBodyException("MATERIAL_UNKNOWN_ID");
            binding.Material.Validate(); previous = binding.ColliderId;
        }
        return owned;
    }
    /// <summary>Owned compare-and-swap candidate at the same Tick. Unrelated contacts and Joint warm state remain exact.</summary>
    public RigidDynamicsWorld WithMaterialChanges(IEnumerable<ColliderMaterialChange> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var requested = changes.Take(ColliderCapacity + 1).OrderBy(c => c.ColliderId).ToArray();
        if (requested.Length > ColliderCapacity) throw new RigidBodyException("MATERIAL_CHANGE_COUNT");
        uint previous = 0; var changed = new HashSet<uint>();
        var bindings = _materialBindings.ToDictionary(b => b.ColliderId, b => b.Material);
        foreach (var change in requested)
        {
            if (change.ColliderId <= previous) throw new RigidBodyException("MATERIAL_CHANGE_DUPLICATE");
            previous = change.ColliderId; var actual = MaterialFor(change.ColliderId);
            change.Expected?.Validate(); change.Replacement?.Validate();
            if (actual != change.Expected) throw new RigidBodyException("MATERIAL_CHANGE_EXPECTED");
            if (actual == change.Replacement) continue;
            changed.Add(change.ColliderId);
            if (change.Replacement is { } value) bindings[change.ColliderId] = value; else bindings.Remove(change.ColliderId);
        }
        var candidate = new RigidDynamicsWorld(this);
        if (changed.Count == 0) return candidate;
        candidate._materialProfileEnabled = true;
        candidate._materialBindings = candidate.ValidateMaterialBindings(bindings.Select(b => new ColliderMaterialBinding(b.Key, b.Value)));
        candidate.ValidateStabilizationV19Profile();
        candidate._cache = candidate._cache.Where(p => !changed.Contains(p.BodyA) && !changed.Contains(p.BodyB)).ToArray();
        if (candidate._sleepSettings is not null)
        {
            var wake = new HashSet<uint>(changed);
            foreach (var contact in candidate.ContactsFor(candidate._bodies))
                if (changed.Contains(contact.BodyA) || changed.Contains(contact.BodyB)) { wake.Add(contact.BodyA); wake.Add(contact.BodyB); }
            foreach (var joint in candidate._joints)
                if (changed.Contains(joint.BodyA) || changed.Contains(joint.BodyB)) { wake.Add(joint.BodyA); wake.Add(joint.BodyB); }
            candidate.WakeComponents(candidate._bodies, candidate._sleepStates, wake);
        }
        candidate.ValidateState(candidate._bodies, candidate._cache, candidate._jointStates);
        candidate.ValidateActivity(candidate._bodies, candidate._sleepStates, candidate.Tick);
        candidate.ValidateTriggerState();
        var bytes = candidate.Save(); var loaded = Load(bytes);
        if (!loaded.Save().AsSpan().SequenceEqual(bytes)) throw new RigidBodyException("MATERIAL_SNAPSHOT_CANONICAL");
        return loaded;
    }
}
