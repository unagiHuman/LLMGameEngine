using Engine.Simulation.Fast;
using static Engine.Numerics.Deterministic.SoftMath;
using static GuineaHerd.Tuning;
using static GuineaHerd.Valley;

namespace GuineaHerd;

// The lower course turns over at each end. Only the underside follows fixed tracks.
// The upper course slips across them and settles on actual backs each tick.
sealed class ValleyFlow : IFastSystem
{
    const int Banks=4, Strands=40, Segment=8, Links=15, Riders=Segment-2;
    readonly Runners p;
    readonly Sward grass;
    const int Cables=12, Sections=28, Cross=20; // 6,5,4,3,2 backs
    readonly int lanes,run,baseCount,bankEnd,waveEnd;
    readonly Knot[] cables=new Knot[Cables*Sections];
    readonly float reach;
    readonly record struct Seat(int Lane,int Rank,float A,float B,int Level=0);
    readonly Seat[] seats;
    readonly record struct Stream(float U,float Tip,float Span,float Travel);
    readonly Stream[] streams;
    readonly record struct Fold(float Centre,float Stride,float Spacing);
    readonly Fold[] folds;
    readonly float[] halfSpan;
    readonly record struct Knot(float X,float D,float Tangent,float Rise,float Phase,float Width);
    readonly Knot[] knots=new Knot[Strands*Links];
    readonly Pile pile;
    readonly Pose[] bodies;

    public const float Beat=50f/Hz, FirstStamp=400f/Hz;
    public static float Advance(float t)
    {
        // Brake into contact, then accelerate as the planted shoulder pulls.
        // The pulse integrates to zero between consecutive contacts.
        float load=Ease((t-4.5f)*1.4f)*Ease((10-t)*2);
        return 3.58f*(Min(t,14)-.125f*Square(Clamp(t-10,0,4)))+.105f*Sin(4.19f*t)
            -.176f*load*Sin((t-FirstStamp)*(3.14159265f*2/Beat));
    }
    static float SinceStamp(float t,float x)
    {
        float phase=t-FirstStamp+(x<0?10:9)*Beat;
        return phase-2*Beat*(int)(phase/(2*Beat));
    }
    // Swing, strike, lock to world space for the first 0.19 s, then recover.
    static float Reach(float age,float t)
    {
        if(age<.19f)return 1.1f-(Advance(t)-Advance(t-age));
        return 1.1f-(Advance(t-age+.19f)-Advance(t-age))*(1-Ease((age-.19f)/.42f))
            -2.06f*(Ease((age-.19f)/.42f)-Ease((age-.91f)/.57f));
    }
    static float Square(float x)=>x*x;
    public const float Start=-26.8f;
    static float Ease(float x){x=Clamp(x,0,1);return x*x*(3-2*x);}

