using Engine.Contracts;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsController;

public sealed partial class PhysicsControllerGame
{
    public const int MeshChunkCharacters=65536, MaximumMeshBase64Characters=103880;
    private IControllerSceneAuthoring Scene()=>(IControllerSceneAuthoring?)coupledOwner??(IControllerSceneAuthoring?)routeOwner??(IControllerSceneAuthoring?)integratedOwner??(IControllerSceneAuthoring?)locomotionOwner??sceneOwner??throw new DevelopmentException("CONTROLLER_GAME_SCENE_EDIT_DISABLED");
    public EcsEntityHandle Handle(EntityId entity)=>Scene().Get(entity).Handle;
    private EcsEntityHandle OwnedHandle(string[] a,int start)
    {
        var entity=EntityId.Parse(a[start]);var handle=new EcsEntityHandle(checked((int)Raw(a[start+1])),UInt(a[start+2]));
        if(Scene().Get(handle).Id!=entity)throw new DevelopmentException("CONTROLLER_GAME_OWNER");return handle;
    }
    public RigidPrimitiveDefinition BodyDefinition(EntityId entity)
    {var body=Scene().Physics.Bodies.Single(b=>b.State.Definition.Id==Scene().GetColliderId(entity));if(body.Geometry?.ContainsConvexHull==true)throw new DevelopmentException("CONTROLLER_GAME_HULL_PRIMITIVE_EDIT_UNSUPPORTED");return new(body.Geometry?.ShapeKind??(RigidGeometryKind)body.State.Definition.Shape,body.State.Definition.Dimensions,body.State.Definition.MassRaw);}
    public PhysicsMaterial? MaterialOf(EntityId entity)
    {if(!SupportsMaterials)throw new DevelopmentException("CONTROLLER_GAME_MATERIAL_REQUIRED");return Scene().Physics.MaterialFor(Scene().GetColliderId(entity));}
    public DevelopmentCommand MaterialEditCommand(EntityId entity,PhysicsMaterial? replacement)=>MaterialEditCommand(entity,Handle(entity),MaterialOf(entity),replacement);
    public static DevelopmentCommand MaterialEditCommand(EntityId entity,EcsEntityHandle handle,PhysicsMaterial? expected,PhysicsMaterial? replacement)
        =>new("material-edit",[entity.ToString(),Text(handle.Index),Text(handle.Generation),MaterialDescriptor(expected),MaterialDescriptor(replacement)]);
    public static string MaterialDescriptor(PhysicsMaterial? material)
    {if(material is not {} m)return "inherit";m.Validate();return string.Join(',',Text(m.StaticFrictionRaw),Text(m.DynamicFrictionRaw),Text(m.RestitutionRaw),m.FrictionCombine.ToString(),m.RestitutionCombine.ToString());}
    private static PhysicsMaterial? ParseMaterial(string descriptor)
    {if(descriptor=="inherit")return null;var a=descriptor.Split(',');Count(a,5);PhysicsMaterialCombine Mode(string value)=>value switch{"Average"=>PhysicsMaterialCombine.Average,"Minimum"=>PhysicsMaterialCombine.Minimum,"Multiply"=>PhysicsMaterialCombine.Multiply,"Maximum"=>PhysicsMaterialCombine.Maximum,_=>throw new DevelopmentException("CONTROLLER_GAME_MATERIAL_COMBINE")};var m=new PhysicsMaterial(Raw(a[0]),Raw(a[1]),Raw(a[2]),Mode(a[3]),Mode(a[4]));m.Validate();if(MaterialDescriptor(m)!=descriptor)throw new DevelopmentException("CONTROLLER_GAME_MATERIAL_CANONICAL");return m;}
    public DevelopmentCommand BodyDestroyCommand(EntityId entity)=>OwnedCommand("body-destroy",entity);
    public DevelopmentCommand TerrainDestroyCommand(EntityId entity)=>OwnedCommand("terrain-destroy",entity);
    private DevelopmentCommand OwnedCommand(string action,EntityId entity)
    {var handle=Handle(entity);return new(action,[entity.ToString(),Text(handle.Index),Text(handle.Generation)]);}
    public DevelopmentCommand BodyEditCommand(EntityId entity,RigidPrimitiveDefinition replacement)=>BodyEditCommand(entity,Handle(entity),BodyDefinition(entity),replacement);
    public static DevelopmentCommand BodyEditCommand(EntityId entity,EcsEntityHandle handle,RigidPrimitiveDefinition expected,RigidPrimitiveDefinition replacement)
    {
        string[] P(RigidPrimitiveDefinition p)=>[p.Kind.ToString(),Text(p.Dimensions.XRaw),Text(p.Dimensions.YRaw),Text(p.Dimensions.ZRaw),Text(p.MassRaw)];
        return new("body-edit",[entity.ToString(),Text(handle.Index),Text(handle.Generation),..P(expected),..P(replacement)]);
    }
    public static DevelopmentCommand CreateBodyCommand(EntityId entity,uint collider,RigidPrimitiveDefinition definition,PhysicsVector3 position,bool isStatic=false,bool kinematic=false)
        =>new("body-spawn",[entity.ToString(),Text(collider),definition.Kind.ToString(),Text(definition.Dimensions.XRaw),Text(definition.Dimensions.YRaw),Text(definition.Dimensions.ZRaw),Text(definition.MassRaw),Text(position.XRaw),Text(position.YRaw),Text(position.ZRaw),kinematic?"kinematic":isStatic?"static":"dynamic"]);
    public static DevelopmentCommand BodyPresetCommand(EntityId entity,uint collider,RigidGeometryKind kind,PhysicsVector3 position)
    {
        if(kind is RigidGeometryKind.ConvexHull or RigidGeometryKind.Compound)
            return CreateBodyCommand(entity,RigidShapeMassProperties.CreateBody(collider,ControllerScene.S,HullPresetGeometry(kind==RigidGeometryKind.Compound),position));
        long s=ControllerScene.S;var dims=kind switch{RigidGeometryKind.Sphere=>new PhysicsVector3(s/8,0,0),RigidGeometryKind.Box=>new(s/8,s/8,s/8),RigidGeometryKind.Capsule=>new(s/8,s/4,0),_=>throw new DevelopmentException("CONTROLLER_GAME_SHAPE")};
        return CreateBodyCommand(entity,collider,new(kind,dims,s),position);
    }
    public static DevelopmentCommand CreatePlaneCommand(EntityId entity,RigidPlane plane)=>new("terrain-spawn",[entity.ToString(),Text(plane.Id),"Plane",Text(plane.Normal.XRaw),Text(plane.Normal.YRaw),Text(plane.Normal.ZRaw),Text(plane.OffsetRaw)]);
    public static DevelopmentCommand CreateMeshCommand(EntityId entity,RigidStaticMeshCollider collider)
    {
        var bytes=collider.Mesh.Save();if(!RigidStaticMesh.Load(bytes).Save().AsSpan().SequenceEqual(bytes))throw new DevelopmentException("CONTROLLER_GAME_MESH_CANONICAL");
        string encoded=Convert.ToBase64String(bytes);int split=Math.Min(encoded.Length,MeshChunkCharacters);
        return new("mesh-spawn",[entity.ToString(),Text(collider.Id),Text(collider.Position.XRaw),Text(collider.Position.YRaw),Text(collider.Position.ZRaw),encoded[..split],encoded[split..]]);
    }
    public DevelopmentCommand CreateJointCommand(JointDefinition d,EntityId entityA,EntityId entityB)
    {
        var a=Handle(entityA);var b=Handle(entityB);
        if(Scene().GetColliderId(entityA)!=d.BodyA||Scene().GetColliderId(entityB)!=d.BodyB)throw new DevelopmentException("CONTROLLER_GAME_JOINT_ENDPOINT");
        if(SupportsJointTypes)return new("joint-spawn28",[Text(d.Id),entityA.ToString(),Text(a.Index),Text(a.Generation),entityB.ToString(),Text(b.Index),Text(b.Generation),JointDescriptor(d)]);
        if(d.Advanced is not null||d.Kind is not(JointKind.BallSocket or JointKind.Hinge))throw new DevelopmentException("CONTROLLER_GAME_JOINT_TYPES_REQUIRED");
        string[] V(PhysicsVector3 v)=>[Text(v.XRaw),Text(v.YRaw),Text(v.ZRaw)];
        return new("joint-spawn",[Text(d.Id),d.Kind.ToString(),entityA.ToString(),Text(a.Index),Text(a.Generation),entityB.ToString(),Text(b.Index),Text(b.Generation),..V(d.LocalAnchorA),..V(d.LocalAnchorB),..V(d.LocalAxisA),..V(d.LocalAxisB),..V(d.LocalReferenceA),..V(d.LocalReferenceB),Text(d.LowerAngleRaw),Text(d.UpperAngleRaw),Text(d.MotorSpeedRaw),Text(d.MaximumMotorTorqueRaw),d.LimitEnabled?"true":"false",d.MotorEnabled?"true":"false"]);
    }
    public DevelopmentCommand JointDestroyCommand(uint id)
    {var handle=Scene().GetJointHandle(id);return new("joint-destroy",[Text(id),handle.Generation.ToString(System.Globalization.CultureInfo.InvariantCulture)]);}
    public static string JointDescriptor(JointDefinition definition)=>Convert.ToBase64String(JointDefinitionCodec.Save(definition));
    private static JointDefinition ParseJointDescriptor(string text)
    {
        if(text.Length is 0 or >5464)throw new DevelopmentException("CONTROLLER_GAME_JOINT_SIZE");
        byte[] bytes;try{bytes=Convert.FromBase64String(text);}catch(FormatException){throw new DevelopmentException("CONTROLLER_GAME_JOINT_BASE64");}
        var d=JointDefinitionCodec.Load(bytes);if(JointDescriptor(d)!=text)throw new DevelopmentException("CONTROLLER_GAME_JOINT_CANONICAL");return d;
    }
    public DevelopmentCommand JointEditCommand(uint id,JointDefinition replacement)
    {
        if(!SupportsJointTypes)throw new DevelopmentException("CONTROLLER_GAME_JOINT_TYPES_REQUIRED");
        var j=Scene().JointBindings.Single(j=>j.Handle.Id==id);
        return new("joint-edit28",[Text(id),j.Handle.Generation.ToString(System.Globalization.CultureInfo.InvariantCulture),j.EntityA.ToString(),Text(j.HandleA.Index),Text(j.HandleA.Generation),j.EntityB.ToString(),Text(j.HandleB.Index),Text(j.HandleB.Generation),JointDescriptor(j.Definition),JointDescriptor(replacement)]);
    }
    public JointDefinition JointPresetDefinition(uint id,JointKind kind,EntityId entityA,EntityId entityB)
    {
        var world=Scene().Physics;uint idA=Scene().GetColliderId(entityA),idB=Scene().GetColliderId(entityB);
        var a=world.Bodies.Single(b=>b.State.Definition.Id==idA);var b=world.Bodies.Single(b=>b.State.Definition.Id==idB);
        var anchor=a.State.Orientation.Conjugate().Rotate(b.State.Position-a.State.Position);
        if(kind is JointKind.BallSocket or JointKind.Hinge)
        {
            var axis=kind==JointKind.Hinge?PhysicsVector3.UnitZ:default;var reference=kind==JointKind.Hinge?PhysicsVector3.UnitX:default;
            return new(id,kind,idA,idB,anchor,default,a.State.Orientation.Conjugate().Rotate(axis),b.State.Orientation.Conjugate().Rotate(axis),a.State.Orientation.Conjugate().Rotate(reference),b.State.Orientation.Conjugate().Rotate(reference));
        }
        if(!SupportsJointTypes)throw new DevelopmentException("CONTROLLER_GAME_JOINT_TYPES_REQUIRED");
        long s=ControllerScene.S,rest=(b.State.Position-a.State.Position).LengthRaw();
        var fa=a.State.Orientation.Conjugate();var fb=b.State.Orientation.Conjugate();
        var advanced=kind switch{
            JointKind.Fixed=>JointAdvancedSettings.Fixed(fa,fb),
            JointKind.Distance=>JointAdvancedSettings.Distance(rest),
            JointKind.Slider=>JointAdvancedSettings.Slider(fa,fb,new(JointAxisMotion.Limited,-s,s)),
            JointKind.Spring=>JointAdvancedSettings.Spring(rest,8*s,s,16*s),
            JointKind.SixDof=>JointAdvancedSettings.SixDof(fa,fb,new(JointAxisMotion.Limited,-s,s),new(JointAxisMotion.Locked),new(JointAxisMotion.Locked),default,default,default),
            _=>throw new DevelopmentException("CONTROLLER_GAME_JOINT_KIND")};
        return new(id,kind,idA,idB,kind is JointKind.Distance or JointKind.Spring?default:anchor,default,default,default,default,default){Advanced=advanced};
    }
    private DevelopmentCommand JointPreset(uint id,string kind,EntityId entityA,EntityId entityB)
        =>CreateJointCommand(JointPresetDefinition(id,JointType(kind),entityA,entityB),entityA,entityB);
    private DevelopmentCommand ExpandSceneCommand(DevelopmentCommand command)
    {
        var a=command.Arguments;
        if(command.Action=="body-spawn"&&a.Length==6)
        {
            var kind=a[2] switch{"ConvexHull"=>RigidGeometryKind.ConvexHull,"Compound"=>RigidGeometryKind.Compound,_=>Kind(a[2])};
            if((kind is RigidGeometryKind.ConvexHull or RigidGeometryKind.Compound)&&!SupportsHullBodies)throw new DevelopmentException("CONTROLLER_GAME_HULL_PROFILE_REQUIRED");
            var body=BodyPresetCommand(EntityId.Parse(a[0]),UInt(a[1]),kind,Vector(a,3));
            if(locomotionOwner is not null)body.Arguments[10]="static"; return body;
        }
        if(command.Action=="joint-edit-preset")
        {
            Count(a,10);if(!SupportsJointTypes)throw new DevelopmentException("CONTROLLER_GAME_JOINT_TYPES_REQUIRED");
            var expected=ParseJointDescriptor(a[8]);var replacement=JointPresetDefinition(UInt(a[0]),JointType(a[9]),EntityId.Parse(a[2]),EntityId.Parse(a[5]));
            return new("joint-edit28",[..a[..9],JointDescriptor(replacement)]);
        }
        if(command.Action=="joint-preset"){Count(a,4);return JointPreset(UInt(a[0]),a[1],EntityId.Parse(a[2]),EntityId.Parse(a[3]));}
        if(command.Action=="terrain-preset")
        {
            Count(a,3);var entity=EntityId.Parse(a[0]);uint id=UInt(a[1]);long s=ControllerScene.S;
            return a[2] switch{"Wall"=>CreatePlaneCommand(entity,new(id,PhysicsVector3.UnitX,-2*s)),"Flat"=>CreateMeshCommand(entity,new(id,EditableMesh(),new(-2*s,s/4,-2*s))),"Ramp"=>CreateMeshCommand(entity,new(id,EditableMesh(true),new(-2*s,s/4,-2*s))),_=>throw new DevelopmentException("CONTROLLER_GAME_TERRAIN_PRESET")};
        }
        return command;
    }
    private LocomotionControllerSession Locomotion()=>locomotionOwner??throw new DevelopmentException("CONTROLLER_GAME_LOCOMOTION_REQUIRED");
    public DevelopmentCommand PlatformMotionCommand(EntityId entity,PhysicsVector3 target,int durationTicks)
    { var handle=Handle(entity);return new("platform-motion",[entity.ToString(),Text(handle.Index),Text(handle.Generation),Text(target.XRaw),Text(target.YRaw),Text(target.ZRaw),Text(durationTicks)]); }
    public DevelopmentCommand PlatformYawCommand(EntityId entity,EcsEntityHandle handle,long yawSpeedRaw,int durationTicks)=>new("platform-yaw",[entity.ToString(),Text(handle.Index),Text(handle.Generation),Text(yawSpeedRaw),Text(durationTicks)]);
    public DevelopmentCommand ControllerInputCommand(EntityId entity,EcsEntityHandle handle,CapsuleControllerInput input)=>new("controller-input",[entity.ToString(),Text(handle.Index),Text(handle.Generation),Text(input.Translation.XRaw),Text(input.Translation.YRaw),Text(input.Translation.ZRaw),input.Jump?"true":"false"]);
    public DevelopmentCommand PlatformAngularCommand(EntityId entity,EcsEntityHandle handle,PhysicsVector3 angularVelocity,int durationTicks)=>new("platform-angular",[entity.ToString(),Text(handle.Index),Text(handle.Generation),Text(angularVelocity.XRaw),Text(angularVelocity.YRaw),Text(angularVelocity.ZRaw),Text(durationTicks)]);
    public DevelopmentCommand BodyImpulseCommand(EntityId entity,EcsEntityHandle handle,PhysicsVector3 impulse,PhysicsVector3 worldOffset=default)=>new("body-impulse",[entity.ToString(),Text(handle.Index),Text(handle.Generation),Text(impulse.XRaw),Text(impulse.YRaw),Text(impulse.ZRaw),Text(worldOffset.XRaw),Text(worldOffset.YRaw),Text(worldOffset.ZRaw)]);
    public DevelopmentCommand PlatformRouteCommand(EntityId entity,EcsEntityHandle handle,IEnumerable<PlatformRouteLeg> legs,PlatformRouteMode mode)
    {
        ArgumentNullException.ThrowIfNull(legs);var rows=legs.Take(9).ToArray();
        if(rows.Length is <1 or >8 || mode is not (PlatformRouteMode.Once or PlatformRouteMode.Loop or PlatformRouteMode.PingPong))throw new DevelopmentException("CONTROLLER_GAME_ROUTE_ARGUMENTS");
        string packed=string.Join(';',rows.Select(l=>string.Join(',',Text(l.TargetPosition.XRaw),Text(l.TargetPosition.YRaw),Text(l.TargetPosition.ZRaw),Text(l.DurationTicks),Text(l.YawSpeedRaw))));
        return new("platform-route",[entity.ToString(),Text(handle.Index),Text(handle.Generation),mode.ToString().ToLowerInvariant(),packed]);
    }
    private static PlatformRouteMode RouteMode(string mode)=>mode switch{"once"=>PlatformRouteMode.Once,"loop"=>PlatformRouteMode.Loop,"pingpong"=>PlatformRouteMode.PingPong,_=>throw new DevelopmentException("CONTROLLER_GAME_ROUTE_MODE")};
    private static PlatformRouteLeg[] RouteLegs(string packed)
    {
        if(packed.Length is <1 or >2048)throw new DevelopmentException("CONTROLLER_GAME_ROUTE_ARGUMENTS");
        var rows=packed.Split(';');if(rows.Length is <1 or >8)throw new DevelopmentException("CONTROLLER_GAME_ROUTE_ARGUMENTS");
        return rows.Select(row=>{var f=row.Split(',');Count(f,5);long duration=Raw(f[3]);if(duration is <1 or >65536)throw new DevelopmentException("CONTROLLER_GAME_ROUTE_DURATION");return new PlatformRouteLeg(Vector(f,0),(int)duration,Raw(f[4]));}).ToArray();
    }
    public DevelopmentCommand PlatformStopCommand(EntityId entity)=>OwnedCommand("platform-stop",entity);
    public DevelopmentCommand PlatformTargetCommand(EntityId entity,PhysicsVector3 target,PhysicsQuaternion orientation)
    {var handle=Handle(entity);return new("platform-target",[entity.ToString(),Text(handle.Index),Text(handle.Generation),Text(target.XRaw),Text(target.YRaw),Text(target.ZRaw),Text(orientation.XRaw),Text(orientation.YRaw),Text(orientation.ZRaw),Text(orientation.WRaw)]);}
    private void ClearPlatforms()
    {if(coupledOwner is {} c){c.ClearAllPlatformMotions();return;}if(routeOwner is {} r){r.ClearAllPlatformMotions();return;}if(integratedOwner is {} i){i.SetKinematicTargets([]);foreach(var motion in i.PlatformMotions)i.ClearPlatformMotion(motion.Entity,motion.Handle);return;}var owner=Locomotion();owner.SetKinematicTargets([]);foreach(var motion in owner.PlatformMotions)owner.ClearPlatformMotion(motion.Entity,motion.Handle);}
    private static RigidStaticMesh EditableMesh(bool ramp=false)
    {long h=ControllerScene.S/2,r=ramp?ControllerScene.S/4:0;return RigidStaticMesh.Cook([new(1,new(-h,0,-h),new(-h,0,h),new(h,r,-h)),new(2,new(h,r,-h),new(-h,0,h),new(h,r,h))],RigidMeshSidedness.FrontOnly);}
    private void ApplySceneCommand(DevelopmentCommand command)
    {
        var scene=Scene();var a=command.Arguments;
        switch(command.Action)
        {
            case "hull-body-spawn":
                Count(a,2);if(!SupportsHullBodies)throw new DevelopmentException("CONTROLLER_GAME_HULL_PROFILE_REQUIRED");
                var hullBody=ParseHullBody(a[1]);scene.QueueCreateBody(new(EntityId.Parse(a[0]),"Hull/"+hullBody.State.Definition.Id,[]),new(hullBody,Continuous:!hullBody.IsStatic&&!hullBody.IsKinematic));break;
            case "body-spawn":
                Count(a,11);if(a[10] is not("static" or "dynamic" or "kinematic"))throw new DevelopmentException("CONTROLLER_GAME_BODY_MODE");
                uint id=UInt(a[1]);var body=a[10]=="kinematic"?RigidShapeMassProperties.CreateKinematicBody(id,Raw(a[6]),new(Kind(a[2]),Vector(a,3)),Vector(a,7))
                    :RigidShapeMassProperties.CreateBody(id,Raw(a[6]),new(Kind(a[2]),Vector(a,3)),Vector(a,7),isStatic:a[10]=="static");
                scene.QueueCreateBody(new(EntityId.Parse(a[0]),"Body/"+a[1],[]),new(body,Continuous:a[10]=="dynamic"));break;
            case "body-destroy":Count(a,3);scene.QueueDestroy(OwnedHandle(a,0));break;
            case "material-edit":Count(a,5);if(!SupportsMaterials)throw new DevelopmentException("CONTROLLER_GAME_MATERIAL_REQUIRED");coupledOwner!.QueueEditMaterial(OwnedHandle(a,0),ParseMaterial(a[3]),ParseMaterial(a[4]));break;
            case "body-edit":Count(a,13);scene.QueueEditBody(OwnedHandle(a,0),Primitive(a,3),Primitive(a,8));break;
            case "terrain-spawn":Count(a,7);if(a[2]!="Plane")throw new DevelopmentException("CONTROLLER_GAME_TERRAIN_KIND");scene.QueueCreatePlane(new(EntityId.Parse(a[0]),"Plane/"+a[1],[]),new(new(UInt(a[1]),Vector(a,3),Raw(a[6]))));break;
            case "mesh-spawn":Count(a,7);scene.QueueCreateMesh(new(EntityId.Parse(a[0]),"Mesh/"+a[1],[]),new(new(UInt(a[1]),DecodeMesh(a[5],a[6]),Vector(a,2))));break;
            case "terrain-destroy":Count(a,3);scene.QueueDestroyTerrain(OwnedHandle(a,0));break;
            case "joint-spawn28":
                Count(a,8);if(!SupportsJointTypes)throw new DevelopmentException("CONTROLLER_GAME_JOINT_TYPES_REQUIRED");
                var newJoint=ParseJointDescriptor(a[7]);var newA=OwnedHandle(a,1);var newB=OwnedHandle(a,4);
                if(newJoint.Id!=UInt(a[0])||newJoint.BodyA!=scene.GetColliderId(EntityId.Parse(a[1]))||newJoint.BodyB!=scene.GetColliderId(EntityId.Parse(a[4])))throw new DevelopmentException("CONTROLLER_GAME_JOINT_ENDPOINT");
                coupledOwner!.QueueCreateJoint(newJoint,newA,newB);break;
            case "joint-edit28":
                Count(a,10);if(!SupportsJointTypes)throw new DevelopmentException("CONTROLLER_GAME_JOINT_TYPES_REQUIRED");
                var editA=OwnedHandle(a,2);var editB=OwnedHandle(a,5);var expectedJoint=ParseJointDescriptor(a[8]);var replacementJoint=ParseJointDescriptor(a[9]);
                if(expectedJoint.BodyA!=scene.GetColliderId(EntityId.Parse(a[2]))||expectedJoint.BodyB!=scene.GetColliderId(EntityId.Parse(a[5])))throw new DevelopmentException("CONTROLLER_GAME_JOINT_ENDPOINT");
                coupledOwner!.QueueEditJoint(new(UInt(a[0]),Generation(a[1])),editA,editB,expectedJoint,replacementJoint);break;
            case "joint-spawn":Count(a,32);var handleA=OwnedHandle(a,2);var handleB=OwnedHandle(a,5);scene.QueueCreateJoint(new(UInt(a[0]),JointType(a[1]),scene.GetColliderId(EntityId.Parse(a[2])),scene.GetColliderId(EntityId.Parse(a[5])),Vector(a,8),Vector(a,11),Vector(a,14),Vector(a,17),Vector(a,20),Vector(a,23),Raw(a[26]),Raw(a[27]),Raw(a[28]),Raw(a[29]),Bool(a[30]),Bool(a[31])),handleA,handleB);break;
            case "joint-destroy":Count(a,2);if(!ulong.TryParse(a[1],System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out ulong generation)||generation.ToString(System.Globalization.CultureInfo.InvariantCulture)!=a[1])throw new DevelopmentException("CONTROLLER_GAME_GENERATION");scene.QueueDestroyJoint(new(UInt(a[0]),generation));break;
            case "clear-commands":Count(a,0);scene.ClearCommands();break;
            case "controller-input":Count(a,7);var inputHandle=OwnedHandle(a,0);var group=coupledOwner??throw new DevelopmentException("CONTROLLER_GAME_COUPLED_REQUIRED");if(group.Controller(inputHandle).Entity!=EntityId.Parse(a[0]))throw new DevelopmentException("CONTROLLER_GAME_INPUT_OWNER");group.SetInput(inputHandle,new(Vector(a,3),Bool(a[6])));break;
            case "platform-angular":Count(a,7);var angularHandle=OwnedHandle(a,0);var angularEntity=EntityId.Parse(a[0]);var angularOwner=coupledOwner??throw new DevelopmentException("CONTROLLER_GAME_COUPLED_REQUIRED");var angularBody=scene.Physics.Bodies.Single(b=>b.State.Definition.Id==scene.GetColliderId(angularEntity));angularOwner.SetPlatformMotion(angularEntity,angularHandle,angularBody.State.Position,checked((int)Raw(a[6])),Vector(a,3));break;
            case "platform-motion-angular":Count(a,10);var angularMoveHandle=OwnedHandle(a,0);(coupledOwner??throw new DevelopmentException("CONTROLLER_GAME_COUPLED_REQUIRED")).SetPlatformMotion(EntityId.Parse(a[0]),angularMoveHandle,Vector(a,3),checked((int)Raw(a[6])),Vector(a,7));break;
            case "body-impulse":Count(a,9);var impulseHandle=OwnedHandle(a,0);(coupledOwner??throw new DevelopmentException("CONTROLLER_GAME_COUPLED_REQUIRED")).QueueBodyImpulse(EntityId.Parse(a[0]),impulseHandle,Vector(a,3),Vector(a,6));break;
            case "clear-impulses":Count(a,0);(coupledOwner??throw new DevelopmentException("CONTROLLER_GAME_COUPLED_REQUIRED")).ClearBodyImpulses();break;
            case "platform-motion":Count(a,7);var motionHandle=OwnedHandle(a,0);if(coupledOwner is {} motionC)motionC.SetPlatformMotion(EntityId.Parse(a[0]),motionHandle,Vector(a,3),checked((int)Raw(a[6])));else if(routeOwner is {} motionR)motionR.SetPlatformMotion(EntityId.Parse(a[0]),motionHandle,Vector(a,3),checked((int)Raw(a[6])));else if(integratedOwner is {} motionI)motionI.SetPlatformMotion(EntityId.Parse(a[0]),motionHandle,Vector(a,3),checked((int)Raw(a[6])));else Locomotion().SetPlatformMotion(EntityId.Parse(a[0]),motionHandle,Vector(a,3),checked((int)Raw(a[6])));break;
            case "platform-yaw":Count(a,5);var yawHandle=OwnedHandle(a,0);var yawEntity=EntityId.Parse(a[0]);var floor=scene.Physics.Bodies.Single(b=>b.State.Definition.Id==scene.GetColliderId(yawEntity));if(coupledOwner is {} yawC)yawC.SetPlatformMotion(yawEntity,yawHandle,floor.State.Position,checked((int)Raw(a[4])),new(0,Raw(a[3]),0));else if(routeOwner is {} yawR)yawR.SetPlatformMotion(yawEntity,yawHandle,floor.State.Position,checked((int)Raw(a[4])),Raw(a[3]));else(integratedOwner??throw new DevelopmentException("CONTROLLER_GAME_INTEGRATED_REQUIRED")).SetPlatformMotion(yawEntity,yawHandle,floor.State.Position,checked((int)Raw(a[4])),Raw(a[3]));break;
            case "platform-route":Count(a,5);var routeHandle=OwnedHandle(a,0);(routeOwner??throw new DevelopmentException("CONTROLLER_GAME_ROUTE_REQUIRED")).SetPlatformRoute(EntityId.Parse(a[0]),routeHandle,RouteLegs(a[4]),RouteMode(a[3]));break;
            case "platform-motion-yaw":Count(a,8);var combinedHandle=OwnedHandle(a,0);if(coupledOwner is {} combinedC)combinedC.SetPlatformMotion(EntityId.Parse(a[0]),combinedHandle,Vector(a,3),checked((int)Raw(a[6])),new(0,Raw(a[7]),0));else if(routeOwner is {} combinedR)combinedR.SetPlatformMotion(EntityId.Parse(a[0]),combinedHandle,Vector(a,3),checked((int)Raw(a[6])),Raw(a[7]));else(integratedOwner??throw new DevelopmentException("CONTROLLER_GAME_INTEGRATED_REQUIRED")).SetPlatformMotion(EntityId.Parse(a[0]),combinedHandle,Vector(a,3),checked((int)Raw(a[6])),Raw(a[7]));break;
            case "platform-stop":Count(a,3);var stopHandle=OwnedHandle(a,0);if(coupledOwner is {} stopC)stopC.ClearPlatformMotion(EntityId.Parse(a[0]),stopHandle);else if(routeOwner is {} stopR)stopR.ClearPlatformMotion(EntityId.Parse(a[0]),stopHandle);else if(integratedOwner is {} stopI)stopI.ClearPlatformMotion(EntityId.Parse(a[0]),stopHandle);else Locomotion().ClearPlatformMotion(EntityId.Parse(a[0]),stopHandle);break;
            case "platform-target":Count(a,10);var targetHandle=OwnedHandle(a,0);var targetEntity=EntityId.Parse(a[0]);var target=new MutableControllerKinematicTarget(targetEntity,targetHandle,Vector(a,3),new(Raw(a[6]),Raw(a[7]),Raw(a[8]),Raw(a[9])));if(coupledOwner is {} targetC)targetC.SetKinematicTargets(targetC.PendingKinematicTargets.Where(t=>t.Entity!=targetEntity).Append(target));else if(routeOwner is {} targetR)targetR.SetKinematicTargets(targetR.PendingKinematicTargets.Where(t=>t.Entity!=targetEntity).Append(target));else if(integratedOwner is {} targetI)targetI.SetKinematicTargets(targetI.PendingKinematicTargets.Where(t=>t.Entity!=targetEntity).Append(target));else{var owner=Locomotion();owner.SetKinematicTargets(owner.PendingKinematicTargets.Where(t=>t.Entity!=targetEntity).Append(target));}break;
            default:throw new DevelopmentException("CONTROLLER_GAME_COMMAND");
        }
    }
    private static ulong Generation(string value)
    {if(!ulong.TryParse(value,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out var v)||v.ToString(System.Globalization.CultureInfo.InvariantCulture)!=value)throw new DevelopmentException("CONTROLLER_GAME_GENERATION");return v;}
    private static uint UInt(string value)=>checked((uint)Raw(value));
    private static PhysicsVector3 Vector(string[] a,int start)=>new(Raw(a[start]),Raw(a[start+1]),Raw(a[start+2]));
    private static RigidPrimitiveDefinition Primitive(string[] a,int start)=>new(Kind(a[start]),Vector(a,start+1),Raw(a[start+4]));
    private static RigidGeometryKind Kind(string value)=>value switch{"Sphere"=>RigidGeometryKind.Sphere,"Box"=>RigidGeometryKind.Box,"Capsule"=>RigidGeometryKind.Capsule,_=>throw new DevelopmentException("CONTROLLER_GAME_SHAPE")};
    private static JointKind JointType(string value)=>value switch{"BallSocket"=>JointKind.BallSocket,"Hinge"=>JointKind.Hinge,"Fixed"=>JointKind.Fixed,"Distance"=>JointKind.Distance,"Slider"=>JointKind.Slider,"Spring"=>JointKind.Spring,"SixDof"=>JointKind.SixDof,_=>throw new DevelopmentException("CONTROLLER_GAME_JOINT_KIND")};
    private static RigidStaticMesh DecodeMesh(string first,string second)
    {
        if(first.Length is 0 or >MeshChunkCharacters||second.Length>MaximumMeshBase64Characters-MeshChunkCharacters||first.Length%4!=0||second.Length%4!=0||second.Length!=0&&first.Length!=MeshChunkCharacters)throw new DevelopmentException("CONTROLLER_GAME_MESH_CHUNKS");
        string encoded=first+second;if(encoded.Length>MaximumMeshBase64Characters)throw new DevelopmentException("CONTROLLER_GAME_MESH_SIZE");
        byte[] bytes;try{bytes=Convert.FromBase64String(encoded);}catch(FormatException){throw new DevelopmentException("CONTROLLER_GAME_MESH_BASE64");}
        if(bytes.Length is <84 or >RigidStaticMesh.MaximumSnapshotBytes||Convert.ToBase64String(bytes)!=encoded)throw new DevelopmentException("CONTROLLER_GAME_MESH_BASE64");
        var mesh=RigidStaticMesh.Load(bytes);if(!mesh.Save().AsSpan().SequenceEqual(bytes))throw new DevelopmentException("CONTROLLER_GAME_MESH_CANONICAL");return mesh;
    }
}
