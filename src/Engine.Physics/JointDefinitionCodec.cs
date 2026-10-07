using System.Security.Cryptography;
using System.Text;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

/// <summary>Canonical, independently bounded immutable Joint descriptor. Bodies are resolved by the owning World.</summary>
public static class JointDefinitionCodec
{
    public const int MaximumBytes = 4096;
    public const string ContractId = "physics-joint-definition28-fixed-distance-slider-implicit-spring-sixdof-canonical-q32.32-v1";
    private static byte[] Fingerprint => SHA256.HashData(Encoding.UTF8.GetBytes(ContractId));
    public static void Validate(JointDefinition d)
    {
        const long s=Fix64.Scale;
        var a=new ContactBody(new(new(d.BodyA,RigidShape.Sphere,s,new(s/8,0,0)),default,default,PhysicsQuaternion.Identity,default));
        var b=new ContactBody(new(new(d.BodyB,RigidShape.Sphere,s,new(s/8,0,0)),default,default,PhysicsQuaternion.Identity,default));
        RigidJointSolver.Validate(d,a,b);
    }
    public static byte[] Save(JointDefinition d)
    {
        Validate(d);using var stream=new MemoryStream();using var w=new BinaryWriter(stream,Encoding.UTF8,true);
        w.Write("PHYDEF28"u8);w.Write(28u);w.Write(Fingerprint);
        w.Write(d.Id);w.Write((uint)d.Kind);w.Write(d.BodyA);w.Write(d.BodyB);
        Vector(w,d.LocalAnchorA);Vector(w,d.LocalAnchorB);Vector(w,d.LocalAxisA);Vector(w,d.LocalAxisB);Vector(w,d.LocalReferenceA);Vector(w,d.LocalReferenceB);
        w.Write(d.LowerAngleRaw);w.Write(d.UpperAngleRaw);w.Write(d.MotorSpeedRaw);w.Write(d.MaximumMotorTorqueRaw);w.Write(d.LimitEnabled);w.Write(d.MotorEnabled);
        w.Write(d.Advanced.HasValue);
        if(d.Advanced is { } advanced)
        {
            Quaternion(w,advanced.LocalFrameA);Quaternion(w,advanced.LocalFrameB);w.Write(advanced.RestLengthRaw);
            foreach(var x in advanced.Axes)
            {w.Write((uint)x.Motion);w.Write(x.LowerRaw);w.Write(x.UpperRaw);w.Write(x.DriveEnabled);w.Write(x.TargetPositionRaw);w.Write(x.TargetVelocityRaw);w.Write(x.SpringRaw);w.Write(x.DampingRaw);w.Write(x.MaximumForceRaw);}
        }
        w.Flush();var payload=stream.ToArray();if(payload.Length+32>MaximumBytes)throw new RigidBodyException("JOINT_DESCRIPTOR_LENGTH");
        return [..payload,..SHA256.HashData(payload)];
    }
    public static JointDefinition Load(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length<44+195+32 || bytes.Length>MaximumBytes)throw new RigidBodyException("JOINT_DESCRIPTOR_LENGTH");
        if(!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..]))throw new RigidBodyException("JOINT_DESCRIPTOR_HASH");
        try
        {
            using var stream=new MemoryStream(bytes[..^32].ToArray(),false);using var r=new BinaryReader(stream,Encoding.UTF8,true);
            if(!r.ReadBytes(8).AsSpan().SequenceEqual("PHYDEF28"u8)||r.ReadUInt32()!=28||!r.ReadBytes(32).AsSpan().SequenceEqual(Fingerprint))throw new RigidBodyException("JOINT_DESCRIPTOR_FORMAT");
            var d=new JointDefinition(r.ReadUInt32(),(JointKind)r.ReadUInt32(),r.ReadUInt32(),r.ReadUInt32(),Vector(r),Vector(r),Vector(r),Vector(r),Vector(r),Vector(r),r.ReadInt64(),r.ReadInt64(),r.ReadInt64(),r.ReadInt64(),Flag(r),Flag(r));
            if(Flag(r))
            {
                var a=Quaternion(r);var b=Quaternion(r);long length=r.ReadInt64();var axes=new JointAxisSettings[6];
                for(int i=0;i<axes.Length;i++)axes[i]=new((JointAxisMotion)r.ReadUInt32(),r.ReadInt64(),r.ReadInt64(),Flag(r),r.ReadInt64(),r.ReadInt64(),r.ReadInt64(),r.ReadInt64(),r.ReadInt64());
                d=d with{Advanced=new(a,b,length,axes[0],axes[1],axes[2],axes[3],axes[4],axes[5])};
            }
            if(stream.Position!=stream.Length)throw new RigidBodyException("JOINT_DESCRIPTOR_FORMAT");Validate(d);
            if(!Save(d).AsSpan().SequenceEqual(bytes))throw new RigidBodyException("JOINT_DESCRIPTOR_CANONICAL");return d;
        }
        catch(EndOfStreamException){throw new RigidBodyException("JOINT_DESCRIPTOR_FORMAT");}
    }
    private static void Vector(BinaryWriter w,PhysicsVector3 v){w.Write(v.XRaw);w.Write(v.YRaw);w.Write(v.ZRaw);}
    private static PhysicsVector3 Vector(BinaryReader r)=>new(r.ReadInt64(),r.ReadInt64(),r.ReadInt64());
    private static void Quaternion(BinaryWriter w,PhysicsQuaternion q){w.Write(q.XRaw);w.Write(q.YRaw);w.Write(q.ZRaw);w.Write(q.WRaw);}
    private static PhysicsQuaternion Quaternion(BinaryReader r)=>new(r.ReadInt64(),r.ReadInt64(),r.ReadInt64(),r.ReadInt64());
    private static bool Flag(BinaryReader r)=>r.ReadByte() switch{0=>false,1=>true,_=>throw new RigidBodyException("JOINT_DESCRIPTOR_FLAG")};
}