    readonly Wall? wall;
    public ValleyFlow(Runners pigs,Sward g,int n,Wall? wall)
    {
        p=pigs;grass=g;this.wall=wall;
        lanes=int.Min(130,int.Max(1,n/760));
        int count=n/lanes;
        run=int.Max(1,(int)(count*.232f));
        reach=run*.244f;
        streams=new Stream[lanes]; folds=new Fold[lanes*Banks];halfSpan=new float[folds.Length]; seats=new Seat[n];bodies=new Pose[n];
        int i=0;
        for(int l=0;l<lanes;l++)
            for(int r=0;r<2*run && i<n;r++,i++)
                seats[i]=new(l,r,Noise(i+13877)-.5f,Noise(i+19211)-.5f);
        for(int l=0;l<lanes;l++)
            for(int r=0;r<run-2 && i<n;r++,i++)
                seats[i]=new(l,r,Noise(i+13877)-.5f,Noise(i+19211)-.5f);
        baseCount=i;
        waveEnd=n-(n-baseCount>=Strands*Links*Segment?Strands*Links*Segment:0);
        bankEnd=waveEnd-(wall==null && lanes==130 && waveEnd-baseCount>=2*Cables*Sections*Cross?Cables*Sections*Cross:0);
        // Staggered shelves inside the four folds support the mobile outer course.
        for(int l=0;l<lanes;l++){
            int end=baseCount+(bankEnd-baseCount)*(l+1)/lanes;
            float u=LaneX(l);
            int m=end-i;
            int first=int.Min(m,(int)((m+(waveEnd-bankEnd)/lanes)*(.48f+.105f*Cos(.79f*u))));
            int next=(int)((m-first)*(.41f+.058f*Sin(.84f*u)));
            for(int j=0;j<Banks;j++){
                int k=j==0?first:j==1?next:j==2?(int)((m-first)*.34f):end-i;
                int tiers=(int)Sqrt(k*1.23f);
                if(j==0 && bankEnd<waveEnd)tiers=int.Max(1,tiers-(int)(2.6f*Ease((Abs(u)-1.4f)*.9f)));
                int remain=k;
                for(int h=0;h<tiers;h++){
                    int width=(2*remain+tiers-h)/(tiers-h+1);
                    remain-=width;
                    if(h==0)halfSpan[l*Banks+j]=width*.5f;
                    for(int r=0;r<width;r++,i++){
                        bool edge=r<2 || r>=width-2;
                        float stagger=((width+h)%2==0?.5f:0);
                        seats[i]=new(l,j,r-.5f*(width-1)+stagger,edge?1:r<3 || r>=width-3?0:-1,h);
                    }
                }
            }
        }
        for(;i<waveEnd;i++){
            int k=(i-bankEnd)%Cross;
            int level=k<6?0:k<11?1:k<15?2:k<18?3:4;
            int start=level*(13-level)/2;
            seats[i]=new((i-bankEnd)/Cross,k,k-start-.5f*(5-level),Noise(i+738)-.5f,level);
        }
        pile=new(this);
    }
    // Read-only diagnostic on simulation columns, including all sub-frame beats.
    public int RaisedStrands(ReadOnlySpan<float> skin)
    {
        int total=0;
        for(int b=waveEnd;b<skin.Length;b+=Links*Segment){
            int exposed=0;
            for(int j=2;j<Links-2;j++)
                for(int r=Riders;r<Segment;r++)
                    if(skin[b+j*Segment+r]>1.11f)exposed++;
            if(exposed>=6)total++;
        }
        return total;
    }
    // World position of a bearing shelf, sampled by the offline audit.
    public float ShoulderZ(int side)
    {
        int l=(int)Clamp(lanes*.5f+side*4/.182f,0,lanes-1);
        return origin-folds[l*Banks].Centre;
    }

