using System.Numerics;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;

namespace Engine.Gameplay.Scene;

/// <summary>A bounded XY scene over the existing v15 controller/rigid session: one upright character and up to 63 static or translating kinematic colliders. No dynamic rigid bodies.</summary>
public sealed partial class Physics2DScene
{
    private readonly int thread=Environment.CurrentManagedThreadId;
    private MutableControllerSession session;
    private RigidDynamicsWorld view=null!;
    private Dictionary<uint,Physics2DBody> bodies=[];
    private Guid owner=Guid.NewGuid();
    public long Tick {get{Outside();return session.Tick;}}
    public CharacterController2DSettings Settings {get{Outside();return CharacterController2DSettings.Read(session.Settings);}}
    public Physics2DHandle Character {get{Outside();return bodies[session.Settings.BodyId].Handle;}}
    public CharacterInput2D? PendingInput {get{Outside();return session.PendingInput is{} p?new(p.Translation.XRaw,p.Jump):null;}}
    public IReadOnlyList<Physics2DBody> Bodies {get{Outside();return Array.AsReadOnly(bodies.OrderBy(p=>p.Key).Select(p=>p.Value).ToArray());}}
    public CharacterState2D State {get{Outside();return StateOf(session.State);}}
    private Physics2DScene(MutableControllerSession session){this.session=session;Refresh();}
    public static Physics2DScene Create(IEnumerable<Physics2DCollider> colliders,CharacterController2DSettings? settings=null,ulong seed=1)
    {
        ArgumentNullException.ThrowIfNull(colliders);var values=colliders.Take(65).ToArray();
        if(values.Length is 0 or >64||values.Any(c=>c is null))throw new GameException("PHYSICS2D_CAPACITY");
        if(values.Any(c=>!c.Entity.IsValid)||values.Select(c=>c.Entity).Distinct().Count()!=values.Length)throw new GameException("PHYSICS2D_ENTITY");
        if(values.Count(c=>c.Mode==Physics2DBodyMode.Character)!=1)throw new GameException("PHYSICS2D_CHARACTER_COUNT");
        var native=new List<ContactBody>();var bindings=new List<PhysicsEntityBinding>();var filters=new List<ColliderCollisionFilter>();var kinematic=new List<uint>();uint actor=0;
        for(int i=0;i<values.Length;i++)
        {
            var c=values[i];ArgumentNullException.ThrowIfNull(c.Shape);if(!Enum.IsDefined(c.Mode))throw new GameException("PHYSICS2D_MODE");
            uint id=(uint)i+1;var q=c.Rotation.Lift();
            if(c.Mode==Physics2DBodyMode.Character)
            {if(c.Shape.Kind!=Physics2DShapeKind.Capsule||q!=PhysicsQuaternion.Identity||c.IsTrigger)throw new GameException("PHYSICS2D_CHARACTER");actor=id;}
            native.Add(new(new(new(id,(RigidShape)c.Shape.Geometry.ShapeKind,Fix64.Scale,c.Shape.Geometry.Dimensions),c.Position.Lift(),default,q,default),true,c.Shape.Geometry));
            bindings.Add(new(c.Entity,id));filters.Add(new(id,c.Layer,c.Mask,c.IsTrigger));if(c.Mode!=Physics2DBodyMode.Static)kinematic.Add(id);
        }
        var world=new RigidDynamicsWorld(native,collision:new(filters),kinematicBodies:kinematic);
        return new(new(world,bindings,values[(int)actor-1].Entity,(settings??new()).Native(actor),seed:seed));
    }
    private void Outside(){if(thread!=Environment.CurrentManagedThreadId)throw new GameException("PHYSICS2D_THREAD");}
    public Physics2DHandle Resolve(EntityId entity)
    {Outside();foreach(var value in bodies.Values)if(value.Handle.Entity==entity)return value.Handle;throw new GameException("PHYSICS2D_ENTITY");}
    public bool IsAlive(Physics2DHandle handle){Outside();return handle.Owner==owner&&bodies.TryGetValue(handle.ColliderId,out var b)&&b.Handle==handle;}
    public Physics2DBody Get(Physics2DHandle handle){Outside();if(!IsAlive(handle))throw new GameException("PHYSICS2D_HANDLE");return bodies[handle.ColliderId];}
    public void SetInput(Physics2DHandle character,CharacterInput2D input)
    {Outside();if(Get(character).Mode!=Physics2DBodyMode.Character)throw new GameException("PHYSICS2D_CHARACTER");session.SetInput(character.Lifetime,new(new(input.TranslationXRaw,0,0),input.Jump));}
    public void ClearInput(){Outside();session.ClearInput(Character.Lifetime);}
    public void SetKinematicTargets(IEnumerable<KinematicTarget2D> targets)
    {
        Outside();ArgumentNullException.ThrowIfNull(targets);var values=targets.Take(65).ToArray();
        if(values.Length>64)throw new GameException("PHYSICS2D_CAPACITY");
        var mapped=values.Select(t=>{var b=Get(t.Handle);if(b.Mode!=Physics2DBodyMode.Kinematic)throw new GameException("PHYSICS2D_TARGET");return new MutableControllerKinematicTarget(b.Handle.Entity,b.Handle.Lifetime,t.Position.Lift(),b.Rotation.Lift());}).ToArray();
        session.SetKinematicTargets(mapped);
    }
    /// <summary>One fixed 1/64s Tick. A rejected candidate leaves pending input, targets and accepted world unchanged.</summary>
    public Physics2DStep Step()
    {
        Outside();var candidate=session.Fork();var result=candidate.Step();var staged=Read(candidate,owner);
        ValidateState(candidate.State);var hits=result.Controller.Hits.Select(h=>Hit(h,staged.Bodies)).ToArray();
        var events=result.Controller.Dynamics.TriggerEvents.Select(e=>new Physics2DTriggerEvent(e.Tick,e.Kind,staged.Bodies[e.Pair.ColliderA].Handle,staged.Bodies[e.Pair.ColliderB].Handle)).ToArray();
        session=candidate;view=staged.View;bodies=staged.Bodies;return new(Tick,State,Array.AsReadOnly(hits),Array.AsReadOnly(events));
    }
    private void Refresh(){var staged=Read(session,owner);ValidateState(session.State);view=staged.View;bodies=staged.Bodies;}
    private static (RigidDynamicsWorld View,Dictionary<uint,Physics2DBody> Bodies) Read(MutableControllerSession s,Guid owner)
    {
        var world=s.Physics;
        if(s.PendingCount!=0||world.Planes.Length!=0||world.Meshes.Length!=0||world.Joints.Length!=0||world.Settings.Gravity!=default)throw new GameException("PHYSICS2D_PROFILE");
        var bindings=s.PhysicsBindings.ToDictionary(b=>b.ColliderId);var filters=world.CollisionConfiguration?.Filters.ToDictionary(f=>f.Id)??[];var values=new Dictionary<uint,Physics2DBody>();
        foreach(var b in world.Bodies)
        {
            var state=b.State;uint id=state.Definition.Id;var q=state.Orientation;
            if(!b.IsStatic||b.Geometry is null||q.XRaw!=0||q.YRaw!=0||state.AngularMomentum!=default||state.Velocity.ZRaw!=0)throw new GameException("PHYSICS2D_PLANAR");
            var rotation=new PhysicsRotation2D(q.ZRaw,q.WRaw);_=rotation.Lift();var shape=Physics2DShape.Read(b.Geometry);var binding=bindings[id];
            var handle=new Physics2DHandle(owner,binding.EntityId,s.Get(binding.EntityId).Handle,id);var f=filters.GetValueOrDefault(id,new(id,1,uint.MaxValue));
            values.Add(id,new(handle,shape,id==s.Settings.BodyId?Physics2DBodyMode.Character:b.IsKinematic?Physics2DBodyMode.Kinematic:Physics2DBodyMode.Static,PhysicsVector2.Project(state.Position),rotation,f.IsTrigger,f.Layer,f.Mask));
        }
        if(values.Count!=bindings.Count||values.Count>64)throw new GameException("PHYSICS2D_PROFILE");
        foreach(var t in s.PendingKinematicTargets){_=PhysicsVector2.Project(t.Position);if(!values.TryGetValue(s.GetColliderId(t.Entity),out var b)||b.Mode!=Physics2DBodyMode.Kinematic||t.Orientation!=b.Rotation.Lift())throw new GameException("PHYSICS2D_TARGET");}
        if(s.PendingInput is{} input&&(input.Translation.YRaw!=0||input.Translation.ZRaw!=0))throw new GameException("PHYSICS2D_PLANAR");
        return(world,values);
    }
    private static void ValidateState(CapsuleControllerState state)
    {_=PhysicsVector2.Project(state.GroundNormal);_=PhysicsVector2.Project(state.Carry);_=PhysicsVector2.Project(state.Displacement);if(state.StepProgress is{} p){_=PhysicsVector2.Project(p.Origin);_=PhysicsVector2.Project(p.Target);_=PhysicsVector2.Project(p.Direction);}}
    private CharacterState2D StateOf(CapsuleControllerState s)=>new(s.Grounded,s.Grounded?bodies[s.GroundId].Handle:null,PhysicsVector2.Project(s.GroundNormal),s.VerticalSpeedRaw,s.Stepped,PhysicsVector2.Project(s.Carry),PhysicsVector2.Project(s.Displacement),s.StepProgress is not null);
    // An extruded box edge has many valid 3D witnesses along Z. Its XY projection
    // is the same 2D boundary point. State, movement and normals still require exact Z=0.
    private static Physics2DHit Hit(RigidQueryHit h,Dictionary<uint,Physics2DBody> values)=>new(values[h.TargetId].Handle,h.FractionRaw,h.DistanceRaw,new(h.Point.XRaw,h.Point.YRaw),PhysicsVector2.Project(h.Normal),h.StartedInside,h.ProximityBand);
    private RigidQueryFilter Filter(Physics2DQueryFilter? filter)
    {var f=filter??new(1,uint.MaxValue,true);return f.Source is{} source?RigidQueryFilter.Excluding(Get(source).Handle.ColliderId,f.Layer,f.Mask,f.IncludeTriggers):f.IncludeTriggers?RigidQueryFilter.IncludingTriggers(f.Layer,f.Mask):RigidQueryFilter.Solid(f.Layer,f.Mask);}
    public Physics2DHit[] RaycastAll(PhysicsVector2 origin,PhysicsVector2 direction,Fix64 distance,Physics2DQueryFilter? filter=null)
    {Outside();return view.Queries.RaycastAll(origin.Lift(),direction.Lift(),distance,Filter(filter)).Select(h=>Hit(h,bodies)).ToArray();}
    public Physics2DHit[] OverlapAll(Physics2DShape shape,PhysicsVector2 center,PhysicsRotation2D? rotation=null,Physics2DQueryFilter? filter=null)
    {Outside();ArgumentNullException.ThrowIfNull(shape);_= (rotation??PhysicsRotation2D.Identity).Lift();return view.Queries.OverlapAll(shape.Query(center,rotation),Filter(filter)).Select(h=>Hit(h,bodies)).ToArray();}
    public Physics2DHit[] ShapeCastAll(Physics2DShape shape,PhysicsVector2 center,PhysicsVector2 translation,PhysicsRotation2D? rotation=null,Physics2DQueryFilter? filter=null)
    {Outside();ArgumentNullException.ThrowIfNull(shape);_=(rotation??PhysicsRotation2D.Identity).Lift();return view.Queries.ShapeCastAll(shape.Query(center,rotation),translation.Lift(),Filter(filter)).Select(h=>Hit(h,bodies)).ToArray();}
    /// <summary>Render-only conversion. Scale and offset belong to artwork; collision dimensions stay fixed.</summary>
    public void ApplySprite(Physics2DHandle collider,SpriteScene sprites,SpriteHandle sprite,Vector2 scale,Vector2 offset=default)
    {Outside();ArgumentNullException.ThrowIfNull(sprites);var b=Get(collider);sprites.SetTransform(sprite,Matrix3x2.CreateScale(scale)*Matrix3x2.CreateRotation(b.Rotation.Radians)*Matrix3x2.CreateTranslation(b.Position.ToVector2()+offset));}
}
