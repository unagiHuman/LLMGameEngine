using System.Runtime.CompilerServices;
using Engine.Core.Jobs;

[assembly: InternalsVisibleTo("Engine.Physics.Session")]

namespace Engine.Simulation;

internal sealed record EcsOwnedStepResult(EcsWorld World, EcsStepResult Step);

public sealed partial class EcsWorld
{
    // The Session receives a new world only after the complete transaction succeeds.
    // No callback can obtain mutable authority over either Storage; context leases and
    // worker-local candidates use the same guards and drain as the public Step paths.
    internal EcsOwnedStepResult ForkStepWithAcceptedUpdates(EcsComponentUpdate[] updates,
        IEnumerable<EcsSystemInvocation>? invocations = null, JobScheduler? scheduler = null)
    {
        Outside(); ArgumentNullException.ThrowIfNull(updates); _executing = true;
        try
        {
            var world = new EcsWorld(this, detachStorage: true) { _executing = true };
            try
            {
                // This Storage is unpublished and independently owned. Invalidate its
                // inherited immutable byte receipt before the first possible write.
                world._snapshotStorage = null; world._acceptedSnapshot = null; world._acceptedSnapshotLength = 0;
                ValidateUpdates(updates);
                foreach (var update in updates) world.Change(world._state, update.Handle, update.Component, EcsCommandKind.Set);
                // Keep SetComponents' complete validation and size rejection before
                // invocation enumeration/callbacks, without encoding an intermediate save.
                world.ValidateStorage(world._state); world.ValidateSnapshotSize(world._state);
                EcsStepResult step;
                if (scheduler is null) step = world.StepGuarded(invocations, ownsCandidate: true);
                else
                {
                    // DescribeJobs is a guarded public inspection API. The private plan
                    // builder is safe here because all declarations are immutable.
                    var plan = world.BuildJobPlan();
                    step = world.StepJobsGuarded(scheduler, invocations, plan, ownsCandidate: true);
                }
                return new(world, step);
            }
            finally { world._executing = false; }
        }
        finally { _executing = false; }
    }

    internal ReadOnlySpan<byte> SaveAcceptedForOwner() { Outside(); return AcceptedSnapshot(); }

    internal int SnapshotLengthAcceptedForOwner()
    {
        Outside();
        if (!ReferenceEquals(_snapshotStorage, _state))
        {
            ValidateStorage(_state);
            AcceptStorage(_state, ValidateSnapshotSize(_state));
        }
        return _acceptedSnapshotLength;
    }

    private int ValidateSnapshotSize(Storage storage)
    {
        // Exact ECSWRL01 v1 / ECSWRL02 v2 length, including the optional profile
        // header, registry, slot flags, free list and SHA256.
        // Values and owner/reference relationships have already passed ValidateStorage.
        long size = 124L + (_scaleProfile is null ? 0 : ScaleSnapshotHeaderBytes)
            + _registryBytes.Length + 5L * storage.Generations.Count + 4L * storage.Free.Count;
        foreach (var identity in storage.Identities)
        {
            size += 44L + EcsValidation.Utf8.GetByteCount(identity.Value.Name);
            foreach (var set in storage.Components.Values)
                if (set.ContainsKey(identity.Key)) size += set.IsNumeric ? set.NumericEncodedSize : EncodedComponentSize(set[identity.Key]);
        }
        foreach (var command in storage.Pending)
        {
            size += 4;
            if (command.Kind == EcsCommandKind.Create)
            {
                var entity = command.Entity!;
                size += 44L + EcsValidation.Utf8.GetByteCount(entity.Name);
                foreach (var component in entity.ComponentSpan) size += EncodedComponentSize(component);
            }
            else
            {
                size += 8;
                if (command.Kind is EcsCommandKind.Add or EcsCommandKind.Set) size += EncodedComponentSize(command.Component!);
                else if (command.Kind == EcsCommandKind.Remove) size += 36;
            }
        }
        if (size > SnapshotByteCapacity) throw new EcsException("ECS_SNAPSHOT_SIZE");
        return checked((int)size);
    }
    private static long EncodedComponentSize(EcsComponent component)
    {
        long size = 40;
        foreach (var field in component.FieldSpan)
        {
            size += 40;
            size += field.Value.Kind switch
            {
                EcsValueKind.Int64 => 8,
                EcsValueKind.Boolean => 1,
                EcsValueKind.EntityReference => field.Value.Reference is null ? 1 : 37,
                EcsValueKind.String => 4 + EcsValidation.Utf8.GetByteCount(field.Value.Text!),
                _ => throw new EcsException("ECS_VALUE_KIND")
            };
        }
        return size;
    }
}