    public IFastSystem Bed=>new Pile.Band(pile,0);
    public IFastSystem Join=>new Pile.Band(pile,1);
    public IFastSystem Settle=>pile;
    float LaneX(int lane)=>(lane+.5f-lanes*.5f)*.182f;
    float origin;
    void SetStreams(float t)
    {
        origin=wall?.Origin??(Start+Advance(t));
        for(int l=0;l<lanes;l++){
            float x=LaneX(l),side=Clamp(x*.55f,-1,1);
            float beat=t*4.18879f-.11f*Abs(x);
            float step=side*Sin(beat);
            float wander=Ease((Abs(x)-.61f)*.49f);
            float fork=.76f*Sin(.91f*x-.57f*t)+.34f*Cos(.47f*x+.64f*t);
            float finger=Cos(1.84f*x+.36f*Sin(.95f*t+.62f*x)+wander*fork);
            float reachOut=2.98f+1.19f*Sin(t*1.59f+1.1f*x+.5f*wander*Sin(.73f*x))+.32f*Cos(t*2.4f-x);
            float breadth=.65f+.21f*wander*Sin(x*.72f+.47f*t);
            float tip=.56f*step+(.10f+.90f*Ease((finger+breadth)/(1+breadth)))*reachOut;
            float age=SinceStamp(t,x),drive=Reach(age,t);
            float shoulder=Ease((Abs(x)-1.15f)*.67f)*Ease((9.35f-Abs(x))*.34f)*Ease(t-4.5f);
            // Let extended tongues keep their original arrival time as
            // the rest of the leading edge gathers under the shoulder.
            tip+=shoulder*(1.02f+drive-.46f*tip)*(1-Ease((tip-1.8f)*.58f));
            if(wall!=null)tip=2.5f;
            float span=reach+tip+1.14f*Cos(x*.76f+.7f*t)-.019f*x*x;
            streams[l]=new(x,tip,span,Noise(l+78)*run*2-t*(4.25f+2.23f*Noise(l+931)+.65f*Sin(.84f*x))
                -.58f*Sin(beat+x));
            float limit=0;
            for(int j=0;j<Banks;j++){
                float walk=side*Sin(beat-j*1.61f+.095f*x);
                float centre=5.35f+j*8.94f+(6.15f-j*.68f)*(1-Ease(t/7.72f))
                    +.097f*(Noise(l*31+j+213)-.5f)+1.25f*Sin(.56f*x+2.1f*j+t*.87f)
                    +.71f*Sin(x*.87f-j-t*1.26f)-1.07f*walk+.57f*Cos(1.77f*t+j*.93f+.41f*x);
                float surge=Ease((t-5.6f)/1.25f)*(1-Ease((t-6.98f)/1.15f));
                float face=Ease(1-Abs(x-.24f)*.34f)*surge;
                // Adjacent layers interlock by half a stride. As the loaded
                // shoulder spreads, its neighbour straightens and steps up.
                float lift=Ease((age-.48f)/.54f)*(1-Ease((age-1.38f)/.175f));
                float shock=SinceStamp(t-j*.178f-.021f*Abs(Abs(x)-4),x);
                float pulse=Ease(shock*13)*(1-Ease((shock-.085f)*4.8f));
                float target=4.74f-drive+.35f*Cos(x*1.17f)+.12f*Sin(x*2.4f);
                if(j==0 && wall!=null)centre+=(1.1f+.5f*Sin(x+t*3)-centre)*Ease(wall.LoadFactor*3.1f);
                else if(j==0)centre+=(target-centre)*shoulder;
                else centre+=.39f*pulse*shoulder;
                if(j==0)walk+=(2*lift-1-walk)*shoulder;
                float length=.252f-.015f*walk;
                float spacing=j==0?.111f+.036f*walk*shoulder+.013f*face:.104f+.009f*walk+.039f*shoulder*pulse;
                // Adjacent folds can meet but their bottom shelves cannot cross.
                float radius=halfSpan[l*Banks+j]*length;
                centre=Max(limit+radius,Clamp(centre,3.32f,36.45f)*reach/43.43f);
                folds[l*Banks+j]=new(centre,length,spacing);
                limit=centre+radius+.14f;
            }
        }
        if(waveEnd<bodies.Length)TieKnots(t);
        if(bankEnd<waveEnd)Weave(t);
    }
    // The first two pairs converge and cross. The next courses sweep
    // obliquely across the valley, with independent travelling bends.
    void Weave(float t)
    {
        for(int b=0;b<Cables;b++){
            int pair=b/2;
            float sign=b%2==0?-1:1;
            float pivot=pair switch {0=>-4.7f,1=>4.5f,2=>-.4f,3=>7f,4=>-6f,_=>2.3f};
            float head=pair switch {0=>.42f,1=>.25f,2=>6.95f,3=>9.63f,4=>12.54f,_=>19.2f};
            float phase=t*(1.23f+.27f*Noise(b+15))+2.42f*pair;
            float shift=1.05f*Sin(.82f*phase+.81f*sign);
            float load=0;
            head+=shift+.76f*sign;
            if(pair<2){
                // Move the entire course on the stamp, preserving section spacing.
                float age=SinceStamp(t,pivot);
                head=1.53f+.29f*shift+.21f*sign-Reach(age,t);
                load=Ease((age-1.39f)/.1725f)+1-Ease((age-.16f)*2.7f);
            }
            float arc=.93f+.21f*Noise(17+b),stride=.211f+.021f*Noise(829+b);
            float steer=sign*(.46f+.09f*Sin(phase*.58f));
            for(int j=0;j<Sections;j++){
                float r=j*stride,w=phase+r*(.78f+.086f*sign)+sign*1.35f;
                float x=pivot+steer*(r-3.11f)+arc*Sin(w)+.61f*Cos(.87f*phase);
                float d=head+r;

                float rise=Ease((j+1)*.24f)*Ease((Sections-j)*.24f)
                    *Ease(1.19f+1.12f*Sin(phase*1.27f+.62f*r+2.32f*sign));
                // Under load the leading section spreads outwards.
                rise*=1-.76f*load*Ease((4-r)*.43f);
                float slope=steer+arc*(.78f+.086f*sign)*Cos(w);
                cables[b*Sections+j]=new(x,d,-slope,rise,w,.147f+.016f*Cos(w*1.41f));
            }
        }
    }
    void TieKnots(float t)
    {
        for(int b=0;b<Strands;b++){
            float seed=Noise(991+b),angle=t*(1.35f+.85f*Noise(139+b))+b*2.71f;
            float x,d,rise,steer;
            if(b<7){
                // Follow a local tongue all the way to the bite.
                int l=(int)((b+.5f)*lanes/7);

                x=streams[l].U+.18f*Sin(angle);d=-streams[l].Tip+.48f+2.45f*(1+Cos(angle));
                rise=.53f+.47f*Sin(angle+.27f);steer=.21f*Sin(angle+.7f);
            }else{
                int k=b-7;
                // Offset eleven courses within each speed group so they
                // cannot all submerge on the same beat.
                float cycle=t*(.145f+.032f*(k/11))+(k*7%11)/11f+.08f*(k/11);
                float f=cycle-(int)cycle;
                x=(k%6-2.5f)*3.36f+1.28f*Sin(angle*.57f)+.71f*Cos(angle);
                // The returning part of the circuit spreads below the outer tread.
                d=3.84f+5.41f*(k/6)+3.71f*Cos(6.2831853f*f)+1.15f*Sin(angle*1.57f);
                rise=Ease(1.39f+1.4f*Sin(6.2831853f*f+.51f));
                steer=.62f*Sin(.67f*angle+b);
            }
            float phase=angle*1.93f;
            float step=.181f+.09f*seed;
            float curl=1.27f+.98f*Noise(701+b);
            float arc=.34f+.25f*Noise(521+b);
            for(int j=0;j<Links;j++){
                float r=j*step;
                float w=phase+curl*r+.32f*Sin(2.26f*r-angle);
                float tangent=arc*(curl+.723f*Cos(2.26f*r-angle))*Cos(w);
                float taper=Ease(j*.38f)*Ease((Links-1-j)*.38f);
                // A tongue narrows on the descent. Keep the head inside its
                // inlet rather than snapping it back across the next indentation.
                float flex=.34f+.66f*Ease((d+r+.1f)*.48f);
                float lateral=Clamp(x+flex*((r-1.6f)*steer+arc*Sin(w)+.16f*Sin(.93f*r-angle)),-11.1f,11.1f);
                knots[b*Links+j]=new(lateral,d+r,-flex*(steer+tangent+.15f*Cos(.93f*r-angle)),
                    rise*taper,w,.087f+.032f*Sin(w*1.52f)+.012f*Sin((b*Links+j)*3.7f));
            }
        }
    }
    public void Seed(FastWorld world,int count)
    {
        SetStreams(0);
        var entities=new FastEntity[count];
        for(int i=0;i<count;i++){
            var e=entities[i]=world.Create(p.Table);
            float seed=Noise(i+3731),size=.80f+.35f*Sqrt(Noise(i+953));
            var v=Sample(i,seed,size,0);
            bodies[i]=v;

            float band=.55f*Sin(1.45f*v.X+.34f*v.Z)+.45f*Sin(v.X*2.15f-.42f*v.Z);
            float family=Noise(674+i)<.27f?(band<-.32f?1:band<.28f?0:band<.65f?2:3):(int)(seed*41)%4;
            if(i>=bankEnd && i<waveEnd && Noise(i+2281)<.43f)family=(seats[i].Lane/Sections*3+1)%4;
            world.Set(e,p.Family,family);world.Set(e,p.Size,size);
            world.Set(e,p.Seed,seed);world.Set(e,p.Phase,Noise(i+1721));
        }
        pile.Stack();
        // Table creation order is stable; initialise heights via the same poses as Run.
        for(int i=0;i<count;i++){
            var e=entities[i];
            var v=bodies[i];
            wall?.Shape(Noise(i+3731),ref v.X,ref v.Y,ref v.Z,ref v.Turn,ref v.Pitch,ref v.Skin);
            world.Set(e,p.X,v.X);world.Set(e,p.Z,v.Z);
            world.Set(e,p.Dx,v.Turn);world.Set(e,p.Pitch,v.Pitch);
            world.Set(e,p.Y,v.Y);world.Set(e,p.Skin,v.Skin);
        }
    }

