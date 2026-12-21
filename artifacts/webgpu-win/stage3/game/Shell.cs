using static Engine.Numerics.Deterministic.SoftMath;
using static GuineaHerd.Tuning;
using static GuineaHerd.Positions;

namespace GuineaHerd;

// Join successive rings into a closed triangulation. Each vertex is a real assignment.
// Roles 1..6 are coat, ear, eye, glint, nose, toes. 14: legs, 15: mouth and eyelids. Surface adds lining roles 7..10 and recessed bodies (11..13).
sealed class Shell
{
    public readonly List<Spot> Visible = [];
    float cover;
    int legs;
    public readonly float Radius;
    readonly float size, length, width, height;
    readonly record struct Point(float X,float Y,float Z);
    static float Sq(float x) => x*x;
    static float D2(Point a,Point b) => Sq(a.X-b.X)+Sq(a.Y-b.Y)+Sq(a.Z-b.Z);

    public Shell(int count,float scale,float layer)
    {
        size=scale;
        Radius=.15f;
        // Inset the centre surface by the projected thickness of the packed pigs.
        length=Max(.3f,GiantLength*size-.33f);
        width=Max(.2f,GiantWidth*size-.28f);
        height=Max(.14f,GiantHeight*size-.28f);
        if (count<128)
        {
            for (int i=0;i<count;i++)
            {
                float u=(i+.5f)/count;
                var section=Profile.At(u);
                SinCos(i*2.399963f,out float sin,out float cos);
                float top=section.Back, bottom=section.Belly;
                float y=.14f+(top+bottom+cos*(top-bottom))*height/.96f;
                Visible.Add(new Spot(sin*section.Radius*width/.6f,y-Height/2,
                    (.5f-u)*length,0,i%4,false));
            }
            return;
        }
        float step=.152f;
        do
        {
            Visible.Clear();
            cover=0; legs=0;
            BuildRings(step);
            // Minimum inradius over all rotations of the packed hull, plus 2 mm margin.
            Radius=Max(.15f,(cover+.002f)/.7946f);
            if (count>=512) Features();
            if (count>=1000) Legs();
            if (Visible.Count<=count && (count<10000 || Visible.Count*2-legs<=count-300)) break;
            step*=1.1f;
        } while (true);
        int end=Visible.Count;
        float shrink=1-.10f/size;
        for (int i=0;i<end && Visible.Count<count;i++)
        {
            Spot p=Visible[i];
            if (p.Part != 1 && p.Part != 2) continue;
            Visible.Add(p.Part==2
                ? p with { X=p.X-(p.X>0 ? .095f : -.095f), Depth=layer }
                : p with { X=p.X*shrink, Y=(p.Y+Height/2)*shrink+1.5f*size*(1-shrink)-Height/2,
                    Z=p.Z*shrink, Depth=layer });
        }
    }

    void BuildRings(float step)
    {
        var outline=Profile.Outline;
        Point[] last=Ring(outline[0],step);
        for (int i=1;i<outline.Length;i++)
        {
            Section a=outline[i-1], b=outline[i];
            float dz=length*(b.U-a.U);
            float dy=height*Max(Abs(b.Back-a.Back),Abs(b.Belly-a.Belly))/.48f;
            float dx=width*Abs(b.Radius-a.Radius)/.6f;
            int strips=1+(int)(Sqrt(dx*dx+dy*dy+dz*dz)/step);
            for (int j=1;j<=strips;j++)
            {
                var next=Ring(j==strips ? b : Profile.At(a.U+(b.U-a.U)*j/strips),step);
                Join(last,next);
                last=next;
            }
        }
    }

    static float Bulge(float u,float h)
    {
        float cheek=Max(0,1-Sq((u-.155f)/.134f));
        float hip=Max(0,1-Sq((u-.765f)/.165f));
        float muzzle=Max(0,1-Sq((u-.047f)/.057f));
        return 1+.083f*muzzle*muzzle*Max(0,1-Sq((h+.21f)/.56f))+(.126f*cheek+.078f*hip)*Max(0,1-Sq((h+.32f)/.64f));
    }

