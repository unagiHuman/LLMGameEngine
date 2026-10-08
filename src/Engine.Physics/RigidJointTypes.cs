namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    public const string JointTypesContractId = JointDefinitionCodec.ContractId + "|axislocal12-log-leftjacobian-piguard1024-hardnullspace32-softonce-cas-sameendpoints-coldchanged-wakeactual-v1";
    private bool _jointTypesProfileEnabled;
    public bool JointTypesProfileEnabled => _jointTypesProfileEnabled;
    public RigidDynamicsWorld WithJointTypes()
    {
        var candidate=new RigidDynamicsWorld(this){_jointTypesProfileEnabled=true};
        return Load(candidate.Save());
    }
    /// <summary>Same-Tick compare-and-swap. Only changed Joint warm rows become cold; unchanged connectivity preserves contact cache.</summary>
    public RigidDynamicsWorld WithJointDefinitionChanges(IEnumerable<JointDefinitionChange> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);if(!_jointTypesProfileEnabled)throw new RigidBodyException("JOINT_TYPES_PROFILE_REQUIRED");
        var edits=changes.Take(MaximumJoints+1).OrderBy(x=>x.Id).ToArray();if(edits.Length>MaximumJoints)throw new RigidBodyException("JOINT_DEFINITION_CHANGE_COUNT");
        var candidate=new RigidDynamicsWorld(this);uint previous=0;var wake=new HashSet<uint>();
        foreach(var edit in edits)
        {
            if(edit.Id<=previous)throw new RigidBodyException("JOINT_DEFINITION_CHANGE_DUPLICATE");previous=edit.Id;
            int index=Array.FindIndex(candidate._joints,x=>x.Id==edit.Id);if(index<0)throw new RigidBodyException("JOINT_DEFINITION_CHANGE_UNKNOWN");
            JointDefinitionCodec.Validate(edit.Expected);JointDefinitionCodec.Validate(edit.Replacement);
            if(edit.Expected.Id!=edit.Id||edit.Replacement.Id!=edit.Id||candidate._joints[index]!=edit.Expected)throw new RigidBodyException("JOINT_DEFINITION_CHANGE_EXPECTED");
            if(edit.Expected.BodyA!=edit.Replacement.BodyA||edit.Expected.BodyB!=edit.Replacement.BodyB)throw new RigidBodyException("JOINT_DEFINITION_CHANGE_ENDPOINTS");
            RigidJointSolver.Validate(edit.Replacement,candidate.Read(candidate._bodies,edit.Replacement.BodyA),candidate.Read(candidate._bodies,edit.Replacement.BodyB));
            if(edit.Expected==edit.Replacement)continue;
            candidate._joints[index]=edit.Replacement;candidate._jointStates[index]=new(edit.Id,default,default,0,0);wake.Add(edit.Replacement.BodyA);wake.Add(edit.Replacement.BodyB);
        }
        if(wake.Count==0)return candidate;
        if(candidate._sleepSettings is not null)candidate.WakeComponents(candidate._bodies,candidate._sleepStates,wake);
        candidate.ValidateState(candidate._bodies,candidate._cache,candidate._jointStates);candidate.ValidateActivity(candidate._bodies,candidate._sleepStates,candidate.Tick);candidate.ValidateTriggerState();
        var bytes=candidate.Save();var loaded=Load(bytes);if(!loaded.Save().AsSpan().SequenceEqual(bytes))throw new RigidBodyException("JOINT_TYPES_SNAPSHOT_CANONICAL");return loaded;
    }
}