    struct Pose
    {
        public float X,Y,Z,Turn,Pitch,Skin,Size;
        public int Next;
    }
    Pose Sample(int i,float seed,float size,float t)
    {
        var a=seats[i];
        float x,d,y=0,turn=0,pitch=0,skin=0;
        if(i>=waveEnd){
            int k=i-waveEnd;
            var f=knots[k/Segment];
            float side=k%2==0?-1:1;
            float spread=1-f.Rise;
            // A four-wide base and an inset pair carry the two riders.
            float off=side*((k%Segment/2) switch {0=>.246f,1=>.082f,2=>.116f,_=>f.Width*.81f})
                *(1+.72f*spread)+(.5f-seed)*.047f;
            x=f.X+off;
            d=f.D+off*.38f*f.Tangent+.012f*(k%Segment-3)+.099f*(Noise(i+811)-.5f);

            float unit=Clamp(x/.182f+lanes*.5f-.5f,0,lanes-1);
            int lane=(int)unit;
            float tip=streams[lane].Tip+(unit-lane)*(streams[int.Min(lanes-1,lane+1)].Tip-streams[lane].Tip);
            d=Max(d,.57f-tip+.207f*(k/Segment%Links));
            turn=f.Tangent;
            skin=k%Segment>=Riders?.77f+f.Rise*(1.05f+.30f*(seed-.5f)):.41f;
            pitch=.18f*Cos(f.Phase);
        }else if(i>=bankEnd){
            var f=cables[a.Lane];
            float dive=1-f.Rise;
            float offset=a.A*f.Width+.051f*(seed-.5f);
            // Fan below the tread on descent, close up again on emergence.
            offset+=dive*(a.Level-2)*.254f;
            x=f.X+offset;
            d=f.D+offset*.18f*f.Tangent+.047f*a.B+.013f*a.Level;
            turn=f.Tangent;
            pitch=.12f*Cos(f.Phase);
            skin=a.Level<3?.39f:.49f;
        }else{
            var s=streams[a.Lane];
            x=s.U;
            if(i<2*run*lanes){
                float q=a.Rank+s.Travel+.038f*a.A+.048f*Sin(a.Rank*.51f+x*3.2f);
                q-=2*run*(int)(q/(2*run));if(q<0)q+=2*run;
                bool upper=q<run;
                float dist=(upper?q:2*run-q)*s.Span/run;
                float end=Min(dist,s.Span-dist);
                float corner=Clamp(end/.31f,0,1),roll=1-corner;
                d=dist-s.Tip+(dist<s.Span*.5f?1:-1)*.128f*roll*roll;
                if(!upper && dist<s.Span*.5f)d-=.246f*roll*corner;
                y=.122f*(1+(upper?1:-1)*Sin(1.5707963f*corner));
                pitch=(dist<s.Span*.5f?-1:1)*roll*.45f;
                if(upper){
                    float drift=Ease((end-(dist>s.Span*.5f?.69f:.31f))*1.46f);
                    float slip=drift*(.231f*a.A+.26f*Sin(d*1.58f+t*2.43f+x*1.36f));
                    float crawl=drift*(.205f*a.B+.059f*Sin(t*4.18f+seed*58));
                    // At a scalloped edge stay on the last supporting back.
                    if(d<5.8f || d>reach-5){
                        int lane=(int)Clamp((x+slip)/.182f+lanes*.5f,0,lanes-1);
                        var support=streams[lane];
                        float along=d+crawl+support.Tip;
                        float grip=Ease((Min(along,support.Span-along)-.37f)*2.1f);
                        slip=Clamp(slip,-.051f-.32f*grip,.051f+.32f*grip);
                    }
                    x+=slip;
                    d+=crawl;
                    y+=drift*(.016f*(seed-.73f)+.012f*Sin(seed*121+3.9f*t));
                    skin=1;
                }else skin=a.Lane==0 || a.Lane==lanes-1 || end<.65f?-1.65f:-1;
            }else if(i<baseCount){
                d=(a.Rank+1.5f+.048f*a.A)*s.Span/run-s.Tip;
                y=.119f;
                if(a.Lane==0 || a.Lane==lanes-1 || d<1.45f || d>reach-2)skin=.45f;
            }else{
                var f=folds[a.Lane*Banks+a.Rank];
                d=f.Centre+f.Stride*a.A;
                y=.23f+a.Level*f.Spacing;
                skin=a.Lane==0 || a.Lane==lanes-1?.49f:Max(0,.45f*a.B);
                pitch=.37f*Clamp(a.A*3,-1,1);
            }
        }
        float z=origin-d;
        float curve=Bend(z+.5f)-Bend(z-.5f);
        float phase=d*.94f+x*.24f-t*1.36f;
        float weight=Clamp(1-Square(Square(x/11.85f)),0,1);
        float sway=.246f*Sin(phase)*(1+1.5f*curve);
        float u=Clamp(x+weight*sway,-11.815f,11.815f);
        if(skin!=0 && skin!=-1)turn+=curve-weight*.31f*Cos(phase);
        if(skin>0){
            turn+=(i>=bankEnd?.28f:.94f)*(seed-.5f)+(i>=bankEnd?.085f:.22f)*Sin(t*3.41f+seed*217);
            if(seed<.073f && i<bankEnd)turn+=1.78f*Sin(t*2.27f+seed*352);
            pitch+=.16f*Sin(5*t+seed*41);
        }
        return new(){X=Bend(z)+u,Y=y,Z=z,Turn=turn,Pitch=pitch,Skin=skin,Size=size};
    }
    public void Prepare(in FastSystemContext c)=>SetStreams(c.Read(grass.Time)[0]+Dt);
    public void Run(in FastChunk c)
    {
        var seed=c.Read(p.Seed);var size=c.Read(p.Size);
        float t=c.Read(grass.Time)[0]+Dt;
        for(int i=c.Start;i<c.Start+c.Count;i++)bodies[i]=Sample(i,seed[i],size[i],t);
    }