    Point[] Ring(Section s,float step)
    {
        float rx=s.Radius*width/.6f, ry=(s.Back-s.Belly)*height/.96f;
        float z=(.5f-s.U)*length;

        float cy=.14f+(s.Back+s.Belly)*height/.96f;

        int count=rx==0 ? 1 : 4*(1+(int)(HalfPi*Max(rx,ry)/step));
        var ring=new Point[count];
        var a=Profile.At(s.U-.008f);
        var b=Profile.At(s.U+.008f);
        float dr=(b.Radius-a.Radius)*width/.6f;
        float top=(b.Back-a.Back)*height/.48f;
        float bottom=(b.Belly-a.Belly)*height/.48f;
        for (int i=0;i<count;i++)
        {
            SinCos(TwoPi*i/count,out float sin,out float cos);
            float h=cos<0 ? cos*Sqrt(1+.36f*sin*sin) : cos;
            float offset=Min(.008f,.01f*rx)*(2*Noise(Visible.Count+271)-1);
            var p=ring[i]=new Point(rx*sin*Bulge(s.U,h),cy+ry*h,z+offset);
            float edge=.022f*(Noise(Visible.Count+803)-.5f)
                +.034f*Sin(5*cos+2*sin+2*s.U)+.016f*Sin(11*cos-3*sin);
            float y=p.Y/size;
            int coat=White;
            if (s.U<.34f+.026f*sin-.052f*cos+edge)
            {
                if (s.U<.36f-.052f*cos+edge && Abs(sin)>.15f+.18f*(1-s.U) && y>.54f) coat=Cream;
            }
            else if (s.U>.643f+.048f*sin+edge && y>.96f+.38f*sin+Sq(s.U-.81f)*14+edge*5)
                coat=sin<-.43f && y>1.95f ? Cream : Brown;
            float dh=cos<0 ? -sin*(.64f+.72f*sin*sin)/Sqrt(1+.36f*sin*sin) : -sin;
            var around=new Axis(rx*cos,ry*dh,0);
            var along=new Axis(dr*sin,.5f*((1+h)*top+(1-h)*bottom),-.016f*length);
            var normal=count==1 ? new Axis(0,0,z>0 ? 1 : -1) : around.Cross(along);
            Visible.Add(new Spot(p.X,p.Y-Height/2,p.Z,0,coat,false,1,Pose.Normal(normal)));
        }
        return ring;
    }

    void Join(Point[] a,Point[] b)
    {
        int n=a.Length,m=b.Length;
        int i=0,j=0;
        while (i<n || j<m)
        {
            var p=a[i%n]; var q=b[j%m];
            if (j==m || (i<n && (2*i+1)*m<=(2*j+1)*n))
                Triangle(p,q,a[++i%n]);
            else Triangle(p,q,b[++j%m]);
        }
    }

    void Triangle(Point p,Point q,Point r)
    {
        float a=D2(p,q),b=D2(q,r),c=D2(r,p);
        float longest=Max(a,Max(b,c));
        // Acute: circumradius. Otherwise the longest edge's midpoint encloses all three.
        float radius=2*longest>=a+b+c ? .5f*Sqrt(longest) :
            Sqrt(a*b*c/(2*(a*b+b*c+c*a)-a*a-b*b-c*c));
        cover=Max(cover,radius);
    }

    float Cheek(float u,float h)
    {
        Section s=Profile.At(u);
        float bottom=s.Belly;
        float v=(2*(h*size-.14f)*.48f/height-s.Back-bottom)/(s.Back-bottom);
        float c2=v<0 ? 2*v*v/(1.36f+Sqrt(Max(0,1.8496f-1.44f*v*v))) : v*v;
        return s.Radius*width/.6f*Bulge(u,v)*Sqrt(Max(0,1-c2));
    }

    void Pair(float x,float y,float z,int colour,int part,Axis normal)
    {
        var p=new Spot(x,y-Height/2,z,0,colour,part is 3 or 4,part,Pose.Normal(normal));
        Visible.Add(p);
        Visible.Add(p with { X=-x,Frame=Pose.Normal(normal with { X=-normal.X }) });
    }

