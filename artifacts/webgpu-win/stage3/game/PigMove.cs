using Engine.Simulation.Fast;
using static GuineaHerd.Tuning;
using static Engine.Numerics.Deterministic.SoftMath;

namespace GuineaHerd;

sealed class PigMove(Pigs p, Grid grid, Positions shape, Home[] homes) : IFastSystem
{
    readonly Climb climb=new(shape);
    readonly float[] lengths=BodyLengths(homes.Length);

    // First of the same four draws as herd.ts, including the per-animal scale.
    static float[] BodyLengths(int count)
    {
        var values=new float[count];
        uint state=351;
        for(int i=0;i<count;i++)
        {
            for(int k=0;k<4;k++)
            {
                state=unchecked(state*1664525u+1013904223u);
                if(k==0) values[i]=Length*(.88f+.24f*(state/4294967296f));
            }
        }
        return values;
    }

    // A bounded correction to the ground route, never to the assigned spot.
    void MakeRoom(int i,ReadOnlySpan<float> x,ReadOnlySpan<float> z,ref float px,ref float pz)
    {
        int cell=Grid.CellAt(x[i],z[i]), budget=24;
        float sx=0,sz=0;
        for(int row=cell-Grid.Side;row<=cell+Grid.Side && budget>0;row+=Grid.Side)
        for(int a=row-1;a<=row+1 && budget>0;a++)
        for(int link=grid.Heads[a];link!=0 && budget>0;link=grid.Next[link-1])
        {
            budget--;
            int j=link-1;
            float dx=x[i]-x[j], dz=z[i]-z[j], d=dx*dx+dz*dz;
            if(d<=0 || d>=Separation*Separation) continue;
            float force=.26f*(Separation/Sqrt(d)-1);
            sx+=dx*force; sz+=dz*force;
        }
        float scale=.07f/Max(.07f,Sqrt(sx*sx+sz*sz));
        px=Bound(px+sx*scale); pz=Bound(pz+sz*scale);
    }

    public void Run(in FastChunk c)
    {
        var x = c.Read(p.X); var y = c.Read(p.Y); var z = c.Read(p.Z);
        var vx = c.Read(p.Vx); var vz = c.Read(p.Vz);
        var ax = c.Read(p.Ax); var az = c.Read(p.Az);
        var dx = c.Read(p.Dx); var dz = c.Read(p.Dz);
        var hx = c.Read(p.HomeX); var hz = c.Read(p.HomeZ);
        var fx = c.Read(p.FromX); var fy = c.Read(p.FromY); var fz = c.Read(p.FromZ);
        var phase = c.Read(p.Phase); var slot = c.Read(p.Slot);
        var ox = c.Write(p.X); var oy = c.Write(p.Y); var oz = c.Write(p.Z);
        var ovx = c.Write(p.Vx); var ovz = c.Write(p.Vz);
        var odx = c.Write(p.Dx); var odz = c.Write(p.Dz);
        var ofx = c.Write(p.FromX); var ofy = c.Write(p.FromY); var ofz = c.Write(p.FromZ);
        var os = c.Write(p.Slot); var hidden = c.Write(p.Hidden); var packed = c.Write(p.Packed);
        var op = c.Write(p.Phase); var gait = c.Write(p.Gait); var pitch=c.Write(p.Pitch);
        var f = grid.Now;
        for (int k = 0; k < c.Count; k++)
        {
            int i = c.Start + k;
            int j = os[k] = grid.Slot(i,slot[i]);
            hidden[k] = packed[k] = pitch[k] = 0;
            float speed;
            if (j < 0 && f.State != Mode.Burst)
            {
                float u = ovx[k] = vx[i]+ax[i]*Dt, v = ovz[k] = vz[i]+az[i]*Dt;
                ox[k] = Bound(x[i]+u*Dt); oz[k] = Bound(z[i]+v*Dt);
                oy[k] = 0;
                speed = Sqrt(u*u+v*v);
                if(speed>.08f)
                {
                    float bias=.05f*(Noise(i+4761)-.5f);
                    odx[k]=(u+v*bias)/speed; odz[k]=(v-u*bias)/speed;
                }
                else
                {
                    odx[k]=dx[i]+.13f*(homes[i].Dx-dx[i]);
                    odz[k]=dz[i]+.13f*(homes[i].Dz-dz[i]);
                }
            }
            else
            {
                float a = fx[i], b = fy[i], d = fz[i];
                if (f.Age == 1 && f.State != Mode.Giant)
                {
                    a = ofx[k] = x[i] - (f.X-f.StepX);
                    b = ofy[k] = y[i];
                    d = ofz[k] = z[i] - (f.Z-f.StepZ);
                }

                ovx[k] = f.ShiftX*Hz; ovz[k] = f.ShiftZ*Hz;
                float turn=-1;
                if (f.State == Mode.Burst)
                {
                    float landing=31+56*Noise(i+71823);
                    float t=Min(1,f.Age/landing), arc=4*t*(1-t);
                    float run=(BurstTicks-f.Age)/(BurstTicks-landing);
                    float q=f.Age<landing ? t*(1.82f-.89f*t) : 1-.07f*run*run;
                    float drift=(Noise(i+4223)-.5f)*arc;
                    float u=f.HomeX+hx[i]-f.X-a, v=f.HomeZ+hz[i]-f.Z-d;
                    float jump=j<0?.12f+.48f*Noise(i):.4f+2.6f*Noise(i);
                    float reach=j<0 ? 1.8f : 0;
                    ox[k]=Bound(f.X+a+q*u+drift*(.54f*v+reach));
                    oz[k]=Bound(f.Z+d+q*v+drift*(-.54f*u+reach*homes[i].Dz));
                    oy[k]=b*(1-t)+arc*jump;
                }
                else if (f.State == Mode.Giant || f.Age>=climb.Finish(j))
                {
                    var s = shape.Spots[j];
                    grid.Target(s,out ox[k],out oy[k],out oz[k]);
                    hidden[k] = s.Depth > 2*shape.Layer ? 1 : 0;
                    packed[k] = s.Frame | s.Part;
                }
                else
                {
                    climb.Approach(i,j,grid,a,b,d,out ox[k],out oy[k],out oz[k],out packed[k],out turn,out bool running);
                    if(running && y[i]<Height) MakeRoom(i,x,z,ref ox[k],ref oz[k]);
                }
                float ux=ox[k]-x[i], uz=oz[k]-z[i], rise=oy[k]-y[i];
                float len=Sqrt(ux*ux+uz*uz);
                speed=Hz*Sqrt(len*len+rise*rise);
                float nose=f.State==Mode.Burst ? 4 : 1;
                if(oy[k]>0 && packed[k]<1)
                    pitch[k]=Clamp(nose*rise/(len+.045f),-.62f,.85f);
                if(turn>=0)
                {
                    float inv=1/Max(.001f,Sqrt(a*a+d*d));
                    odx[k]=dx[i]+.45f*turn*(-a*inv-dx[i]);
                    odz[k]=dz[i]+.45f*turn*(-d*inv-dz[i]);
                }
                else
                {
                    odx[k]=len>.001f?ux/len:dx[i]; odz[k]=len>.001f?uz/len:dz[i];
                }
            }
            // Distance per cycle in body lengths. Fast transfers over the meadow
            // are airborne bounds, below Nyquist for cyclic bridge interpolation.
            float rate=speed/lengths[i];
            float period=Min(1.64f,.42f+.078f*rate);
            gait[k]=rate;
            float next=phase[i]+Dt*Min(rate/period,12);
            op[k]=next>=1?next-1:next;
        }
    }
}