    // Deposit by depth, then slip the upper tread over the resulting relief.
    // A shallow paraboloid under each animal acts as a compliant contact patch.
    sealed class Pile(ValleyFlow f) : IFastSystem
    {
        const int Row=312;
        readonly int[] head=new int[Row*(int)((f.reach+20)*5)];
        // A signed band around the moving paired crests. Negative values are
        // the trough on each flank, positive values catch the setting sun.
        readonly float[] light=new float[Row*(int)((f.reach+20)*5)];
        readonly float[] relief=new float[Row*(int)((f.reach+20)*5)];
        readonly float[] tangent=new float[Row*(int)((f.reach+20)*5)];
        void Trace(float front)
        {
            Array.Clear(light);Array.Clear(relief);
            for(int i=f.waveEnd;i<f.bodies.Length;i+=Segment){
                var knot=f.knots[(i-f.waveEnd)/Segment];
                if(knot.Rise<=0)continue;
                var l=f.bodies[i+Riders];var r=f.bodies[i+Riders+1];
                float x=(l.X+r.X+26)*4,z=(front-.5f*(l.Z+r.Z))*4.64f;
                for(int iz=(int)z-3;iz<=(int)z+3;iz++)
                for(int ix=(int)x-5;ix<=(int)x+5;ix++){
                    float d=Square(ix+.5f-x)+Square((iz+.5f-z)*1.72f);
                    int k=ix+Row*iz;
                    float value=knot.Rise*(1-Clamp((d-1)*.27f,0,1.78f)) * Clamp((26-d)*.11f,0,1);
                    if(value>0?value>light[k]:light[k]<=0 && value<light[k]){
                        light[k]=value;tangent[k]=knot.Tangent;
                    }
                }
            }
            // Store the nearest crest's signed sun-facing flank. Cast its
            // shadow forward onto the neighbouring backs, never onto the sky.
            for(int i=f.bankEnd;i<f.waveEnd;i+=Cross){
                var knot=f.cables[(i-f.bankEnd)/Cross];
                ref var l=ref f.bodies[i+18];ref var r=ref f.bodies[i+19];
                float x=(l.X+r.X+26)*4,z=(front-.5f*(l.Z+r.Z))*4.64f;
                int b0=(int)z;
                for(int iz=b0-5;iz<=b0+6;iz++)
                for(int ix=(int)x-9;ix<=(int)x+9;ix++){
                    float dx=(ix+.5f-x)*.125f,dz=(iz+.5f-z)*.2155f;
                    float d=dx*dx+dz*dz;
                    int k=ix+Row*iz;
                    float weight=knot.Rise*(1-.82f*d);
                    if(weight<=relief[k])continue;
                    relief[k]=weight;
                    float lit=Clamp(1.03f-3.18f*d+1.05f*dz+.23f*dx,-1,1);
                    light[k]=knot.Rise*lit;
                    tangent[k]=knot.Tangent;
                }
            }
        }
        // Z is invariant during settlement. Split the contact grid into strips
        // separated by more than two search rows, then fill the intervening
        // strips. Each worker owns disjoint scratch lists, including the halo.
        const int RowsPerStrip=7;
        readonly int[] first=new int[(int)((f.reach+20)*5)/RowsPerStrip+1];
        readonly int[] last=new int[(int)((f.reach+20)*5)/RowsPerStrip+1];
        readonly int[] next=new int[f.bodies.Length];
        public sealed class Band(Pile pile,int parity) : IFastSystem
        {
            public void Prepare(in FastSystemContext c){if(parity==0)pile.Queue();}
            public void Run(in FastChunk c)
            {
                int n=pile.Count;
                for(int b=c.Start*pile.first.Length/n;b<(c.Start+c.Count)*pile.first.Length/n;b++)
                    if((b&1)==parity)pile.Drop(b);
            }
        }
        int Count=>f.bodies.Length;
        public void Stack()
        {
            Queue();
            for(int pass=0;pass<2;pass++)
                for(int b=pass;b<first.Length;b+=2)Drop(b);
            Horizon();
            for(int i=0;i<f.bodies.Length;i++)f.bodies[i].Skin=Shade(f.bodies[i]);
        }
        void Queue()
        {
            Array.Clear(head);Array.Clear(first);
            var a=f.bodies;
            float front=f.origin+8;
            Trace(front);
            for(int i=f.baseCount;i<f.bankEnd;i++){
                // Two tiers up there is a back at the same XZ in the core.
                if(f.seats[i].B<0)continue;
                ref var v=ref a[i];
                int b=(int)((front-v.Z)*4.64f)*Row+(int)((v.X+13)*8);
                v.Next=head[b];head[b]=i+1;
            }
            // Seat a whole lower crossing before the upper one. Alternate
            // sections so a single high contact cannot climb along the spine.
            for(int b=f.bankEnd;b<f.waveEnd;b+=Sections*Cross)
            for(int k=0;k<Cross;k++)
            for(int alt=0;alt<2;alt++)
                for(int i=b+alt*Cross+k;i<b+Sections*Cross;i+=2*Cross)SeatOnBack(i);
            // Interleave adjacent links to keep weight from propagating along an
            // entire strand. Diving pairs pass underneath the rolling surface.
            for(int k=0;k<Segment;k++){
                for(int parity=0;parity<2;parity++)
                for(int i=f.waveEnd+k+parity*Segment;i<a.Length;i+=2*Segment)
                    if(k<Riders || f.knots[(i-f.waveEnd)/Segment].Rise<.32f)Place(i);
            }
            for(int pass=0;pass<2;pass++)
            for(int l=pass;l<f.lanes;l+=2)
                for(int i=l*2*f.run;i<(l+1)*2*f.run && i<a.Length;i++)if(a[i].Skin>0)Place(i);
            for(int k=Riders;k<Segment;k++)
                for(int parity=0;parity<2;parity++)
                for(int i=f.waveEnd+k+parity*Segment;i<a.Length;i+=2*Segment)
                    if(f.knots[(i-f.waveEnd)/Segment].Rise>=.32f)Place(i);

            void Place(int i)
            {
                int b=(int)((front-a[i].Z)*4.64f)/RowsPerStrip;
                if(first[b]==0)first[b]=i+1;
                else next[last[b]]=i+1;
                last[b]=i;next[i]=0;
            }
        }
        void Drop(int strip)
        {
            for(int id=first[strip]-1;id>=0;id=next[id]-1)SeatOnBack(id);
        }
        void SeatOnBack(int i,int retry=0)
        {
            var a=f.bodies;
            float front=f.origin+8;
            ref var v=ref a[i];
            int b=(int)((front-v.Z)*4.64f)*Row+(int)((v.X+13)*8);
            float y=v.Skin==1 && v.Y<.19f?v.Y:Max(.224f,v.Y);
            float footing=v.X,tilt=0;
            float left=0,right=0;
            for(int row=b-Row;row<=b+Row;row+=Row)
            for(int k=row-1;k<=row+1;k++)
            for(int j=head[k]-1;j>=0;j=a[j].Next-1){
                ref var o=ref a[j];
                if(k<row)left=Max(left,o.Y);
                if(k>row)right=Max(right,o.Y);
                if(o.Y+.14f<=y)continue;
                float dx=(v.X-o.X)/Width,dz=(v.Z-o.Z)/Length;
                float s=(v.Size+o.Size)*.5f;
                float d=dx*dx+dz*dz;
                if(d>.493f*s*s && (Abs(dx)>.714f || d>.54f))continue;
                // The parabola bounds the 70% torso ellipsoid. Leave
                // room for the feet to straddle an off-centre support.
                float h=o.Y+Max(.051f,.06f*(o.Size-v.Size)+.12f*(.803f*s-1.11f*d/s));
                if((o.Skin<.48f && d<.20f || j>=f.bankEnd && j<f.waveEnd && d<.066f) && (j<f.waveEnd || (j-f.waveEnd)%Segment<4 && d<.1f))o.Skin=0;
                if(h>y){
                    y=h;
                    footing=o.X;
                    tilt=o.Pitch;
                }
            }
            // A narrow spur sheds the next arrival onto the lower flank.
            if(y>.63f && f.origin-v.Z>.66f && retry==0 && y>Min(left,right)+.244f && Abs(v.X-Bend(v.Z))<11.49f){
                v.X+=left<right?-.163f:.163f;
                SeatOnBack(i,1);
                return;
            }
            if(Abs(footing-v.X)>.107f && retry<3){
                v.X=footing+Clamp(v.X-footing,-.105f,.105f);
                SeatOnBack(i,retry+1);
                return;
            }
            v.Next=head[b];head[b]=i+1;
            v.Y=y;
            v.Pitch+=.46f*tilt;
            if(v.Skin==1 || i>=f.bankEnd && i<f.waveEnd && v.Skin>.45f){
                float ridge=light[b];
                float broad=Ease(relief[b]*4);
                v.Skin=Max(.51f,1+.31f*Min(y,1.65f)+(.26f+.69f*broad)*ridge);
                v.Turn+=Max(0,ridge)*.81f*(tangent[b]-v.Turn);
            }
        }