    void Features()
    {
        // Concentric ellipses give the petal a continuous rim. Curl the tip forward.
        int rows=1+(int)(5*size);
        for (int j=0;j<=rows;j++)
        {
            int n=j==0 ? 1 : j*7;
            for (int i=0;i<n;i++)
            {
                SinCos(TwoPi*i/n,out float sin,out float cos);
                float t=.5f+.5f*cos*j/rows, across=sin*j/rows;
                float h=2.53f-.79f*t+.068f*across*t;
                float u=.285f-.063f*t+.062f*across*(.38f+1.04f*t);
                float rim=Sq(t)+Sq(across)*t;
                float lift=.045f+size*(.165f*t+.177f*rim*rim+.067f*t*across);
                float slope=(Cheek(u+.002f,h)-Cheek(u-.002f,h))/(.004f*length);
                float rise=(Cheek(u,h+.01f)-Cheek(u,h-.01f))/(.02f*size);
                Pair(Cheek(u,h)+lift,h*size,(.5f-u)*length,Brown,2,
                    new Axis(1,.21f+.82f*t*t-rise,slope+1.03f*t*across));
            }
        }
        // Orthonormal tangents to the cheek keep the eye round on the sloping face.
        const float eyeU=.112f, eyeY=1.87f;
        float x0=Cheek(eyeU,eyeY);
        float slopeZ=(Cheek(eyeU-.002f,eyeY)-Cheek(eyeU+.002f,eyeY))/(.004f*length);
        float slopeY=(Cheek(eyeU,eyeY+.01f)-Cheek(eyeU,eyeY-.01f))/(.02f*size);
        float az=1/Sqrt(1+slopeZ*slopeZ), ax=slopeZ*az;
        float by=1/Sqrt(1+Sq(slopeY*az)), bx=slopeY*by*az*az, bz=-bx*slopeZ;
        var eyeNormal=new Axis(1,-slopeY,-slopeZ);
        float extent=.152f*size+.011f;
        int rings=1+(int)(extent/.075f);
        for (int j=0;j<=rings;j++)
        {
            float f=j/(float)rings;
            int n=j==0 ? 1 : j*7;
            for (int i=0;i<n;i++)
            {
                SinCos(TwoPi*i/n,out float sin,out float cos);
                float a=extent*f*cos,b=extent*f*sin;
                Pair(x0+Radius+.037f*(1-f*f)+ax*a+bx*b,eyeY*size+by*b,
                    (.5f-eyeU)*length+az*a+bz*b,Black,3,eyeNormal);
            }
        }
        float glint=.077f*size;
        Pair(x0+Radius+.099f+bx*glint,eyeY*size+by*glint,
            (.5f-eyeU)*length+bz*glint,White,4,eyeNormal);
        for(int i=0;i<24*size;i++)
        {
            SinCos(TwoPi*i/(int)(24*size),out float sn,out float cs);
            float a=(extent+.072f)*cs,b=(extent+.061f)*sn;
            Pair(x0+Radius-.013f+ax*a+bx*b,eyeY*size+by*b,(.5f-eyeU)*length+az*a+bz*b,
                Brown,15,eyeNormal);
        }
        // Fit the nose and the fork of the mouth to the same rounded muzzle.
        float tip=.14f+.265f*height/.48f;
        int rowsNose=1+(int)(size*1.65f);
        for(int j=0;j<=rowsNose;j++)
        {
            float t=j/(float)rowsNose;
            for(int i=-j;i<=j;i++)
            {
                float x=.105f*size*i/rowsNose;
                Visible.Add(new Spot(x,tip+(.085f*t-.036f)*size-Height/2,
                    length*.5f+.087f-.36f*x*x/size,0,Brown,false,5,Pose.Normal(new Axis(x,.09f*t,1))));
            }
        }
        int cleft=1+(int)(2.6f*size);
        for(int j=1;j<=cleft;j++)
            Visible.Add(new Spot(0,tip-(.033f+.103f*j/cleft)*size-Height/2,
                length*.5f+.077f-.016f*j/cleft,0,Black,false,15,Pose.Normal(new Axis(0,-.22f,1))));
        for(int j=1;j<=cleft;j++)
        {
            float t=j/(float)cleft;
            Pair(.135f*size*t,tip-(.136f+.022f*t-.043f*t*t)*size,
                length*.5f+.061f-.019f*t*t*size,Black,15,new Axis(.14f*t,-.23f,1));
        }
    }

