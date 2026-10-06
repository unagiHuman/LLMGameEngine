namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    // Persistent static UnitY support is an internal constraint response, not a
    // fresh external wake request for an already-awake quiet island. Sleeping
    // endpoints, dynamic/kinematic impacts, membership changes and driven Joint
    // islands continue through the original wake rules.
    private void WakeStabilizedSupportComponents(ContactBody[] bodies, BodySleepState[]? activity,
        HashSet<uint> affected, ShapeSweepHit[] impacts, bool preserveSupportQuiet,
        RigidContact[]? recoveredContacts = null)
    {
        if(!preserveSupportQuiet||activity is null)
        {WakeComponents(bodies,activity,affected);return;}
        var supportSeeds=new HashSet<uint>();var impactSeeds=new HashSet<uint>();
        foreach(var hit in impacts)
        {
            bool support=_planes.Any(p=>p.Id==hit.BodyB&&p.Normal==PhysicsVector3.UnitY)
                &&_indices.TryGetValue(hit.BodyA,out int index)&&!bodies[index].IsStatic;
            if(support)supportSeeds.Add(hit.BodyA);
            else{impactSeeds.Add(hit.BodyA);impactSeeds.Add(hit.BodyB);}
        }
        // Controller recovery can add a coupled band row which was not in the
        // original TOI hits. Those rows retain the original wake behavior too;
        // ordinary ContactsFor uses a smaller band and cannot stand in for them.
        if(recoveredContacts is not null)
            foreach(var contact in recoveredContacts)
                if(!_planes.Any(p=>p.Id==contact.BodyB&&p.Normal==PhysicsVector3.UnitY))
                {impactSeeds.Add(contact.BodyA);impactSeeds.Add(contact.BodyB);}
        var supportClosure=JointClosure(bodies,supportSeeds);
        var impactClosure=JointClosure(bodies,impactSeeds);
        var requested=affected.Where(id=>!supportClosure.Contains(id)||impactClosure.Contains(id)
            ||!_indices.TryGetValue(id,out int i)||activity[i].IsSleeping||activity[i].QuietTicks==0).ToArray();
        // Original WakeComponents still adds kinematic/motor wake requests and
        // handles mixed sleep/awake and exact island membership changes.
        WakeComponents(bodies,activity,requested);
    }
}