        // The low sun comes from -Z. Sweep the skyline towards the lens
        // and soften it across several backs before sampling the shadow.
        const int Columns=100;
        readonly float[] horizon=new float[Columns*(int)((f.reach+20)*2.5f)];
        int Cell(in Pose v)=>(int)((f.origin+8-v.Z)*2.32f)*Columns+(int)((v.X+14)*2.5f);
        public void Prepare(in FastSystemContext c)=>Horizon();
        void Horizon()
        {
            Array.Clear(horizon);
            foreach(ref var v in f.bodies.AsSpan()){
                if(v.Y<.23f)continue;
                int k=Cell(v);
                horizon[k]=Max(horizon[k],v.Y);
            }
            for(int k=horizon.Length-Columns-1;k>=0;k--)
                horizon[k]=Max(horizon[k],horizon[k+Columns]-.093f);
        }
        float Shade(in Pose v)
        {
            if(v.Skin<=.5f || v.Y<.21f)return v.Skin;
            int k=Cell(v)+Columns;
            float cover=.5f*horizon[k]+.25f*(horizon[k-1]+horizon[k+1]);
            return Max(.51f,v.Skin+Clamp(.92f*(v.Y-cover),-.55f,.28f));
        }

        public void Run(in FastChunk c)
        {
            var p=f.p;var grass=f.grass;
            var seed=f.wall==null?default:c.Read(p.Seed);var previousZ=c.Read(p.Z);var phase=c.Read(p.Phase);var size=c.Read(p.Size);
            var x=c.Write(p.X);var z=c.Write(p.Z);var y=c.Write(p.Y);var dx=c.Write(p.Dx);
            var skin=c.Write(p.Skin);var pitch=c.Write(p.Pitch);var rate=c.Write(p.Rate);var gait=c.Write(p.Phase);
            float t=c.Read(grass.Time)[0]+Dt;
            float travel=Advance(t)-Advance(t-Dt);
            for(int k=0;k<c.Count;k++){
                int i=c.Start+k;
                var v=f.bodies[i];
                v.Skin=Shade(v);
                f.wall?.Shape(seed[i],ref v.X,ref v.Y,ref v.Z,ref v.Turn,ref v.Pitch,ref v.Skin);
                if(f.wall!=null && i>=2*f.run*f.lanes && i<f.baseCount && f.seats[i].Rank==0){
                    int lane=f.seats[i].Lane-f.lanes/2;
                    if(lane is -6 or 0 or 6)f.wall.Peep(lane/6,ref v.X,ref v.Y,ref v.Z,ref v.Turn,ref v.Pitch,ref v.Skin);
                }
                x[k]=v.X;y[k]=v.Y;z[k]=v.Z;dx[k]=v.Turn;skin[k]=v.Skin;pitch[k]=v.Pitch;
                float motion=v.Z-previousZ[i];
                float relative=v.Y<.05f?motion:motion-travel;
                float r=Clamp(Abs(relative)*Hz,.19f,3.7f)/(Length*size[i]);
                float turns=phase[i]+Dt*Min(r/Min(1.64f,.42f+.078f*r),12);
                gait[k]=turns-(int)turns;rate[k]=r;
            }
        }
    }
}
