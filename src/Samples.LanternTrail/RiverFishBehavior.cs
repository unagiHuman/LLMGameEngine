namespace Samples.LanternTrail;

public enum RiverBehavior { Hold, Feed, Return, Alert, Flee }
public sealed record RiverFish(RiverPoint Home,int InitialHunger=7600,int Caution=1100,uint Seed=71,int HalfLength=230,int Radius=120);
public sealed class RiverFishState
{
    public RiverPoint Position,Previous,Heading=new(0,0,1024),PreviousHeading=new(0,0,1024),SwimVelocity,Velocity,Home,Refuge;
    public int Hunger,Alert,Fatigue,TargetFood,ModeTicks,LastStimulus,PendingThreat,ReactionTick=-1,ShelterTicks,Meals,HomeVersion;
    public uint RandomState;
    public int TailPhase;
    public RiverBehavior Behavior;
    public string Reason="low-cost-station";
    public RiverFishState(RiverFish definition)
    {
        Position=Previous=Home=definition.Home;Hunger=definition.InitialHunger;RandomState=definition.Seed;
        Refuge=new(-650+(int)(NextIndividualRandom()%161)-80,definition.Home.Y-30,1500);
    }
    private uint NextIndividualRandom(){uint x=RandomState==0?71:RandomState;x^=x<<13;x^=x>>17;x^=x<<5;return RandomState=x;}
    internal void Change(RiverBehavior mode,string reason)
    {if(Behavior!=mode){ModeTicks=0;Behavior=mode;}Reason=reason;}
    // This update has no pointer, aim or click argument. Only world food/current/stimuli are perceived.
    internal void Step(RiverFish definition,RiverHabitat habitat,long tick)
    {
        Previous=Position;PreviousHeading=Heading;ModeTicks++;Hunger=Math.Min(10000,Hunger+2);Alert=Math.Max(0,Alert-13);
        int sensed=habitat.PerceivedThreat(Position,definition.Caution,LastStimulus,out int id);LastStimulus=id;
        if(sensed>0){PendingThreat=Math.Max(PendingThreat,sensed);if(ReactionTick<0)ReactionTick=checked((int)tick+8);}
        if(ReactionTick>=0&&tick>=ReactionTick){Alert=Math.Max(Alert,PendingThreat);PendingThreat=0;ReactionTick=-1;}
        if(Alert>=6200&&Behavior!=RiverBehavior.Flee)
        {
            Change(RiverBehavior.Flee,"nearby-world-disturbance");TargetFood=0;ShelterTicks=0;
            // Once frightened, change the station rather than repeating the same exposed route.
            HomeVersion++;Home=new((Home.X>0?-1250:650)+(int)(NextIndividualRandom()%121)-60,Home.Y,-650);
        }
        else if(Alert>=2600&&Behavior is not(RiverBehavior.Flee or RiverBehavior.Alert))
        {Change(RiverBehavior.Alert,"uncertain-local-threat");TargetFood=0;}
        if(Fatigue>6000&&Alert<1300&&Behavior==RiverBehavior.Hold&&ModeTicks>=64&&habitat.Rocks.Length>0)
        {
            var rock=habitat.Rocks[0];var resting=new RiverPoint(rock.Center.X,Home.Y,rock.Center.Z-1100);
            if(Home!=resting){Home=resting;HomeVersion++;Change(RiverBehavior.Return,"fatigue-prefers-slower-lee");}
        }
        var food=habitat.Food.FirstOrDefault(f=>f.Active&&f.Id==TargetFood);
        if(Behavior==RiverBehavior.Flee)
        {
            if(RiverMath.Distance(Position,Refuge)<200)ShelterTicks++;
            if(Alert<1500&&ShelterTicks>=100){Change(RiverBehavior.Return,"quiet-after-shelter");ShelterTicks=0;}
        }
        else if(Behavior==RiverBehavior.Alert)
        {if(Alert<1300&&ModeTicks>=48)Change(RiverBehavior.Return,"threat-decayed");}
        else if(Behavior==RiverBehavior.Feed)
        {
            if(food is null){TargetFood=0;Change(RiverBehavior.Return,"food-gone");}
            else if(RiverMath.Distance(Position,food.Position)<210)
            {food.Active=false;Meals++;Hunger=Math.Max(0,Hunger-4200);TargetFood=0;Change(RiverBehavior.Return,"meal-complete");}
            else if(ModeTicks>200||RiverMath.Distance(Position,Home)>2200||Fatigue>8500)
            {TargetFood=0;Change(RiverBehavior.Return,"pursuit-cost-exceeded");}
        }
        else
        {
            if(Behavior==RiverBehavior.Return&&RiverMath.Distance(Position,Home)<130)Change(RiverBehavior.Hold,"back-at-low-cost-station");
            // Hysteresis: a selected target survives at least the short approach; choices are not random headings.
            if((Behavior==RiverBehavior.Hold&&ModeTicks>=30||Behavior==RiverBehavior.Return&&ModeTicks>=70)&&Alert<1300)
            {
                RiverFood? best=null;int bestScore=650;
                foreach(var f in habitat.Food)if(f.Active)
                {
                    int distance=RiverMath.Distance(Position,f.Position);if(distance>1700||habitat.Obscured(Position,f.Position))continue;
                    var flow=habitat.FlowAt(f.Position);int score=Hunger*8/10-distance*2-RiverMath.Length(flow)*22-Fatigue-Alert;
                    if(score>bestScore){best=f;bestScore=score;}
                }
                if(best is not null){TargetFood=best.Id;food=best;Change(RiverBehavior.Feed,"food-value-exceeds-travel-and-risk");}
            }
        }
        RiverPoint goal=Behavior switch
        {
            RiverBehavior.Feed when food is not null=>food.Position,
            RiverBehavior.Flee=>Refuge,
            RiverBehavior.Alert=>new(Home.X,Home.Y,Home.Z+180),
            _=>Home
        };
        var toward=RiverMath.Subtract(goal,Position);int distanceToGoal=RiverMath.Length(toward);
        int maxSpeed=Behavior switch{RiverBehavior.Flee=>42,RiverBehavior.Feed=>30,RiverBehavior.Return=>22,RiverBehavior.Alert=>13,_=>10};
        var water=habitat.FlowAt(Position);
        // Route around rock shoulders before applying a bounded continuous turn.
        foreach(var rock in habitat.Rocks)
        {
            int clearance=Math.Max(rock.Radius.X,rock.Radius.Z)+definition.HalfLength+definition.Radius+110;
            if(SpearWorld.Sweep(Position,goal,rock.Center,rock.Center,new(clearance,rock.Radius.Y+definition.Radius,clearance)) is not null)
            {
                int side=Position.X>=rock.Center.X?1:-1;
                var waypoint=new RiverPoint(rock.Center.X+side*(clearance+180),goal.Y,rock.Center.Z+(goal.Z>=rock.Center.Z?clearance+250:-clearance-250));
                toward=RiverMath.Subtract(waypoint,Position);break;
            }
        }
        int desiredSpeed=Math.Min(maxSpeed,Math.Max(0,distanceToGoal/9));
        var worldDesired=RiverMath.Direction(toward,desiredSpeed);
        var swimDesired=RiverMath.Subtract(worldDesired,water);
        // Holding station faces upstream even when world velocity is almost zero.
        var desiredHeading=RiverMath.Direction(new(swimDesired.X,0,swimDesired.Z));
        int cross=Heading.X*desiredHeading.Z-Heading.Z*desiredHeading.X,dot=Heading.X*desiredHeading.X+Heading.Z*desiredHeading.Z;
        const int cosine=16368,sine=715;
        if(dot>1047000)Heading=desiredHeading;
        else
        {
            int sign=cross>=0?1:-1;
            Heading=RiverMath.Direction(new((Heading.X*cosine-Heading.Z*sine*sign)/16384,0,(Heading.X*sine*sign+Heading.Z*cosine)/16384));
        }
        int swimSpeed=Math.Min(54,RiverMath.Length(swimDesired));
        int alignment=Math.Max(0,Heading.X*desiredHeading.X+Heading.Z*desiredHeading.Z)/1024;swimSpeed=swimSpeed*(256+768*alignment/1024)/1024;
        var desired=new RiverPoint(Heading.X*swimSpeed/1024,Math.Clamp(swimDesired.Y,-4,4),Heading.Z*swimSpeed/1024);
        static int Accelerate(int current,int target)=>current+Math.Clamp(target-current,-2,2);
        SwimVelocity=new(Accelerate(SwimVelocity.X,desired.X),Accelerate(SwimVelocity.Y,desired.Y),Accelerate(SwimVelocity.Z,desired.Z));
        var next=RiverMath.Add(Position,RiverMath.Add(SwimVelocity,water));
        next=new(Math.Clamp(next.X,-2650,2650),Math.Clamp(next.Y,-620,-210),Math.Clamp(next.Z,-2450,2550));
        foreach(var rock in habitat.Rocks)
        {
            int radius=Math.Max(rock.Radius.X,rock.Radius.Z)+definition.HalfLength+definition.Radius+30;
            var away=new RiverPoint(next.X-rock.Center.X,0,next.Z-rock.Center.Z);
            if(RiverMath.Length(away)<radius)
            {var outward=RiverMath.Direction(away,radius+2);next=new(rock.Center.X+outward.X,next.Y,rock.Center.Z+outward.Z);}
        }
        Position=next;Velocity=RiverMath.Subtract(Position,Previous);
        // Load follows swimming relative to water. A fish can work while visually stationary.
        int effort=RiverMath.Length(SwimVelocity);TailPhase=(TailPhase+360+effort*28)&65535;Fatigue=Math.Clamp(Fatigue+(effort>24?3:effort>12?1:-2),0,10000);
        if(Fatigue>6500&&Behavior==RiverBehavior.Hold){Reason="rest-in-lee";}
    }
}