    // Elliptical sections, from a narrow carpus or hock into the shoulder or hip.
    // X, Y, Z, transverse and longitudinal radii in metres at 10k.
    readonly record struct Joint(float X,float Y,float Z,float W,float R);
    void Legs()
    {
        int start=Visible.Count;
        Leg(true,[new(.82f,.087f,1.21f,.154f,.145f),new(.81f,.29f,1.17f,.168f,.16f),
            new(.82f,.64f,1.04f,.24f,.255f),new(.87f,.98f,1.11f,.303f,.34f),
            new(.89f,1.38f,1.13f,.25f,.28f)]);
        Leg(false,[new(1.09f,.095f,-2.10f,.18f,.175f),new(1.11f,.31f,-2.06f,.204f,.246f),
            new(1.14f,.56f,-1.86f,.306f,.422f),new(1.19f,.90f,-1.59f,.446f,.66f),
            new(1.2f,1.31f,-1.60f,.52f,.745f),new(1.14f,1.79f,-1.67f,.461f,.63f),
            new(1.05f,2.19f,-1.7f,.29f,.40f)]);
        legs=Visible.Count-start;
    }

    void Leg(bool front,Joint[] path)
    {
        float body=Surface.Scales(size)[14];
        int row=0;
        for(int j=1;j<path.Length;j++)
        {
            Joint a=path[j-1],b=path[j];
            float scale=body*(.76f+.24f*Min(1,a.Y/.74f));
            float span=(b.Y-a.Y+.64f*Abs(b.Z-a.Z))*size;
            int rows=Subdivisions(span/(.146f*scale));
            for(int r=0;r<rows;r++,row++)
            {
                float t=r/(float)rows;
                float w=a.W+t*(b.W-a.W),l=a.R+t*(b.R-a.R);
                int n=Subdivisions(Pi*(w+l)*size/(.104f*scale));
                for(int k=0;k<n;k++)
                {
                    int seed=631*row+13*k;
                    SinCos(TwoPi*(k+.382f*row+.33f*(Noise(seed)-.5f))/n,out float sn,out float cs);
                    float v=t+.46f*(Noise(seed+7)-.5f)/rows;
                    float y=a.Y+v*(b.Y-a.Y),x=a.X+v*(b.X-a.X),z=a.Z+v*(b.Z-a.Z);
                    float px=x+(a.W+v*(b.W-a.W))*sn,pz=z+(a.R+v*(b.R-a.R))*cs;
                    if(y>1.04f && px<(front?.93f:1.25f)) continue;
                    int colour=y<.21f ? Brown : front ? White : (y>.83f+.21f*cs ? Brown : Cream);
                    float slope=-(sn*(b.X-a.X)+cs*(b.Z-a.Z)+Sq(sn)*(b.W-a.W)+Sq(cs)*(b.R-a.R))/(b.Y-a.Y);
                    Pair(px*size,Max(.116f*scale,y*size),pz*size,colour,14,new Axis(sn,Clamp(slope,-.67f,.67f),cs));
                }
            }
        }
        // A fleshy metacarpus fans out into short overlapping digits.
        int toes=front?4:3;
        float stub=Clamp(2-size,0,1);
        float sole=(front?.51f:.79f)*(1-.17f*stub);
        for(int i=0;i<toes;i++)
        {
            float digit=i-.5f*(toes-1), end=(sole-.03f*digit*digit)*size;
            int count=Subdivisions(end/(.093f*size));
            for(int j=0;j<=count;j++)
            {
                float t=j/(float)count;
                float dx=digit*(front?.111f:.151f)*(.63f+.57f*t*t);
                Pair((path[0].X+dx)*size,.061f,path[0].Z*size+t*end,j==count?White:Brown,6,new Axis(0,1,0));
                if(j<count)
                    Pair((path[0].X+dx*.91f)*size,.061f+size*(.091f-.052f*t*t),
                        path[0].Z*size+(j+.35f)*end/count,Brown,6,new Axis(.12f*digit,1,.15f));
            }
        }
    }

    static int Subdivisions(float span) => 1+(int)span;
}
