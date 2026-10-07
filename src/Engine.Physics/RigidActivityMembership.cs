namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    private static Dictionary<uint, int> ActivityMemberCounts(BodySleepState[] state)
    {
        var counts = new Dictionary<uint, int>();
        foreach (var member in state)
            counts[member.IslandId] = counts.GetValueOrDefault(member.IslandId) + 1;
        return counts;
    }

    private static void StoreActivityMember(BodySleepState[] state, int index, BodySleepState next,
        Dictionary<uint, int> counts)
    {
        uint previous = state[index].IslandId;
        if (previous != next.IslandId)
        {
            // Keep the same sequential membership observation when an old island splits/merges.
            counts[previous]--;
            counts[next.IslandId] = counts.GetValueOrDefault(next.IslandId) + 1;
        }
        state[index] = next;
    }
}
