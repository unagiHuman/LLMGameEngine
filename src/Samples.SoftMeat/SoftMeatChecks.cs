using System.Numerics;
using Engine.Core.Jobs;

namespace Samples.SoftMeat;

public sealed record SoftMeatCheck(string Name,bool Passed,string Detail);
public static class SoftMeatChecks
{
    public static SoftMeatCheck[] Run()=>Run(null);
    public static SoftMeatCheck[] Run(JobScheduler? scheduler)
    {
        var rows=new List<SoftMeatCheck>();
        void Check(string name,bool passed,string detail)=>rows.Add(new(name,passed,detail));
        var initial=new SoftMeatModel(); var baseline=initial.Inspect();
        Check("initial-connected-finite",initial.PieceCount==1&&baseline.IsFinite&&baseline.MinimumVolumeRatio>.999999,"One connected coarse tetrahedral chunk; positive rest orientation.");
        Check("initial-conforming-volume-and-surface",initial.InspectTopology().IsConforming,initial.InspectTopology().ToString());
        var deformation=new SoftMeatModel();
        bool grabbed=deformation.TryGrab(new(0,.67f,2),new(0,0,-1),out var hit);
        if(grabbed) deformation.MoveGrab(hit+new Vector3(.12f,.22f,0));
        for(int i=0;i<90;i++) deformation.Step(SoftMeatModel.FixedStep,scheduler);
        var pulled=deformation.Inspect();
        Check("grab-deforms-live-volume",grabbed&&pulled.IsFinite&&pulled.MaximumStrain>.015,$"Barycentric grab deforms current volume; strain={pulled.MaximumStrain:G5}, minimum volume ratio={pulled.MinimumVolumeRatio:G5}.");
        deformation.ReleaseGrab(); for(int i=0;i<90;i++) deformation.Step(SoftMeatModel.FixedStep,scheduler);
        Check("release-floor-finite",deformation.Inspect().IsFinite&&deformation.Bounds.Minimum.Y>=SoftMeatModel.FloorHeight-1e-5,"Release advances the same soft-body state on the .50m table top.");

        var partial=new SoftMeatModel();
        var part=partial.CutSweep(new(.037f,.68f,-.3f),new(.037f,.68f,.3f),new(.037f,.85f,-.3f),new(.037f,.85f,.3f));
        var partialData=partial.ExportSurface();
        Check("finite-partial-incision-attached",part.Accepted&&partial.PieceCount==1&&partialData.CutIndices.Length>0,
            $"Finite upper sweep: accepted={part.Accepted}, reason={part.Reason}, affected={part.AffectedTets}, pieces={partial.PieceCount}; untouched lower material retains attachment.");
        Check("partial-real-surface-update",part.Accepted&&partial.NodeCount>initial.NodeCount&&partialData.Indices.Length!=initial.ExportSurface().Indices.Length,"Conforming plane refinement updates exterior triangles; only finite touched faces become exposed cut faces.");
        Check("partial-conforming-volume-and-surface",part.Accepted&&partial.InspectTopology().IsConforming,partial.InspectTopology().ToString());
        var completed=FullCut(partial,.037f);
        Check("partial-incision-continued-to-separation",completed.Accepted&&partial.PieceCount==2,$"Continuation accepted={completed.Accepted}, reason={completed.Reason}, pieces={partial.PieceCount}.");
        Check("continued-cut-conforming-volume-and-surface",completed.Accepted&&partial.InspectTopology().IsConforming,partial.InspectTopology().ToString());

        var full=new SoftMeatModel(); var first=FullCut(full,.037f);
        Check("complete-cut-two-soft-pieces",first.Accepted&&full.PieceCount==2,$"Accepted={first.Accepted}, reason={first.Reason}, affected={first.AffectedTets}, pieces={full.PieceCount}.");
        var after=full.Inspect();
        Check("cut-rest-volume-and-mass-conserved",Math.Abs(after.RestVolume-baseline.RestVolume)<1e-10&&Math.Abs(after.Mass-baseline.Mass)<1e-7,"Rest geometry, interpolated node state and tetrahedral lumped mass retain the initial material.");
        var second=FullCut(full,-.113f);
        Check("repeated-cut-adds-piece",first.Accepted&&second.Accepted&&full.PieceCount==3,$"Second cut accepted={second.Accepted}, reason={second.Reason}, pieces={full.PieceCount}.");
        Check("repeated-cut-conforming-volume-and-surface",first.Accepted&&second.Accepted&&full.InspectTopology().IsConforming,full.InspectTopology().ToString());
        for(int i=0;i<120;i++) full.Step(SoftMeatModel.FixedStep,scheduler);
        Check("all-fragments-remain-soft-finite",full.Inspect().IsFinite&&full.PieceCount==3&&full.TetCount>initial.TetCount,"All fragments retain tetrahedral constraints; no rigid replacement after cutting.");

        var old=full.StateFingerprint(); long revision=full.TopologyRevision;
        var invalid=full.CutSweep(Vector3.Zero,Vector3.Zero,Vector3.Zero,Vector3.Zero);
        Check("degenerate-cut-old-state-held",!invalid.Accepted&&old==full.StateFingerprint()&&revision==full.TopologyRevision,invalid.Reason);
        var outside=full.CutSweep(new(2,2,2),new(2,2,3),new(2,3,2),new(2,3,3));
        Check("finite-sweep-outside-does-not-cut",!outside.Accepted&&old==full.StateFingerprint(),outside.Reason);
        var tiny=new SoftMeatModel(); string tinyState=tiny.StateFingerprint(); var sliver=FullCut(tiny,-.35999f);
        Check("tiny-element-cut-old-state-held",!sliver.Accepted&&sliver.Reason.Contains("TINY_ELEMENT",StringComparison.Ordinal)&&tinyState==tiny.StateFingerprint(),sliver.Reason);

        var aligned=new SoftMeatModel(); var onFace=FullCut(aligned,0);
        Check("cut-aligned-to-original-faces",onFace.Accepted&&aligned.PieceCount==2,$"Aligned cut accepted={onFace.Accepted}, reason={onFace.Reason}, pieces={aligned.PieceCount}.");
        string cutState=aligned.StateFingerprint(); var redundant=FullCut(aligned,0);
        Check("same-cut-does-not-recut-separated-material",!redundant.Accepted&&aligned.StateFingerprint()==cutState,redundant.Reason);
        var facePartial=new SoftMeatModel();
        var faceIncision=facePartial.CutSweep(new(0,.70f,.005f),new(0,.70f,.035f),new(0,.74f,.005f),new(0,.74f,.035f));
        Check("grid-face-interior-incision-attached",faceIncision.Accepted&&facePartial.PieceCount==1&&facePartial.NodeCount>initial.NodeCount,
            $"Finite face-interior cut accepted={faceIncision.Accepted}, reason={faceIncision.Reason}, nodes={facePartial.NodeCount}, pieces={facePartial.PieceCount}; conforming face centers genuinely separate.");
        Check("grid-face-interior-conforming-crack-tip",faceIncision.Accepted&&facePartial.InspectTopology().IsConforming,facePartial.InspectTopology().ToString());
        var faceComplete=FullCut(facePartial,0);
        Check("grid-face-interior-incision-can-complete",faceComplete.Accepted&&facePartial.PieceCount==2,
            $"Continuation accepted={faceComplete.Accepted}, reason={faceComplete.Reason}, pieces={facePartial.PieceCount}.");
        var rotated=new SoftMeatModel(); var center=new Vector3(.021f,.65f,.011f);
        var normal=Vector3.Normalize(new Vector3(1,.12f,.32f)); var u=Vector3.Normalize(Vector3.Cross(normal,Vector3.UnitY))*.6f; var v=Vector3.Cross(normal,u)*.7f;
        var oblique=rotated.CutSweep(center-u-v,center+u-v,center-u+v,center+u+v);
        Check("arbitrary-oblique-cut",oblique.Accepted&&rotated.PieceCount==2,$"Oblique finite sweep accepted={oblique.Accepted}, reason={oblique.Reason}, pieces={rotated.PieceCount}.");
        var progressive=Cycle(false,scheduler); var committed=Cycle(true,scheduler);
        Check("progressive-600-frame-numerical-bounds",progressive.Stable,progressive.Detail);
        Check("progressive-600-frame-actual-three-pieces",progressive.Pieces==3&&progressive.Accepted>=3,progressive.Detail);
        Check("stroke-end-600-frame-numerical-bounds",committed.Stable,committed.Detail);
        Check("stroke-end-600-frame-actual-three-pieces",committed.Pieces==3&&committed.Accepted==3,committed.Detail);
        rows.AddRange(RunSlice(scheduler));
        return rows.ToArray();
    }

