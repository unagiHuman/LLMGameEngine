using static Engine.Numerics.Deterministic.SoftMath;
using static GuineaHerd.Tuning;

namespace GuineaHerd;

readonly record struct Axis(float X,float Y,float Z)
{
    public static Axis operator +(Axis a,Axis b) => new(a.X+b.X,a.Y+b.Y,a.Z+b.Z);
    public static Axis operator -(Axis a,Axis b) => new(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
    public static Axis operator *(Axis a,float b) => new(a.X*b,a.Y*b,a.Z*b);
    public float Dot(Axis b) => X*b.X+Y*b.Y+Z*b.Z;
    public Axis Cross(Axis b) => new(Y*b.Z-Z*b.Y,Z*b.X-X*b.Z,X*b.Y-Y*b.X);
    public Axis Unit() => this*(1/Sqrt(Max(.00000001f,Dot(this))));
}

// Use the existing Current float for the settled pose. All 24 bits are exactly representable.
// Low four bits: part. Next fourteen: octahedral unit normal. Top six: turn.
static class Pose
{
    static float Fold(float a,float b) => (1-Abs(b))*(a<0 ? -1 : 1);
    public static int Normal(Axis n)
    {
        float d=1/Max(.00001f,Abs(n.X)+Abs(n.Y)+Abs(n.Z));
        float x=n.X*d, y=n.Y*d;
        if (n.Z<0) (x,y)=(Fold(x,y),Fold(y,x));
        return ((int)(64+63.5f*x) | (int)(64+63.5f*y)<<7)<<4;
    }
    public static Axis Up(int code)
    {
        float x=((code>>4)&127)/63.5f-1, y=((code>>11)&127)/63.5f-1;
        float z=1-Abs(x)-Abs(y);
        if (z<0) (x,y)=(Fold(x,y),Fold(y,x));
        return new Axis(x,y,z).Unit();
    }
    public static Axis Forward(Axis n,int turn)
    {
        var side=new Axis(n.Y,-n.X,0).Unit();
        SinCos((turn-31.5f)*(Pi/126),out float s,out float c);
        return side.Cross(n)*c+side*s;
    }
}

// Sample the outer coat independently from the closed, tightly spaced lining.
sealed class Surface
{
    readonly record struct Body(Axis Centre,Axis Up,Axis Forward,float Scale)
    {
        // Half span along the line of centres, using the oriented body ellipsoid.
        public float Span(Axis delta,float d2)
        {
            float h=delta.Dot(Up), l=delta.Dot(Forward);
            return .5f*Scale*Sqrt(Width*Width*d2+(Length*Length-Width*Width)*l*l+
                (Height*Height-Width*Width)*h*h);
        }
    }
    readonly int[] heads=new int[65536], next;
    readonly Body[] placed;
    readonly Spot[] spots;
    readonly float bodyScale, size;
    const float CellSize=.36f;
    static int Hash(int x,int y,int z) => unchecked((73856093*x ^ 19349663*y ^ 83492791*z)&65535);
    static Axis Centre(Spot p) => new(p.X,p.Y+Height/2,p.Z);
    static Spot At(Spot p,Axis v) => p with { X=v.X,Y=v.Y-Height/2,Z=v.Z };
    static int Cell(float x) => (int)(x/CellSize+8192);

    // Shared with the page so the spacing and displayed dimensions always agree.
    public static float[] Scales(float size)
    {
        float body=1.10f+.36f*Clamp((size-1)/1.154435f,0,1);
        return [0,body,.79f,.52f,Min(.84f,.30f*size),.43f,.69f*size,0,0,0,0,body,.76f*body,.52f*body,body,.41f];
    }

    public Surface(Spot[] source,float size,float layer)
    {
        spots=source; this.size=size;
        next=new int[spots.Length];
        placed=new Body[spots.Length];
        var candidates=new List<int>[7];
        for (int i=1;i<=6;i++) candidates[i]=[];
        int spare=spots.Length-1;
        int Borrow(int colour)
        {
            while (spare>=0 && spots[spare].Depth>2*layer)
            {
                int j=spare--;
                if (spots[j].Coat==colour) return j;
            }
            return -1;
        }
        float shrink=1-.10f/size;
        var centre=new Axis(0,1.5f*size,0);
        // Keep the dark support inside the visible eye rim.
        Axis eye=default;
        int eyeCount=0;
        foreach (Spot q in spots)
            if (q.Part==3 && q.X>0) { eye+=Centre(q); eyeCount++; }
        if (eyeCount>0) eye=eye*(1f/eyeCount);
        for (int i=0;i<spots.Length;i++)
        {
            Spot p=spots[i];
            if (p.Depth>layer) continue;
            // Dedicated rows must not be scattered by the coat spacing pass.
            if (p.Part is 5 or 6 or 14 or 15)
            {
                int turn=p.Part==14 ? 13+(int)(Noise(i+72)*38) : 29+(int)(Noise(i+72)*6);
                spots[i]=p with { Frame=p.Frame|(turn<<18) };
                continue;
            }
            Axis v=Centre(p), up=Pose.Up(p.Frame);
            if (p.Depth==0 && p.Part<=3)
            {
                // Affine contraction cannot increase the covering radius of any triangle.
                Axis inset=p.Part==1 ? new Axis(v.X*(1-.219f/(1.95f*size)),
                    centre.Y+(v.Y-centre.Y)*(1-.219f/centre.Y),v.Z*(1-.219f/(3.15f*size)))
                    : v-up*(p.Part==2 ? .035f : .026f);
                if (p.Part==3)
                {
                    Axis origin=eye with { X=p.X<0 ? -eye.X : eye.X };
                    inset=inset+(origin-v)*(.073f/size/.152f);
                }
                spots[i]=At(p,inset) with { Part=p.Part+6,Depth=layer };
                if (p.Part==3)
                {
                    // Keep the black disk even beneath the white glint.
                    int j=Borrow(Positions.Black);
                    if (j>=0)
                    {
                        spots[j]=p with { Depth=layer*1.5f };
                        candidates[3].Add(j);
                    }
                }
                continue;
            }
            if (p.Depth>0)
            {
                v=p.Part==1 ? centre+(v-centre)*(1/shrink) : v+new Axis(p.X>0 ? .095f : -.095f,0,0);
                spots[i]=At(p,v);
            }
            candidates[p.Part].Add(i);
        }
        var scales=Scales(size);
        bodyScale=scales[1];
        var anchors=candidates[1].ConvertAll(i=>spots[i]);
        // Reserve small features before filling the shoulders and cheeks.
        foreach (int part in new[]{4,3,2,1})
        {
            var ids=candidates[part];
            for (int j=ids.Count-1;j>0;j--)
            {
                int k=(int)(Noise(j+8234)*(j+1));
                (ids[j],ids[k])=(ids[k],ids[j]);
            }
            float factor=scales[part];
            int passes=part==1 ? 16 : 8;
            for (int pass=0;pass<passes;pass++)
            foreach (int i in ids)
            {
                if (placed[i].Scale>0) continue;
                if (TryPlace(i,spots[i],pass,factor,part==1 && pass>=4 ? 11 : part,i)) continue;
                if (pass==passes-1)
                {
                    // Surplus animals sit well inside the body and still take part in the burst.
                    spots[i]=At(spots[i],centre+(Centre(spots[i])-centre)*(.42f+.18f*Noise(i+321)))
                        with { Depth=.45f*size, Eye=false };
                }
            }
        }
        // Probe gaps in tangent space. Spend a spare of the matching colour only
        // where its head or back has a clear path out between neighbouring animals.
        var pool=new Stack<int>[] { new(),new(),new(),new() };
        for (int i=spots.Length-1;i>=0;i--)
            if (spots[i].Depth>2*layer) pool[spots[i].Coat].Push(i);
        for (int pass=0;pass<48;pass++)
        for (int j=0;j<anchors.Count;j++)
        {
            Spot p=anchors[j];
            var available=pool[p.Coat];
            if (available.Count==0) continue;
            int i=available.Peek();
            int role=pass<14 ? 12 : 13;
            if (TryPlace(i,p,pass+16,scales[role],role,j)) available.Pop();
        }
        for (int i=0;i<spots.Length;i++)
        {
            if (spots[i].Part is <11 or >13 || Exposed(i)) continue;
            spots[i]=At(spots[i],centre+(Centre(spots[i])-centre)*.56f) with { Depth=.45f*size };
            placed[i]=default;
        }
    }

    // Test the crown and shoulders from outside. Skip backs fully buried by neighbours.
    bool Exposed(int i)
    {
        Body p=placed[i];
        var side=p.Up.Cross(p.Forward);
        int x=Cell(p.Centre.X),y=Cell(p.Centre.Y),z=Cell(p.Centre.Z);
        for (int row=-3;row<=3;row++)
        for (int col=-1;col<=1;col++)
        {
            Axis point=p.Centre+(p.Forward*(.034f*row)+side*(.040f*col)
                +p.Up*(.056f-.0026f*row*row-.015f*col*col))*p.Scale;
            bool covered=false;
            for (int a=x-1;a<=x+1 && !covered;a++)
            for (int b=y-1;b<=y+1 && !covered;b++)
            for (int c=z-1;c<=z+1 && !covered;c++)
            for (int k=heads[Hash(a,b,c)];k>0;k=next[k-1])
            {
                Body q=placed[k-1];
                if (k==i+1 || q.Scale==0) continue;
                Axis d=point-q.Centre;
                if (d.Dot(d)>.055f) continue;
                float u=.5f-d.Dot(q.Forward)/(Length*q.Scale);
                if (u<=0 || u>=1) continue;
                var section=Profile.At(u);
                float w=d.Dot(q.Up.Cross(q.Forward))/(Length*q.Scale*section.Radius);
                // Allow an oblique glimpse around the curved flank.
                w/=.81f;
                if (Abs(w)>=1) continue;
                float h=.5f*(section.Back+section.Belly+(section.Back-section.Belly)*Sqrt(1-w*w));
                if (d.Dot(q.Up)<(h-.285f)*Length*q.Scale) { covered=true; break; }
            }
            if (!covered) return true;
        }
        return false;
    }

    bool TryPlace(int i,Spot p,int pass,float scale,int role,int anchor)
    {
        // The second sweep tucks real bodies into the spaces left between the first backs.
        bool tucked=role>=11;
        int seed=anchor+pass*100003;
        Axis up=Pose.Up(p.Frame);
        float spread=Noise(seed+881)<.14f ? 44 : 25;
        int turn=(int)(32+(2*Noise(seed+52)-1)*spread*.7f);
        if (p.Part==1)
        {
            float slope=Clamp((.24f-p.Z/(GiantLength*size))*3,0,1);
            turn=(int)Clamp(turn-17*slope*up.X,0,63);
        }
        Axis forward=Pose.Forward(up,turn);
        float jitter=p.Part switch { 1=>tucked ? .17f : .091f,2=>.034f,3=>.011f,_=>0 };
        float rise=p.Part switch { 1=>tucked ? .084f-.36f*Height*scale : .084f,2=>.058f,3=>.064f,4=>.102f,_=>0 };
        if (role>=12)
        {
            jitter=.105f;
            rise=.084f-.45f*Height*bodyScale;
        }
        rise+=(Noise(seed+813)-.5f)*Height*scale*.18f;
        if (p.Part==1)
        {
            float lip=Clamp((p.Z/size-2.67f)*3.8f,0,1)*Clamp(1.8f-Abs(p.X/size)*4,0,1);
            jitter*=1-.8f*lip;
            rise-=.065f*lip;
        }
        Axis v=Centre(p)+up*rise+forward*((2*Noise(seed+712)-1)*jitter)
            +up.Cross(forward)*((2*Noise(seed+117)-1)*jitter*.74f);

        var body=new Body(v,up,forward,scale);
        float spacing=p.Part==1 && !tucked ? .625f : .553f;
        int x=Cell(v.X),y=Cell(v.Y),z=Cell(v.Z);
        for (int a=x-1;a<=x+1;a++)
        for (int b=y-1;b<=y+1;b++)
        for (int c=z-1;c<=z+1;c++)
        for (int k=heads[Hash(a,b,c)];k>0;k=next[k-1])
        {
            Body neighbour=placed[k-1];
            Axis delta=v-neighbour.Centre;
            float d2=delta.Dot(delta);
            if (d2>.11f) continue;
            if (role>=12)
            {
                float along=delta.Dot(neighbour.Forward)/Length;
                float across=delta.Dot(neighbour.Up.Cross(neighbour.Forward))/Width;
                if (along*along+across*across<.154f*neighbour.Scale*neighbour.Scale) return false;
            }
            if (d2<=spacing*(body.Span(delta,d2)+neighbour.Span(delta,d2))) return false;
        }
        placed[i]=body;
        int key=Hash(x,y,z);
        next[i]=heads[key];
        heads[key]=i+1;
        spots[i]=At(p,v) with { Depth=0,Part=role,Frame=p.Frame|(turn<<18) };
        return true;
    }
}
