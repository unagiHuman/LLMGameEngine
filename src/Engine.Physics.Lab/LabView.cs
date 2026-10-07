using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Physics.Session;
using Samples.PhysicsMutable;

namespace Engine.Physics.Lab;

/// <summary>One-way fixed state to float presentation. All scenario assets are registered once.</summary>
internal sealed partial class LabView
{
    private const double S = LabFixtures.S;
    internal readonly ForwardMesh[] Meshes;
    internal readonly ForwardMaterial[] Materials;
    internal string AssetHash { get; }
    private readonly Dictionary<(long Radius,long Half),int> capsuleMeshes = [];
    private readonly Dictionary<string,int> terrainMeshes = [];
    private readonly int convexMesh;
    private readonly string build, run;
    internal LabView(string build, string run)
    {
        this.build=build;this.run=run;
        var meshes = new List<ForwardMesh> { ForwardGeometry.Cube("physics-lab/cube"),ForwardGeometry.Sphere("physics-lab/sphere") };
        foreach(var geometry in new[]{LabFixtures.Limb,LabFixtures.CcdCapsule,RigidGeometry.Capsule(LabFixtures.S/8,LabFixtures.S/4),RigidGeometry.Capsule(LabFixtures.S/8,LabFixtures.S/8)})
        { var key=(geometry.Dimensions.XRaw,geometry.Dimensions.YRaw);capsuleMeshes[key]=meshes.Count;meshes.Add(Capsule(key.Item1,key.Item2)); }
        terrainMeshes[LabFixtures.Terrain.AssetHash]=meshes.Count; meshes.Add(TerrainMesh(LabFixtures.Terrain));
        terrainMeshes[LabFixtures.CcdWall.AssetHash]=meshes.Count; meshes.Add(TerrainMesh(LabFixtures.CcdWall));
        convexMesh=meshes.Count; meshes.Add(ConvexMesh(LabFixtures.Convex));
        Meshes=meshes.ToArray();
        Vector3[] palette=[new(.23f,.65f,.95f),new(.95f,.42f,.22f),new(.38f,.82f,.38f),new(.76f,.38f,.9f),new(.95f,.75f,.15f),new(.2f,.8f,.76f),new(.85f,.36f,.62f),new(.65f,.63f,.35f)];
        var materials=new List<ForwardMaterial>();
        foreach(var color in palette)materials.Add(Material("awake-"+materials.Count,color));
        foreach(var color in palette)materials.Add(Material("sleep-"+materials.Count,color*.38f+new Vector3(.12f)));
        materials.Add(Material("static",new(.36f,.39f,.43f)));materials.Add(Material("normal",new(.96f,.22f,.12f)));materials.Add(Material("joint",new(.95f,.87f,.15f)));
        Materials=materials.ToArray();AssetHash=Hash(string.Join('|',Meshes.Select(m=>m.Id+":"+m.AssetSha256).Concat(Materials.Select(m=>m.Id+":"+m.AssetSha256))));
    }
    internal static Vector3 V(PhysicsVector3 v)=>new((float)(v.XRaw/S),(float)(v.YRaw/S),(float)(v.ZRaw/S));
    internal static Quaternion Q(PhysicsQuaternion q)=>new((float)(q.XRaw/S),(float)(q.YRaw/S),(float)(q.ZRaw/S),(float)(q.WRaw/S));
    internal ForwardFrameInput Initial(LabSession session)
    { if(session.ProductionControllerEditing)return ProductionControllerFrame(session);if(session.ControllerEditing)return ControllerFrame(session);if(session.AuthoringEditing)return AuthoringFrame(session);var frame=Frame(session);return new(frame.Binding,new(Meshes,Materials,frame.Instances,frame.Camera),frame.Profile,frame.ShadowEnabled,frame.Instanced,frame.Ui); }
    private ForwardFrameInput ControllerFrame(LabSession session)
    {
        var frame=new Samples.PhysicsMutableController.PhysicsMutableControllerPresentation(build).Frame(session.ControllerOwner.Game);
        string canonical="PHYLAB15/"+Convert.ToHexStringLower(SHA256.HashData(session.Save()));
        return frame with{Binding=frame.Binding with{RunId=run,CanonicalState=canonical,StateSha256=Hash(canonical)}};
    }
    private ForwardFrameInput AuthoringFrame(LabSession session)
    {
        var frame=new PhysicsMutablePresentation(build).Frame(session.MutableGame);
        // Commit the complete owned save without sending a possible 16MiB payload through the 4MiB frame binding.
        string canonical="PHYLAB14/"+Convert.ToHexStringLower(SHA256.HashData(session.Save()));
        return frame with{Binding=frame.Binding with{RunId=run,CanonicalState=canonical,StateSha256=Hash(canonical)},
            Ui=DebugOverlay(session.World,session.World.Bodies,frame.Scene.Camera,false,true)};
    }
    internal ForwardPreviewFrameInput Frame(LabSession session)
    {
        var world=session.World;var bodies=world.Bodies;var instances=new List<ForwardInstance>();uint next=1;
        var entity=session.EntitySession;var entityPoses=entity?.Poses.ToDictionary(p=>p.ColliderId);
        var mutable=session.MutableSession;var mutableBindings=mutable?.PhysicsBindings.ToDictionary(b=>b.ColliderId);
        string Source(uint id,string kind)
        {
            if(mutableBindings is not null)
            {
                var e=mutable!.Get(mutableBindings[id].EntityId);
                return $"physics/entity/{e.Id}/handle/{e.Handle.Index}/{e.Handle.Generation}/{kind}/{id}";
            }
            return entity is not null?$"physics/entity/{entity.GetEntity(id)}/{kind}/{id}":$"physics/{kind}/{id}";
        }
        var sleep=world.SleepStates.ToDictionary(b=>b.BodyId);
        void Primitive(RigidGeometry geometry,Matrix4x4 pose,int material,string source)
        {
            int mesh;Vector3 scale;
            if(geometry.ShapeKind==RigidGeometryKind.Box){mesh=0;scale=V(geometry.Dimensions);}
            else if(geometry.ShapeKind==RigidGeometryKind.Sphere){mesh=1;scale=new((float)(geometry.Dimensions.XRaw/S));}
            else if(geometry.ShapeKind==RigidGeometryKind.Capsule){mesh=capsuleMeshes[(geometry.Dimensions.XRaw,geometry.Dimensions.YRaw)];scale=Vector3.One;}
            else if(geometry.ShapeKind==RigidGeometryKind.ConvexHull && geometry.Hull!.Equals(LabFixtures.Convex)){mesh=convexMesh;scale=Vector3.One;}
            else throw new InvalidDataException("LAB_RENDER_GEOMETRY");
            instances.Add(new(next++,mesh,material,Matrix4x4.CreateScale(scale)*pose,true,source));
        }
        foreach(var b in bodies)
        {
            uint id=b.State.Definition.Id;var position=b.State.Position;var orientation=b.State.Orientation;
            if(entityPoses is not null){position=entityPoses[id].Position;orientation=entityPoses[id].Orientation;}
            if(mutable is not null)
            {
                var poseComponent=mutable.GetComponent(mutableBindings![id].EntityId,EcsPhysicsSession.PoseComponentId);
                position=new(poseComponent.Get(EcsPhysicsSession.PositionXField).Raw,poseComponent.Get(EcsPhysicsSession.PositionYField).Raw,poseComponent.Get(EcsPhysicsSession.PositionZField).Raw);
                orientation=new(poseComponent.Get(EcsPhysicsSession.OrientationXField).Raw,poseComponent.Get(EcsPhysicsSession.OrientationYField).Raw,poseComponent.Get(EcsPhysicsSession.OrientationZField).Raw,poseComponent.Get(EcsPhysicsSession.OrientationWField).Raw);
            }
            var pose=Matrix4x4.CreateFromQuaternion(Q(orientation))*Matrix4x4.CreateTranslation(V(position));
            string bodySource=Source(id,"body");
            int material=b.IsKinematic?4:b.IsStatic?16:sleep.TryGetValue(id,out var st)?(int)(st.IslandId%8)+(st.IsSleeping?8:0):(int)(id%8);
            if(session.Controller is not null&&id==1)material=1;
            if(world.CollisionConfiguration?.Filters.Any(f=>f.Id==id&&f.IsTrigger)==true)material=4;
            var g=b.Geometry ?? (b.State.Definition.Shape==RigidShape.Sphere?RigidGeometry.Sphere(b.State.Definition.Dimensions.XRaw):RigidGeometry.Box(b.State.Definition.Dimensions));
            if(session.Scenario is LabScenario.QueryTriggers or LabScenario.EntitySession or LabScenario.MutableBodies&&world.CollisionConfiguration?.Filters.Any(f=>f.Id==id&&f.IsTrigger)==true&&g.ShapeKind==RigidGeometryKind.Box)
            {
                var half=V(g.Dimensions);var corners=new Vector3[8];
                for(int i=0;i<8;i++)corners[i]=Vector3.Transform(new Vector3((i&1)==0?-half.X:half.X,(i&2)==0?-half.Y:half.Y,(i&4)==0?-half.Z:half.Z),pose);
                for(int i=0;i<8;i++)foreach(int axis in new[]{1,2,4})if(i<(i^axis))Segment(corners[i],corners[i^axis],4,$"{Source(id,"trigger")}/edge/{i}/{i^axis}",.008f);
                continue;
            }
            if(g.ShapeKind==RigidGeometryKind.Compound)
                foreach(var child in g.Children)Primitive(child.Geometry,Matrix4x4.CreateFromQuaternion(Q(child.LocalOrientation))*Matrix4x4.CreateTranslation(V(child.LocalPosition))*pose,material,$"{bodySource}/child/{child.Id}");
            else Primitive(g,pose,material,bodySource);
        }
        foreach(var p in world.Planes)
        {
            var n=Vector3.Normalize(V(p.Normal));var rotation=FromY(n);var center=n*(float)(p.OffsetRaw/S)-n*.025f;
            instances.Add(new(next++,0,16,Matrix4x4.CreateScale(4,.025f,4)*Matrix4x4.CreateFromQuaternion(rotation)*Matrix4x4.CreateTranslation(center),true,entity is null?$"physics/plane/{p.Id}":$"physics/entity/{entity.GetEntity(p.Id)}/plane/{p.Id}"));
        }
        foreach(var mesh in world.Meshes)
            instances.Add(new(next++,terrainMeshes[mesh.Mesh.AssetHash],16,Matrix4x4.CreateTranslation(V(entityPoses is null?mesh.Position:entityPoses[mesh.Id].Position)),true,entity is null?$"physics/mesh/{mesh.Id}/{mesh.Mesh.AssetHash}":$"physics/entity/{entity.GetEntity(mesh.Id)}/mesh/{mesh.Id}/{mesh.Mesh.AssetHash}"));
        void Segment(Vector3 a,Vector3 b,int material,string source,float thickness)
        {
            var delta=b-a;float length=delta.Length();if(length<1e-6f)return;
            instances.Add(new(next++,0,material,Matrix4x4.CreateScale(thickness,length/2,thickness)*Matrix4x4.CreateFromQuaternion(FromY(delta/length))*Matrix4x4.CreateTranslation((a+b)/2),false,source));
        }
        foreach(var c in world.Contacts.Take(128))Segment(V(c.Point),V(c.Point)+V(c.Normal)*.28f,17,$"physics/contact/{c.BodyA}/{c.ChildA}/{c.BodyB}/{c.ChildB}/{c.FeatureId}",.01f);
        if(session.Controller?.State is {Grounded:true} ground)
        {var p=V(bodies.Single(b=>b.State.Definition.Id==1).State.Position)-new Vector3(0,.375f,0);Segment(p,p+V(ground.GroundNormal)*.25f,18,"physics/controller/ground-normal",.012f);}
        var bodyById=bodies.ToDictionary(b=>b.State.Definition.Id);
        var jointBindings=session.MutableJointBindings.ToDictionary(j=>j.Handle.Id);
        foreach(var j in world.Joints)
        {
            var a=bodyById[j.BodyA];var b=bodyById[j.BodyB];var pa=V(a.State.Position+a.State.Orientation.Rotate(j.LocalAnchorA));var pb=V(b.State.Position+b.State.Orientation.Rotate(j.LocalAnchorB));
            string source=$"physics/joint/{j.Id}";
            if(jointBindings.TryGetValue(j.Id,out var owner))source=JointSource(owner);
            Segment(V(a.State.Position),pa,18,source+"/a",.012f);Segment(pa,pb,18,source+"/error",.018f);Segment(pb,V(b.State.Position),18,source+"/b",.012f);
            if(session.MutableJointEditing)instances.Add(new(next++,1,18,Matrix4x4.CreateScale(.025f)*Matrix4x4.CreateTranslation(pa),false,source+"/anchor"));
            if(session.MutableJointEditing&&j.Kind==JointKind.Hinge)
            {
                var axis=V(a.State.Orientation.Rotate(j.LocalAxisA))*.2f;var reference=V(a.State.Orientation.Rotate(j.LocalReferenceA))*.2f;
                Segment(pa-axis,pa+axis,0,source+"/axis",.009f);Segment(pa,pa+reference,2,source+"/reference",.009f);
            }
        }
        var camera=session.Scenario==LabScenario.MeshCcd
            ?ForwardCamera.Create(new(-6,4.7f,8),new(-1.1f,1.1f,0),new(5,8,4),new(0,1,0))
            :session.Scenario is LabScenario.CapsuleController or LabScenario.EntitySession or LabScenario.MutableBodies
            ?ForwardCamera.Create(new(-3,2.4f,5.5f),new(.75f,.5f,0),new(5,8,4),new(0,1,0))
            :ForwardCamera.Create(new(6,4.7f,8),new(0,1.1f,0),new(5,8,4),new(0,1,0));
        string canonical=Convert.ToBase64String(session.StateBytes);var binding=new ForwardBinding(run,build,canonical,Hash(canonical),AssetHash,checked((int)world.Tick),1,1);
        return new(binding,camera,instances.ToArray(),"Desktop",true,true,DebugOverlay(world,bodies,camera,session.Scenario==LabScenario.QueryTriggers,session.MutableJointEditing));
    }
    internal static string JointSource(MutableJointBinding j)=>$"physics/joint/{j.Handle.Id}/generation/{j.Handle.Generation}/a/{j.EntityA}/handle/{j.HandleA.Index}/{j.HandleA.Generation}/b/{j.EntityB}/handle/{j.HandleB.Index}/{j.HandleB.Generation}";
    private static UiQuad[] DebugOverlay(RigidDynamicsWorld world,ContactBody[] bodies,ForwardCamera camera,bool queries,bool mutableJoints)
    {
        // Last-pass UI is deliberately visible through geometry. This uses only
        // presentation floats; no projected position is sent to Simulation.
        var ui=new List<UiQuad>(512);var red=new Vector4(1,.035f,.015f,1);var yellow=new Vector4(1,.9f,.015f,1);
        Vector2? Project(Vector3 point)
        {
            var clip=Vector4.Transform(new Vector4(point,1),camera.ViewProjection);
            if(clip.W<=0||clip.Z<0||clip.Z>clip.W)return null;
            return new Vector2((clip.X/clip.W+1)/2,(clip.Y/clip.W+1)/2);
        }
        void Dot(Vector2 point,Vector4 color,float size)
        {
            if(ui.Count==512||point.X<0||point.X>1||point.Y<0||point.Y>1)return;
            ui.Add(new(Math.Clamp(point.X-size/2,0,1-size),Math.Clamp(point.Y-size/2,0,1-size),size,size,color));
        }
        void Line(Vector3 a,Vector3 b,Vector4 color,bool tip=false)
        {
            if(Project(a) is not { } pa||Project(b) is not { } pb)return;
            int steps=Math.Clamp((int)MathF.Ceiling(Vector2.Distance(pa,pb)*256),1,queries?128:8);
            for(int i=0;i<=steps;i++)Dot(Vector2.Lerp(pa,pb,(float)i/steps),color,1.5f/256);
            if(tip)Dot(pb,color,3f/256);
        }
        foreach(var c in world.Contacts.Take(32)){var p=V(c.Point);Line(p,p+V(c.Normal)*.28f,red,true);}
        var lookup=bodies.ToDictionary(b=>b.State.Definition.Id);
        foreach(var j in world.Joints)
        {
            var a=lookup[j.BodyA];var b=lookup[j.BodyB];var pa=V(a.State.Position+a.State.Orientation.Rotate(j.LocalAnchorA));var pb=V(b.State.Position+b.State.Orientation.Rotate(j.LocalAnchorB));
            Line(V(a.State.Position),pa,yellow);Line(pa,pb,yellow,true);Line(pb,V(b.State.Position),yellow);
            if(mutableJoints&&Project(pa) is {} anchor)Dot(anchor,yellow,3f/256);
            if(mutableJoints&&j.Kind==JointKind.Hinge)
            {
                var axis=V(a.State.Orientation.Rotate(j.LocalAxisA))*.2f;var reference=V(a.State.Orientation.Rotate(j.LocalReferenceA))*.2f;
                Line(pa-axis,pa+axis,new(.15f,.65f,1,1));Line(pa,pa+reference,new(.15f,1,.25f,1));
            }
        }
        if(queries)
        {
            var hits=LabQueries.Observe(world);var cyan=new Vector4(0,1,1,1);var green=new Vector4(.1f,1,.15f,1);var purple=new Vector4(1,.15f,1,1);
            Line(V(LabQueries.RayOrigin),V(LabQueries.RayEnd),cyan,true);
            foreach(var h in hits.Ray.Concat(hits.Cast))
            {var p=V(h.Point);Line(p,p+V(h.Normal)*.35f,cyan,true);if(Project(p) is {} dot)Dot(dot,purple,5f/256);}
            void Circle(Vector3 c,float r,Vector4 color)
            {for(int i=0;i<16;i++){float a=i*MathF.Tau/16,b=(i+1)*MathF.Tau/16;Line(c+new Vector3(MathF.Cos(a)*r,MathF.Sin(a)*r,0),c+new Vector3(MathF.Cos(b)*r,MathF.Sin(b)*r,0),color);}}
            Circle(V(LabQueries.OverlapCenter),.125f,green);Circle(V(LabQueries.CastStart),.125f,purple);
            Circle(V(LabQueries.CastStart+LabQueries.CastTranslation),.125f,purple);Line(V(LabQueries.CastStart),V(LabQueries.CastStart+LabQueries.CastTranslation),purple,true);
        }
        return ui.ToArray();
    }
    internal static string Hud(LabSession s)
    {
        if(s.ProductionControllerEditing)return ProductionControllerHud(s);if(s.ControllerEditing)return ControllerHud(s);var w=s.World;var islands=w.Islands;long depth=w.Contacts.Select(c=>c.PenetrationRaw).DefaultIfEmpty().Max();var diagnostics=w.JointDiagnostics;
        long anchor=diagnostics.Select(j=>j.AnchorErrorRaw).DefaultIfEmpty().Max();int asleep=w.SleepStates.Count(b=>b.IsSleeping);
        if(s.MutableSession is {} mutable)
        {
            if(s.AuthoringEditing)return AuthoringHud(s);
            var dynamicIds=w.Bodies.Where(b=>!b.IsStatic).Select(b=>b.State.Definition.Id).ToHashSet();
            string entities=string.Join("\r\n",mutable.PhysicsBindings.Where(b=>dynamicIds.Contains(b.ColliderId)).Take(4).Select(b=>
            {var e=mutable.Get(b.EntityId);return $"{b.ColliderId} [{e.Handle.Index}:{e.Handle.Generation}] {e.Id}";}));
            string topology=string.Join("\r\n",(s.LastMutableStep?.TopologyEvents??[]).Take(1).Select(e=>$"{e.Physics.Kind}: Collider {e.Physics.Pair.ColliderA}/{e.Physics.Pair.ColliderB}\r\n{e.EntityA} [{e.HandleA.Index}:{e.HandleA.Generation}]") );
            string deleted=s.MutableDeleted is {} token?$"{token.Collider} [{token.Handle.Index}:{token.Handle.Generation}]":"none";
            if(!s.MutableJointEditing)return $"Mutable Body / public ECS Session / 64Hz\r\nTick {w.Tick}/{LabSession.MaximumTicks} | {(s.Paused?"PAUSED":"RUNNING")}\r\nBodies {w.Bodies.Length} / 64 | pending {s.PendingCount}\r\nScore {s.MutableScore} | accepted tape {s.CommandCount}\r\n[slot:g] = ECS slot:generation\r\n{entities}\r\nDeleted {deleted}\r\nStructural Trigger:\r\n{topology}\r\nRIGSES12 / complete PHYLAB12";
            var joints=s.MutableJointBindings;string jointDeleted=s.MutableDeletedJoint is {} jd?$"{jd.Id}:{jd.Generation}":"none";
            string joint=joints.Length==0?"No current Joint":string.Join("\r\n",joints.OrderByDescending(j=>j.Handle.Id).Take(1).Select(j=>$"Joint {j.Handle.Id}:{j.Handle.Generation} {j.Definition.Kind} (ID:generation)\r\nA {j.EntityA} [{j.HandleA.Index}:{j.HandleA.Generation}]\r\nB {j.EntityB} [{j.HandleB.Index}:{j.HandleB.Generation}]"));
            return $"Mutable Body + Joint / public ECS / 64Hz\r\nTick {w.Tick}/{LabSession.MaximumTicks} | {(s.Paused?"PAUSED":"RUNNING")} | pending {s.PendingCount}\r\nBodies {w.Bodies.Length}/64 | Score {s.MutableScore} | tape {s.CommandCount}\r\n[slot:g] = ECS slot:generation\r\n{entities}\r\nDeleted Body {deleted}\r\nJoints {joints.Length}/64 | deleted ID:g {jointDeleted}\r\n{joint}\r\nStructural Trigger:\r\n{topology}\r\nRIGSES13 / complete PHYLAB13";
        }
        if(s.EntitySession is {} entity)
        {
            var ctl=entity.Controller;var state=ctl.State;var pose=entity.GetPose(entity.ControllerEntity);
            string input=entity.PendingInput is {} pending?$"{pending.Input.Translation.XRaw/S:F4}m jump={pending.Input.Jump}":"none";
            string target=entity.PendingKinematicTargets.Length==0?"none":string.Join(",",entity.PendingKinematicTargets.Select(t=>$"{t.Position.XRaw/S:F4}m"));
            string triggers=string.Join("\r\n",(s.LastEntityStep?.TriggerEvents??[]).Take(2).Select(e=>$"{e.Kind}: {e.EntityA.ToString()[^3..]}/{e.EntityB.ToString()[^3..]}"));
            return $"Entity Physics Session / 64Hz\r\nActor {entity.ControllerEntity}\r\nGround {entity.GroundEntity?.ToString()??"none"}\r\nTick {entity.Tick}/{LabSession.MaximumTicks} | {(s.Paused?"PAUSED":"RUNNING")}\r\nPosition {pose.Position.XRaw/S:F3}, {pose.Position.YRaw/S:F3}, {pose.Position.ZRaw/S:F3} m\r\nStepped {state.Stepped} | stage {state.StepProgress is not null}\r\nCarry {state.Carry.XRaw/S:F4} m\r\nPending input {input}\r\nPending floor {target}\r\nTrigger {triggers}\r\nBindings {entity.Bindings.Length} | applied tape {s.CommandCount}\r\nPHYSES10 / UUID input and owned pose";
        }
        if(s.Controller is {} controller)
        {
            var state=controller.State;var p=w.Bodies.Single(b=>b.State.Definition.Id==1).State.Position;
            return $"Capsule controller / slide, step, carry\r\nTick {w.Tick}/{LabSession.MaximumTicks} | {(s.Paused?"PAUSED":"RUNNING")}\r\nPosition {p.XRaw/S:F3}, {p.YRaw/S:F3}, {p.ZRaw/S:F3} m\r\nGround {(state.Grounded?state.GroundId:0)} | normal Y {state.GroundNormal.YRaw/S:F3}\r\nVertical speed {state.VerticalSpeedRaw/S:F3} m/s\r\nStepped {state.Stepped} | max 0.0625 m\r\nCarry {state.Carry.XRaw/S:F4}, {state.Carry.YRaw/S:F4} m\r\nSkin 1/4096 m | terrain phase then walk\r\nQueued jumps {s.PendingCount} | tape {s.CommandCount}\r\nQ32.32 / 64Hz / full controller Save";
        }
        if(s.Scenario==LabScenario.KinematicPlatforms)
            return $"Kinematic / moving floor and joint anchor\r\nTick {w.Tick}/{LabSession.MaximumTicks} | {(s.Paused?"PAUSED":"RUNNING")}\r\nYellow: prescribed infinite-mass bodies\r\nPlatform X {w.Bodies.Single(b=>b.State.Definition.Id==100).State.Position.XRaw/S:F3} m\r\nPlatform Vx {w.Bodies.Single(b=>b.State.Definition.Id==100).State.Velocity.XRaw/S:F3} m/s\r\nAnchor Y {w.Bodies.Single(b=>b.State.Definition.Id==101).State.Position.YRaw/S:F3} m\r\nContacts {w.Contacts.Length} | warm {s.LastStep.WarmContactCount}\r\nJoint error {anchor/S:F6} m\r\nIslands {islands.Length} | sleeping {asleep}\r\nQueued {s.PendingCount} | tape {s.CommandCount}\r\nQ32.32 / 64Hz / fixed orientation";
        if(s.Scenario==LabScenario.QueryTriggers)
        {
            var h=LabQueries.Observe(w);
            string triggerText=string.Join(',',(s.LastStep.TriggerEvents??[]).Select(e=>$"{e.Kind}:{e.Pair.ColliderA}/{e.Pair.ColliderB}"));
            return $"{LabFixtures.Name(s.Scenario)}\r\nTick {w.Tick}/{LabSession.MaximumTicks} | {(s.Paused?"PAUSED":"RUNNING")}\r\nBodies {w.Bodies.Length} | islands {islands.Length} | contacts {w.Contacts.Length}\r\nRay {h.Ray.Length}: {string.Join(',',h.Ray.Select(x=>x.TargetId))}\r\nOverlap {h.Overlap.Length}: {string.Join(',',h.Overlap.Select(x=>x.TargetId))}\r\nCast {h.Cast.Length}: {string.Join(',',h.Cast.Select(x=>x.TargetId))}\r\nActive trigger pairs {w.TriggerPairs.Length}\r\nTrigger {triggerText}\r\nQueued {s.PendingCount} | tape {s.CommandCount}\r\nMeshes {w.Meshes.Length} | triangles {w.Meshes.Sum(m=>m.Mesh.Triangles.Length)}\r\nQ32.32 / 64Hz / float display only";
        }
        return $"{LabFixtures.Name(s.Scenario)}\r\nTick {w.Tick}/{LabSession.MaximumTicks} | {(s.Paused?"PAUSED":"RUNNING")} | queued {s.PendingCount} | tape {s.CommandCount}\r\nBodies {w.Bodies.Length} | islands {islands.Length} | sleeping {asleep} | contacts {w.Contacts.Length}\r\nMeshes {w.Meshes.Length} | triangles {w.Meshes.Sum(m=>m.Mesh.Triangles.Length)} | BVH nodes {w.Meshes.Sum(m=>m.Mesh.BvhNodeCount)}\r\nPenetration {depth/S:F6} m | joint anchor {anchor/S:F6} m\r\nCCD impacts {s.LastStep.ContinuousImpactCount} | warm {s.LastStep.WarmContactCount}\r\nIsland: {string.Join("  ",islands.Select(i=>$"{i.Id}:{string.Join(',',i.BodyIds)} {(i.IsSleeping?"sleep":"awake")}"))}\r\nFixed Q32.32 / 64 ticks per second / float display only\r\nVulkan Color readback -> Win32; GPU direct Present is outside this Lab.";
    }
    private static string AuthoringHud(LabSession s)
    {
        if(s.ControllerEditing)return ControllerHud(s);var w=s.World;var session=s.MutableSession!;var selected=s.AuthoringSelection;
        string selection="Selection: none",definition="Select Body or Terrain to inspect its current lifetime.";
        if(selected is {} a)
        {
            selection=$"Selected Collider {a.Collider} [{a.Handle.Index}:{a.Handle.Generation}]\r\n{a.Entity}";
            if(a.Kind==1)
            {
                var d=s.MutableGame.BodyDefinition(a.Entity);var body=w.Bodies.Single(b=>b.State.Definition.Id==a.Collider);
                var inertia=RigidShapeMassProperties.BodyInertia(body);
                definition=$"{d.Kind} | massRaw {d.MassRaw}\r\nDimensionsRaw {d.Dimensions.XRaw},{d.Dimensions.YRaw},{d.Dimensions.ZRaw}\r\nInertiaRaw {inertia.M11Raw},{inertia.M22Raw},{inertia.M33Raw}";
            }
            else if(a.Kind==2)
            {var plane=w.Planes.Single(p=>p.Id==a.Collider);definition=$"Plane: infinite physics / finite display half 2m\r\nNormalRaw {plane.Normal.XRaw},{plane.Normal.YRaw},{plane.Normal.ZRaw}\r\nOffsetRaw {plane.OffsetRaw}";}
            else
            {var mesh=w.Meshes.Single(m=>m.Id==a.Collider);string hash=mesh.Mesh.AssetHash;definition=$"Mesh {mesh.Mesh.Triangles.Length} triangles / {mesh.Mesh.Sidedness}\r\nCookHash {hash[..32]}\r\n{hash[32..]}\r\nPositionRaw {mesh.Position.XRaw},{mesh.Position.YRaw},{mesh.Position.ZRaw}";}
        }
        string roots=string.Join("\r\n",session.PhysicsBindings.Where(b=>!MutableScene.IsPinned(b.EntityId)).Take(2).Select(b=>{var e=session.Get(b.EntityId);return $"{b.ColliderId} [{e.Handle.Index}:{e.Handle.Generation}] {e.Id}";}));
        string deleted=s.DeletedTerrain is {} t?$"Terrain deleted {t.ColliderId} [{t.Handle.Index}:{t.Handle.Generation}]":"Terrain deleted: none";
        var joints=s.MutableJointBindings.OrderByDescending(j=>j.Handle.Id).ToArray();var joint=joints.FirstOrDefault();
        string jointText=joints.Length==0?"Joint: none":$"Joint {joint.Handle.Id}:{joint.Handle.Generation} {joint.Definition.Kind}\r\nA {joint.EntityA} [{joint.HandleA.Index}:{joint.HandleA.Generation}]\r\nB {joint.EntityB} [{joint.HandleB.Index}:{joint.HandleB.Generation}]";
        var triggers=s.LastMutableStep?.TopologyEvents??[];var e=triggers.FirstOrDefault();string topology=triggers.Length>0?$"Structural Trigger {e.Physics.Kind}: {e.Physics.Pair.ColliderA}/{e.Physics.Pair.ColliderB}\r\nA {e.EntityA} [{e.HandleA.Index}:{e.HandleA.Generation}]\r\nB {e.EntityB} [{e.HandleB.Index}:{e.HandleB.Generation}]":"Structural Trigger: none";
        return $"Mutable Authoring / public ECS / 64Hz\r\nTick {w.Tick}/{LabSession.MaximumTicks} | {(s.Paused?"PAUSED":"RUNNING")} | pending {s.PendingCount}\r\nBodies {w.Bodies.Length}/64 | Plane {w.Planes.Length}/16 | Mesh {w.Meshes.Length}/16\r\n[slot:g] = ECS slot:generation\r\n{selection}\r\n{definition}\r\n{roots}\r\n{deleted}\r\n{jointText}\r\n{topology}\r\nScore {s.MutableScore} | tape {s.CommandCount}\r\nRIGSES14 / MUTGAME3 / complete PHYLAB14";
    }
    private static Quaternion FromY(Vector3 n)
    {float dot=Vector3.Dot(Vector3.UnitY,n);if(dot> .999999f)return Quaternion.Identity;if(dot<-.999999f)return Quaternion.CreateFromAxisAngle(Vector3.UnitX,MathF.PI);return Quaternion.Normalize(new Quaternion(Vector3.Cross(Vector3.UnitY,n),1+dot));}
    private static ForwardMaterial Material(string id,Vector3 c)
    {Vector3[] value=[c];var raw=Encoding.UTF8.GetBytes(id).Concat(MemoryMarshal.AsBytes(value.AsSpan()).ToArray()).ToArray();return new("physics-lab/"+id,new(c,1),.05f,.7f,[255,255,255,255],Convert.ToHexStringLower(SHA256.HashData(raw)),"Engine.Physics.Lab.LabView.Material");}
    internal static string Hash(string text)=>Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    private static ForwardMesh TerrainMesh(RigidStaticMesh mesh)
    {
        var vertices=new List<ForwardVertex>();var indices=new List<uint>();
        foreach(var triangle in mesh.Triangles)
        {
            var a=V(triangle.A);var b=V(triangle.B);var c=V(triangle.C);var normal=Vector3.Normalize(Vector3.Cross(b-a,c-a));
            foreach(var point in new[]{a,b,c}) { indices.Add((uint)vertices.Count); vertices.Add(new(point,normal,new(point.X,point.Z))); }
        }
        var v=vertices.ToArray();var ix=indices.ToArray();var bytes=MemoryMarshal.AsBytes(v.AsSpan()).ToArray().Concat(MemoryMarshal.AsBytes(ix.AsSpan()).ToArray()).ToArray();
        return new("physics-lab/terrain/"+mesh.AssetHash,v,ix,Convert.ToHexStringLower(SHA256.HashData(bytes)),"RigidStaticMesh/"+mesh.AssetHash);
    }
    private static ForwardMesh Capsule(long radius,long half)
    {
        const int rings=16,columns=24;float r=(float)(radius/S),h=(float)(half/S);var vertices=new List<ForwardVertex>();var indices=new List<uint>();
        // Two hemisphere equators are separated by the straight segment, preserving actual shape dimensions.
        for(int row=0;row<=rings+1;row++)
        {
            int ring=row<=rings/2?row:row-1;float phi=MathF.PI*ring/rings;float center=row<=rings/2?h:-h;
            for(int col=0;col<=columns;col++){float theta=2*MathF.PI*col/columns;var normal=new Vector3(MathF.Sin(phi)*MathF.Cos(theta),MathF.Cos(phi),MathF.Sin(phi)*MathF.Sin(theta));vertices.Add(new(normal*r+new Vector3(0,center,0),normal,new((float)col/columns,(float)row/(rings+1))));}
        }
        for(uint row=0;row<rings+1;row++)for(uint col=0;col<columns;col++){uint a=row*(columns+1)+col,b=a+columns+1;indices.AddRange([a,b,a+1,a+1,b,b+1]);}
        var v=vertices.ToArray();var ix=indices.ToArray();var bytes=MemoryMarshal.AsBytes(v.AsSpan()).ToArray().Concat(MemoryMarshal.AsBytes(ix.AsSpan()).ToArray()).ToArray();
        return new($"physics-lab/capsule/{radius}/{half}",v,ix,Convert.ToHexStringLower(SHA256.HashData(bytes)),"Engine.Physics.Lab.LabView.Capsule");
    }
}