    public static SoftMeatCheck[] RunSlice()=>RunSlice(null);
    public static SoftMeatCheck[] RunSlice(JobScheduler? scheduler)
    {
        var rows=new List<SoftMeatCheck>();
        foreach(double thickness in new[]{.010,.015,.020})
        {
            var model=SoftMeatModel.CreateSliceBlock(thickness);var initial=model.Inspect();
            string prePush=model.StateFingerprint();bool noEarlyPush=!model.ApplyBladePush()&&prePush==model.StateFingerprint();
            bool pushed=false,stable=true;int detachedFrame=-1,settledAt=-1,settledFrames=0;
            double peakBend=0,peakRigidRms=0,penetration=0,minRatio=1;
            for(int frame=0;frame<600;frame++)
            {
                if(frame is >=60 and <=120)
                {
                    float x=(float)model.SlicePlaneX,y0=.60f-(frame-60)*.11f/60,y1=.60f-(frame+1-60)*.11f/60;
                    model.CutSweep(new(x,y0,.07f),new(x,y0,-.07f),new(x,y1,.07f),new(x,y1,-.07f));
                    if(model.PieceCount==2&&!pushed)pushed=model.ApplyBladePush();
                }
                model.Step(SoftMeatModel.FixedStep,scheduler);model.Step(SoftMeatModel.FixedStep,scheduler);
                var slice=model.InspectSlice();var volume=model.Inspect();
                stable&=slice.IsFinite&&volume.IsFinite;minRatio=Math.Min(minRatio,volume.MinimumVolumeRatio);
                if(slice.Detached)
                {
                    if(detachedFrame<0)detachedFrame=frame;
                    peakBend=Math.Max(peakBend,slice.BendingMetres);peakRigidRms=Math.Max(peakRigidRms,slice.RigidFitRmsMetres);
                    penetration=Math.Max(penetration,slice.BlockPenetrationMetres);
                }
                settledFrames=slice.Settled?settledFrames+1:0;
                if(settledFrames==30&&settledAt<0)settledAt=frame;
            }
            var final=model.InspectSlice();var finalVolume=model.Inspect();
            string name=$"slice-{thickness*1000:0}mm";
            string detail=$"detached={detachedFrame}, settled30={settledAt}, bend={peakBend*1000:F3}mm, rigid-fit RMS={peakRigidRms*1000:F3}mm, tilt={final.TiltDegrees:F2}deg, height={(final.MaximumY-SoftMeatModel.FloorHeight)*1000:F3}mm, RMS/max speed={final.RmsSpeed:G4}/{final.MaximumSpeed:G4}m/s, contacts={final.FloorContacts}, block penetration={penetration:G4}m, tets/nodes={model.TetCount}/{model.NodeCount}, rejected={model.RejectedSteps}.";
            rows.Add(new(name+"-actual-separation-and-flex",noEarlyPush&&pushed&&model.PieceCount==2&&detachedFrame>=0&&peakBend>.001&&peakRigidRms>.001,detail));
            rows.Add(new(name+"-gravity-fall-and-board-rest",settledAt>detachedFrame&&final.Settled&&final.TiltDegrees>=75&&final.FloorContacts>=3&&final.MinimumY>=SoftMeatModel.FloorHeight-1e-7&&penetration<=.001,detail));
            bool conserved=Math.Abs(finalVolume.RestVolume-initial.RestVolume)<1e-10&&Math.Abs(finalVolume.Mass-initial.Mass)<1e-9&&Math.Abs(final.Mass-1040*.08*.10*thickness)<1e-9;
            rows.Add(new(name+"-stable-volume-and-mass",stable&&conserved&&minRatio>=.2&&model.RejectedSteps==0&&model.AppliedSteps==1200&&model.TetCount<=SoftMeatModel.MaximumTets&&model.NodeCount<=SoftMeatModel.MaximumNodes&&model.InspectTopology().IsConforming,detail));
            string after=model.StateFingerprint();rows.Add(new(name+"-knife-impulse-only-once",!model.ApplyBladePush()&&after==model.StateFingerprint(),"A repeated knife push leaves the already-pushed model unchanged."));
        }
        return rows.ToArray();
    }
    public static CutResult FullCut(SoftMeatModel model,float x)=>model.CutSweep(
        new(x,.40f,-.32f),new(x,.40f,.32f),new(x,.90f,-.32f),new(x,.90f,.32f));
    private static (bool Stable,int Pieces,int Accepted,string Detail) Cycle(bool onRelease,JobScheduler? scheduler)
    {
        var model=new SoftMeatModel(); Vector3 drag=default,lastA=default,lastB=default,firstA=default,firstB=default;
        bool grabbed=false,stable=true,firstGrab=false,secondGrab=false; Vector3[]? beforeRegrab=null;
        int accepted=0,rejected=0,maxTets=model.TetCount; double minRatio=1,maxStrain=0,maxCutMs=0,regrabDisplacement=0;
        for(int phase=0;phase<600;phase++)
        {
            if(phase==30)firstGrab=grabbed=model.TryGrab(new(.25f,.71f,1),-Vector3.UnitZ,out drag);
            if(phase is >=30 and <100 && grabbed)model.MoveGrab(drag+new Vector3(.07f,.07f,0)*MathF.Sin((phase-30)/70f*MathF.PI/2));
            if(phase==100){model.ReleaseGrab();grabbed=false;}
            int begin=0,end=0;float x=0,depth=.6f;
            if(phase is >=110 and <190){begin=110;end=190;x=-.08f;depth=.12f;}
            if(phase is >=210 and <330){begin=210;end=330;x=-.08f;}
            if(phase is >=360 and <480){begin=360;end=480;x=.17f;}
            if(end>0)
            {
                float progress=(phase-begin)/(float)(end-begin);float y=.86f+progress*(depth<.2f?-.18f:-.38f);
                var nextA=new Vector3(x,y,.30f);var nextB=nextA-new Vector3(0,0,depth);
                if(phase==begin){firstA=lastA=nextA;firstB=lastB=nextB;}
                else if(!onRelease||phase==end-1)
                {
                    long started=System.Diagnostics.Stopwatch.GetTimestamp();
                    var cut=model.CutSweep(onRelease?firstA:lastA,onRelease?firstB:lastB,nextA,nextB);
                    maxCutMs=Math.Max(maxCutMs,System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                    if(cut.Accepted){accepted++;stable&=model.InspectTopology().IsConforming;}else rejected++;
                }
                lastA=nextA;lastB=nextB;
            }
            if(phase==510){beforeRegrab=model.ExportSurface().Positions;secondGrab=grabbed=model.TryGrab(new(.25f,.63f,1),-Vector3.UnitZ,out drag);}
            if(phase is >=510 and <570&&grabbed)model.MoveGrab(drag+new Vector3(.08f,.08f,.02f)*(phase-510)/60f);
            if(phase==570){model.ReleaseGrab();grabbed=false;}
            for(int step=0;step<2;step++)
            {
                model.Step(SoftMeatModel.FixedStep,scheduler);var d=model.Inspect();
                stable&=d.IsFinite&&d.MinimumVolumeRatio>=.2&&d.MinimumVolumeRatio<=4&&d.MaximumStrain<=2;
                minRatio=Math.Min(minRatio,d.MinimumVolumeRatio);maxStrain=Math.Max(maxStrain,d.MaximumStrain);
            }
            maxTets=Math.Max(maxTets,model.TetCount);
            if(phase==569&&beforeRegrab is not null)
            {var after=model.ExportSurface().Positions;for(int i=0;i<after.Length;i++)regrabDisplacement=Math.Max(regrabDisplacement,Vector3.Distance(after[i],beforeRegrab[i]));}
        }
        stable&=model.TetCount<=SoftMeatModel.MaximumTets&&model.NodeCount<=SoftMeatModel.MaximumNodes&&model.RejectedSteps==0&&firstGrab&&secondGrab&&regrabDisplacement>.005&&model.InspectTopology().IsConforming;
        return(stable,model.PieceCount,accepted,$"mode={(onRelease?"stroke-end":"progressive")}, accepted={accepted}, rejected={rejected}, pieces={model.PieceCount}, maxTets={maxTets}, nodes={model.NodeCount}, minRatio={minRatio:G5}, maxStrain={maxStrain:G5}, applied/rejectedSteps={model.AppliedSteps}/{model.RejectedSteps}, regrabDisplacement={regrabDisplacement:G5}m, CPU cut max={maxCutMs:F3}ms (uncontrolled CPU-only run).");
    }
}
