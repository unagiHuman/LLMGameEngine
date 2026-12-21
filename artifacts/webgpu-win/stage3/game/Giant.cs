using Engine.Simulation.Fast;
using static GuineaHerd.Tuning;
using static Engine.Numerics.Deterministic.SoftMath;

namespace GuineaHerd;

// Computed before sensing, committed after movement.
readonly record struct Frame(Mode State, int Age, float X, float Z, float Dx, float Dz,
    float StepX, float StepZ, float HomeX, float HomeZ, float ShiftX, float ShiftZ,
    float Turn, float Shadow)
{
    public bool Assign => State == Mode.Gathering && Age == 1;
    public const int FirstSupport=34;
    public bool Stepping => State==Mode.Giant || (State==Mode.Gathering && Age>=FirstSupport);
    public const float MaxTurn = 150 * (Pi/180) * Dt;

    // Radians per tick. Only the braking region needs an angle. For the last
    // ~23 degrees asin(cross) is accurate to better than .001 degrees here.
    static float Steer(float dot,float cross,float previous,bool drive)
    {
        const float acceleration = 500 * (Pi/180) * Dt * Dt;
        float wanted=0;
        if (drive)
        {
            float sign=cross<0 ? -1 : 1;
            if (dot<0 && Abs(cross)<.000001f) sign=previous<0 ? -1 : 1;
            wanted=sign*MaxTurn;
            if (dot>0 && Abs(cross)<.4f)
            {
                if (Abs(cross)<.0000001f) cross=0;
                float u=cross*cross;
                float angle=Abs(cross)*(1+u*(1f/6+u*(.075f+u*(5f/112+u*.03038f))));
                // Split the remaining angle over n ticks of constant deceleration.
                int n=1;
                while (angle>acceleration*n*(n+1)*.5f) n++;
                wanted=sign*Min(MaxTurn,angle/n+acceleration*(n-1)*.5f);
            }
        }
        return Clamp(wanted,previous-acceleration,previous+acceleration);
    }

    public static Frame Predict(in FastSystemContext c, Boss b, float size, float radius)
    {
        var state = (Mode)(int)c.Read(b.State)[0];
        int age = c.Read(b.Age)[0];
        if (c.Read(b.Toggle)[0] != 0)
        {
            state = state is Mode.Gathering or Mode.Giant ? Mode.Burst : Mode.Gathering;
            age = 0;
        }
        age++;
        if (state == Mode.Gathering && age >= GatherTicks) { state = Mode.Giant; age = 0; }
        if (state == Mode.Burst && age >= BurstTicks) { state = Mode.Scatter; age = 0; }

        float ix = c.Read(b.InputX)[0], iz = c.Read(b.InputZ)[0];
        float dx = c.Read(b.Dx)[0], dz = c.Read(b.Dz)[0];
        bool drive=ix!=0 || iz!=0;
        float turn=Steer(dx*ix+dz*iz,dz*ix-dx*iz,c.Read(b.Turn)[0],drive);
        SinCos(turn,out float sn,out float cs);
        (dx,dz)=(dx*cs+dz*sn,dz*cs-dx*sn);
        float inv=1/Sqrt(dx*dx+dz*dz);
        dx*=inv; dz*=inv;
        float alignment=Clamp(dx*ix+dz*iz,0,1);
        float step=drive ? (state==Mode.Giant ? Run : Walk)*Dt*(.08f+.92f*alignment*alignment) : 0;
        float x0 = c.Read(b.X)[0], z0 = c.Read(b.Z)[0];
        float limit = Edge - GiantLength * size * .55f;
        // Stop at the first edge along the heading, without sliding along it.
        if (Abs(x0+dx*step)>limit && dx!=0) step=Max(0,((dx>0?limit:-limit)-x0)/dx);
        if (Abs(z0+dz*step)>limit && dz!=0) step=Max(0,((dz>0?limit:-limit)-z0)/dz);
        float x=x0+dx*step, z=z0+dz*step;
        float inner = Edge - radius;
        float hx = Clamp(x,-inner,inner), hz = Clamp(z,-inner,inner);
        float shade=Max(0,c.Read(b.Shadow)[0]-1f/13);
        // First supports arrive around tick 37. Preserve partial coverage on cancellation.
        float growth=Clamp((age-FirstSupport)/(float)(GatherTicks-FirstSupport),0,1);
        shade=state==Mode.Giant ? 1 : state==Mode.Gathering ? Max(growth,shade) : shade;
        return new(state,age,x,z,dx,dz,x-x0,z-z0,hx,hz,
            hx-Clamp(x0,-inner,inner),hz-Clamp(z0,-inner,inner),turn,shade);
    }
}

