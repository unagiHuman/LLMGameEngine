using System.Security.Cryptography;
using System.Text.Json;
using Engine.Development;

namespace Samples.PhysicsController;

/// <summary>Short, synthetic-clock checks. No sleeping, wall-clock sampling, or rendering.</summary>
internal static class FixedStepLoopChecks
{
    internal static int Run(string[] args)
    {
        string output=args.SkipWhile(a=>a!="--output").Skip(1).First();
        if(Path.Exists(output))throw new ArgumentException("Output must be new.");
        Directory.CreateDirectory(output);
        var checks=new List<string>();
        string? finalGameHash=null,finalOwnerHash=null;
        int zeroFrames=0,multipleFrames=0,largestBatch=0;
        void Check(string name,bool valid){if(!valid)throw new DevelopmentException(name);checks.Add(name);}
        void Refused(string name,Action action,Func<bool> unchanged)
        {
            bool rejected=false;
            try{action();}catch(Exception e)when(e is ArgumentOutOfRangeException or InvalidOperationException or DevelopmentException){rejected=true;}
            Check(name,rejected&&unchanged());
        }
        static bool Near(double a,double b)=>Math.Abs(a-b)<=1e-12;
        static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
        static long Logic(long score,long delta)=>checked(score+delta);
        static DevelopmentOwner StepBatch(DevelopmentOwner owner,int count,Func<long,long,long> logic)
        {
            // One host batch preserves the original per-Step game command/revision semantics.
            return owner.PrepareFixedSteps(count,logic);
        }
        try
        {
            Refused("zero-frequency-refused",()=>_ = new DevelopmentFixedStepLoop(0,64),()=>true);
            Refused("zero-tick-rate-refused",()=>_ = new DevelopmentFixedStepLoop(1000,0),()=>true);
            Refused("zero-catchup-cap-refused",()=>_ = new DevelopmentFixedStepLoop(1000,64,0),()=>true);

            var exact=new DevelopmentFixedStepLoop(64000,64);
            var first=exact.Advance(9000);
            Check("first-clock-sample-only-anchors",first==new DevelopmentFixedStepFrame(0,0,0,0,0)&&exact.PendingStepCount==0);
            var less=exact.Advance(9999);
            Check("sub-timestep-frame-runs-zero-steps",less.StepCount==0&&Near(less.InterpolationAlpha,.999));
            var due=exact.Advance(10000);
            Check("exact-timestep-boundary-offers-one",due.StepCount==1&&due.InterpolationAlpha==0);
            Refused("excess-consumption-does-not-change-debt",()=>exact.ConsumeSteps(2),()=>exact.PendingStepCount==1&&exact.InterpolationAlpha==0);
            Refused("zero-consumption-refused-without-change",()=>exact.ConsumeSteps(0),()=>exact.PendingStepCount==1);
            Refused("negative-consumption-refused-without-change",()=>exact.ConsumeSteps(-1),()=>exact.PendingStepCount==1);
            Refused("reversed-clock-refused-before-mutation",()=>exact.Advance(9999),()=>exact.Advance(10000).StepCount==1);
            Refused("negative-clock-refused-before-mutation",()=>exact.Advance(-1),()=>exact.Advance(10000).StepCount==1);
            exact.ConsumeStep();
            Check("successful-step-alone-consumes-one-timestep",exact.Advance(10000).StepCount==0);
            Refused("undue-step-refused-without-change",exact.ConsumeStep,()=>exact.PendingStepCount==0);
            var several=exact.Advance(13500);
            Check("slow-render-frame-offers-several-fixed-steps",several.StepCount==3&&Near(several.InterpolationAlpha,.5));
            exact.ConsumeSteps(2);
            Check("partial-success-retains-unconsumed-step",exact.PendingStepCount==1&&Near(exact.InterpolationAlpha,.5));
            exact.ConsumeStep();
            Check("successful-batch-retains-only-fraction",exact.Advance(13500).StepCount==0&&Near(exact.InterpolationAlpha,.5));

            // Frequency deliberately does not divide TickHz. The oracle is total rational
            // elapsed time, rather than a rounded per-Tick timestamp duration.
            const long frequency=1009;
            var rational=new DevelopmentFixedStepLoop(frequency,64);
            rational.Advance(0);
            long timestamp=0;int steps=0,frames=0;
            int[] parts=[3,21,70,2,40,12,100,1,33,83];
            while(timestamp<frequency)
            {
                timestamp=Math.Min(frequency,timestamp+parts[frames++%parts.Length]);
                var frame=rational.Advance(timestamp);
                int expectedDue=(int)(timestamp*64/frequency)-steps;
                Check($"rational-clock-frame-{frames}-integer-credit",frame.StepCount==expectedDue&&Near(frame.InterpolationAlpha,(double)(timestamp*64%frequency)/frequency)&&frame.DiscardedElapsedSeconds==0);
                if(frame.StepCount>0){rational.ConsumeSteps(frame.StepCount);steps+=frame.StepCount;}
            }
            Check("one-second-is-exactly-64-ticks-at-nondivisible-clock",steps==64&&rational.PendingStepCount==0&&rational.InterpolationAlpha==0);

            var capped=new DevelopmentFixedStepLoop(6400,64,8);
            capped.Advance(0);
            var stall=capped.Advance(2050);
            Check("long-stall-caps-catchup-at-eight-and-reports-drop",stall.StepCount==8&&Near(stall.CappedElapsedSeconds,.125)&&Near(stall.DiscardedElapsedSeconds,1250d/6400)&&Near(stall.ElapsedSeconds,2050d/6400));
            Check("dropped-time-is-accumulated-as-host-diagnostic",Near(capped.TotalDiscardedElapsedSeconds,stall.DiscardedElapsedSeconds));
            capped.ConsumeSteps(8);
            Check("dropped-stall-does-not-leave-unbounded-backlog",capped.Advance(2050).StepCount==0&&capped.InterpolationAlpha==0);
            Check("post-stall-new-timestep-still-runs",capped.Advance(2150).StepCount==1);
            capped.Pause(2150);
            Check("pause-clears-offered-debt",capped.IsPaused&&capped.PendingStepCount==0&&capped.InterpolationAlpha==0);
            var paused=capped.Advance(10000);
            Check("paused-wall-time-never-becomes-physics-debt",paused.StepCount==0&&paused.InterpolationAlpha==0&&paused.DiscardedElapsedSeconds==0);
            Refused("paused-consumption-refused",capped.ConsumeStep,()=>capped.IsPaused&&capped.PendingStepCount==0);
            capped.Resume(10000);
            Check("resume-rebases-instead-of-catching-up-pause",!capped.IsPaused&&capped.Advance(10000).StepCount==0);
            Check("resume-first-fraction-starts-from-zero",Near(capped.Advance(10050).InterpolationAlpha,.5));
            double heldDiscard=capped.TotalDiscardedElapsedSeconds;
            Refused("backward-pause-keeps-running-remainder",()=>capped.Pause(10049),()=>!capped.IsPaused&&Near(capped.InterpolationAlpha,.5)&&capped.TotalDiscardedElapsedSeconds==heldDiscard);
            capped.Pause(10050);capped.Resume(10100);
            Check("pause-resume-clears-fraction-and-preserves-diagnostic",capped.InterpolationAlpha==0&&capped.TotalDiscardedElapsedSeconds==heldDiscard);
            capped.Reset(0,paused:true);
            Check("new-epoch-reset-can-rebase-clock-and-clears-diagnostics",capped.IsPaused&&capped.PendingStepCount==0&&capped.TotalDiscardedElapsedSeconds==0&&capped.Advance(10000).StepCount==0);
            capped.Resume(10000);
            Check("reset-paused-epoch-has-no-old-debt",capped.Advance(10100).StepCount==1);
            capped.Reset(10);
            Refused("invalid-reset-does-not-change-epoch",()=>capped.Reset(-1,true),()=>!capped.IsPaused&&capped.Advance(10).StepCount==0);

            var large=new DevelopmentFixedStepLoop(long.MaxValue,1);
            large.Advance(0);var almost=large.Advance(long.MaxValue-1);
            Check("large-clock-fraction-cannot-round-up-to-one",almost.StepCount==0&&almost.InterpolationAlpha>=0&&almost.InterpolationAlpha<1);
            Check("large-clock-exact-boundary-is-not-lost",large.Advance(long.MaxValue).StepCount==1);
            large.ConsumeStep();
            var wide=new DevelopmentFixedStepLoop(long.MaxValue,int.MaxValue,int.MaxValue);
            wide.Advance(0);var wideFrame=wide.Advance(long.MaxValue);
            Check("wide-integer-clock-credit-does-not-overflow",wideFrame.StepCount==int.MaxValue&&wideFrame.InterpolationAlpha==0&&wideFrame.DiscardedElapsedSeconds==0);
            wide.ConsumeSteps(int.MaxValue);
            Check("wide-successful-credit-consumption-is-exact",wide.PendingStepCount==0);

            var seed=new DevelopmentOwner(new RagdollGame(mixed:true,converged:true),"fixed-step-loop-checks");
            seed=seed.Prepare(new("ragdoll-physics",[]),Logic);
            seed=seed.Prepare(new("box-hit",[]),Logic);
            seed=seed.Prepare(new("ragdoll-hit",[]),Logic);
            seed=seed.Prepare(new("play",[]),Logic);
            Check("two-distinct-pending-impulses-staged-before-physics",((RagdollGame)seed.Game).PendingImpulseCount==2);
            var manual=seed;var scheduled=seed;
            var realLoop=new DevelopmentFixedStepLoop(64000,64);
            realLoop.Advance(0);
            long clock=0;int manualTicks=0,frameNumber=0;
            int[] renderParts=[4000,0,200,2800,7000,1000,4500,500,6500];
            while(clock<64000)
            {
                clock=Math.Min(64000,clock+renderParts[frameNumber++%renderParts.Length]);
                var frame=realLoop.Advance(clock);
                int target=(int)(clock/1000);
                while(manualTicks<target){manual=manual.Prepare(new("step",[]),Logic);manualTicks++;}
                if(frame.StepCount==0)zeroFrames++;
                else
                {
                    if(frame.StepCount>1)multipleFrames++;
                    largestBatch=Math.Max(largestBatch,frame.StepCount);
                    var candidate=StepBatch(scheduled,frame.StepCount,Logic);
                    scheduled=candidate;realLoop.ConsumeSteps(frame.StepCount);
                }
                Check($"mixed-frame-{frameNumber}-complete-owner-and-game-exact",frame.DiscardedElapsedSeconds==0&&manual.Save().AsSpan().SequenceEqual(scheduled.Save())&&manual.Game.Save().AsSpan().SequenceEqual(scheduled.Game.Save()));
                if(frameNumber==1)Check("pending-impulses-consumed-on-first-step-of-catchup-only",((RagdollGame)scheduled.Game).PendingImpulseCount==0&&scheduled.Game.Tick==4);
            }
            var final=(RagdollGame)scheduled.Game;
            Check("irregular-play-frames-equal-64-manual-fixed-ticks",manualTicks==64&&final.Tick==64&&final.PhysicsTick==64&&final.EcsTick==64&&final.Score==64&&zeroFrames>0&&multipleFrames>0&&largestBatch<=8);
            finalGameHash=Hash(final.Save());finalOwnerHash=Hash(scheduled.Save());
            Check("host-checkpoint-remains-canonical-after-catchup",DevelopmentOwner.Load(scheduled.Save(),new RagdollGame(mixed:true,converged:true),Logic).Save().AsSpan().SequenceEqual(scheduled.Save()));

            // Fail after the first candidate Step, while accepted state and host time
            // still belong to the old owner. The retry must consume each hit only once.
            var failureLoop=new DevelopmentFixedStepLoop(64000,64);failureLoop.Advance(0);
            int count=failureLoop.Advance(4000).StepCount,calls=0;
            byte[] held=seed.Save();bool batchRefused=false;
            try{_ = StepBatch(seed,count,(score,delta)=>++calls==2?throw new DevelopmentException("EXPECTED_SECOND_STEP_REFUSAL"):Logic(score,delta));}
            catch(DevelopmentException e)when(e.Message=="EXPECTED_SECOND_STEP_REFUSAL"){batchRefused=true;}
            Check("failed-catchup-after-candidate-step-keeps-complete-accepted-owner",batchRefused&&calls==2&&held.AsSpan().SequenceEqual(seed.Save())&&((RagdollGame)seed.Game).PendingImpulseCount==2);
            Check("failed-catchup-consumes-no-clock-credit",failureLoop.PendingStepCount==4&&failureLoop.Advance(4000).StepCount==4);
            var retried=StepBatch(seed,count,Logic);failureLoop.ConsumeSteps(count);
            var expected=seed;for(int i=0;i<count;i++)expected=expected.Prepare(new("step",[]),Logic);
            Check("retry-after-refusal-is-exact-manual-owner-with-no-repeated-hit",retried.Save().AsSpan().SequenceEqual(expected.Save())&&((RagdollGame)retried.Game).PendingImpulseCount==0&&failureLoop.PendingStepCount==0);

            WriteReport("passed",null);
            return 0;
        }
        catch(Exception e){WriteReport("failed",e.ToString());throw;}

        void WriteReport(string status,string? failure)
        {
            using var stream=File.Create(Path.Combine(output,"report.json"));
            using var writer=new Utf8JsonWriter(stream,new(){Indented=true});
            writer.WriteStartObject();writer.WriteString("status",status);writer.WriteNumber("count",checks.Count);
            writer.WriteString("scope","synthetic external clock; fixed 64Hz real mixed converged game; no sleep/GPU/timing benchmark");
            writer.WriteNumber("tickHz",64);writer.WriteNumber("maximumCatchUpSteps",8);writer.WriteNumber("gameTicks",64);
            writer.WriteNumber("zeroStepFrames",zeroFrames);writer.WriteNumber("multipleStepFrames",multipleFrames);writer.WriteNumber("largestBatch",largestBatch);
            if(finalGameHash is not null)writer.WriteString("finalGameSha256",finalGameHash);
            if(finalOwnerHash is not null)writer.WriteString("finalOwnerSha256",finalOwnerHash);
            writer.WriteStartArray("checks");foreach(string name in checks)writer.WriteStringValue(name);writer.WriteEndArray();
            if(failure is not null)writer.WriteString("failure",failure);
            writer.WriteEndObject();
        }
    }
}