// Sole centres and yaw in the moving frame, in metres at 10k.
// Scratch is rebuilt solely from saved columns, even on the first tick after load.
sealed class Foot(FastTableBuilder t, int i)
{
    public readonly FastColumn<float> X=t.Float($"footX{i}"), Y=t.Float($"footY{i}"),
        Z=t.Float($"footZ{i}"), Angle=t.Float($"footYaw{i}");
    readonly float side=(i<2?1:-1)*((i&1)==0?1.09f:.82f), axis=(i&1)==0?-1.785f:1.41f;
    float x,y,z,yaw,sin,cos;
    public static int Index(Spot s) => (s.Z>0?1:0)+(s.X<0?2:0);

    public void Prepare(in FastSystemContext c,in Frame f,float size,float phase,float delta,float advance,float distance)
    {
        x=side; y=0; z=axis; yaw=0;
        if (f.State==Mode.Burst && f.Shadow>0)
        {
            x=c.Read(X)[0]; y=c.Read(Y)[0]; z=c.Read(Z)[0];
        }
        if (f.Stepping)
        {
            // Invert this tick's body motion. All toes share this rigid transform.
            SinCos(f.Turn,out float sn,out float cs);
            float a=c.Read(X)[0], b=c.Read(Z)[0];
            x=a*cs-b*sn-(f.StepX*f.Dz-f.StepZ*f.Dx)/size;
            z=b*cs+a*sn-distance;
            yaw=c.Read(Angle)[0]-f.Turn;
            float beat=phase-i*.25f;
            if (beat>=1) beat-=1;
            if (advance==0) y=Max(0,c.Read(Y)[0]-.0565f);
            else if (beat>=0 && beat-delta<.25f)
            {
                // Smooth the swing quarter, including a touchdown between ticks.
                float u=Min(1,4*beat), v=Max(0,4*(beat-delta));
                float blend=u==1 ? 1 : 1-(1-u)*(1-u)*(1+2*u)/((1-v)*(1-v)*(1+2*v));
                // Predict the arc to mid-stance. Use half strides for the
                // initial liftoffs, so the last foot need not overextend.
                float span=.625f-beat;
                float ahead=(span-.5f*Clamp(1-phase,0,span))/advance;
                float angle=f.Turn*ahead;
                SinCos(angle,out sn,out cs);
                float arc=distance*ahead;
                x+=blend*(side*cs+axis*sn+arc*.5f*sn-x);
                z+=blend*(axis*cs-side*sn+arc*(.5f+.5f*cs)-z);
                yaw+=blend*(angle-yaw);
                float lift=u==1 ? 0 : Sin(Pi*u);
                y=.226f*lift*lift;
            }
        }
        SinCos(yaw,out sin,out cos);
    }

    public void Commit(in FastChunk c)
    {
        c.Write(X)[0]=x; c.Write(Y)[0]=y; c.Write(Z)[0]=z; c.Write(Angle)[0]=yaw;
    }

    public void Pose(Spot s,float size,ref float a,ref float h,ref float b)
    {
        float w=s.Part==6 ? 1 : Clamp((1.37f-(s.Y+.06f)/size)/1.12f,0,1);
        float u=s.X-side*size,v=s.Z-axis*size;
        a+=w*(x*size+u*cos+v*sin-a);
        b+=w*(z*size+v*cos-u*sin-b);
        h+=size*y*w;
    }
}

sealed class Giant(Boss b, Grid grid) : IFastSystem
{
    public void Run(in FastChunk c)
    {
        var f = grid.Now;
        c.Write(b.State)[0] = (float)f.State; c.Write(b.Age)[0] = f.Age;
        c.Write(b.X)[0] = f.X; c.Write(b.Z)[0] = f.Z;
        c.Write(b.Dx)[0] = f.Dx; c.Write(b.Dz)[0] = f.Dz;
        c.Write(b.Turn)[0]=f.Turn; c.Write(b.Shadow)[0]=f.Shadow;
        c.Write(b.Phase)[0]=grid.Phase;
        foreach (var foot in b.Feet) foot.Commit(in c);
    }
}
