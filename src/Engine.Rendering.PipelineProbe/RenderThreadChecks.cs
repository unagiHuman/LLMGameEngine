using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    internal static int RenderThreadApiRun()
    {
        var report=new PipelineReport{GpuStatus="not-requested",Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT"};
        try
        {
            RenderThreadOwnerAndCapacityChecks();
            RenderThreadControlReserveChecks();
            RenderThreadCommandFailureChecks();
            RenderThreadTerminalFailureChecks();
            RenderThreadStartupAndTeardownChecks();
            RenderThreadReentrantChecks();
            RenderThreadImmutablePacketChecks();
            RenderThreadRawPacketIsolationCheck();
            RenderThreadPublicSignatureChecks();
            RenderThreadCloseRaceChecks();
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();}
        report.Checks=Checks.ToArray();
        Console.WriteLine(JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport));return report.Status=="passed"?0:1;
    }

    private static void RenderThreadPublicSignatureChecks()
    {
        var constructor=typeof(ForwardRenderer).GetConstructor([typeof(ForwardShaderPaths),typeof(RenderPipelineSettings),
            typeof(RenderPipelineShaderPaths),typeof(FsrcnnModel),typeof(bool),typeof(bool),typeof(string)]);
        var descriptor=typeof(RenderThreadRendererDescriptor).GetConstructor([typeof(ForwardShaderPaths),typeof(RenderPipelineSettings),
            typeof(RenderPipelineShaderPaths),typeof(bool),typeof(bool),typeof(string),typeof(int)]);
        var factory=typeof(RenderThreadHost).GetMethod(nameof(RenderThreadHost.CreateRendererAsync),
            [typeof(DevelopmentPipelinePackage),typeof(bool),typeof(string),typeof(int)]);
        Check("render-thread-prior-public-signatures",constructor is not null&&descriptor is not null&&factory is not null,
            "Existing public CLR method signatures remain present after the opt-in timing API is added.");
    }

    // Events establish the state under test. Ten-second bounds only detect a hung lane;
    // no test infers throughput or nonblocking behavior from a short timing threshold.
    private static void RenderThreadProbeWait(ManualResetEventSlim gate)
    {
        if(!gate.Wait(TimeSpan.FromSeconds(10)))throw new TimeoutException("VERIFY_RENDER_THREAD_GATE_TIMEOUT");
    }
    private static void RenderThreadProbeAwait(Task task)
    {
        try{if(!task.Wait(TimeSpan.FromSeconds(10)))throw new TimeoutException("VERIFY_RENDER_THREAD_TASK_TIMEOUT");}
        catch(AggregateException){ }
        task.GetAwaiter().GetResult();
    }
    private static T RenderThreadProbeAwait<T>(Task<T> task){RenderThreadProbeAwait((Task)task);return task.GetAwaiter().GetResult();}
    private static Exception RenderThreadProbeFailure(Task task)
    {
        try{RenderThreadProbeAwait(task);}
        catch(TimeoutException){throw;}
        catch(Exception error){return error;}
        throw new InvalidOperationException("VERIFY_RENDER_THREAD_EXPECTED_FAILURE");
    }
    private static void RenderThreadProbeTerminalDispose(RenderThreadLane<RenderThreadFakeResource> lane)
    {
        try{lane.Dispose();}catch(Exception error)when(error is RenderThreadFakeFailure or RenderContractException or InvalidOperationException){ }
    }

    private sealed class RenderThreadFakeFailure(string message):Exception(message);
    private sealed class RenderThreadFakeResource
    {
        internal readonly int OwnerThreadId=Environment.CurrentManagedThreadId;
        internal readonly List<string> Events=[];
        internal int Disposes;
        internal int DisposeThreadId;
        internal bool FailDispose;
        internal int Use(string id)
        {
            if(Environment.CurrentManagedThreadId!=OwnerThreadId)throw new InvalidOperationException("FAKE_OWNER_THREAD");
            Events.Add(id);return Events.Count;
        }
        internal void Dispose()
        {
            DisposeThreadId=Environment.CurrentManagedThreadId;Disposes++;
            if(DisposeThreadId!=OwnerThreadId)throw new InvalidOperationException("FAKE_DISPOSE_THREAD");
            if(FailDispose)throw new RenderThreadFakeFailure("fake-teardown");
        }
    }

    private static void RenderThreadOwnerAndCapacityChecks()
    {
        int caller=Environment.CurrentManagedThreadId,continuationThread=0;
        RenderThreadFakeResource? resource=null;
        using var entered=new ManualResetEventSlim(false);using var release=new ManualResetEventSlim(false);
        var lane=new RenderThreadLane<RenderThreadFakeResource>(()=>resource=new(),r=>r.Dispose());
        try
        {
            bool accepted=lane.TryEnqueueFrame(r=>{r.Use("frame-1");entered.Set();RenderThreadProbeWait(release);return 11;},out var first);
            Check("render-thread-first-frame-accepted",accepted&&first is not null,"The caller receives a completion without waiting for its render work.");
            RenderThreadProbeWait(entered);
            var continuation=first!.ContinueWith(_=>Interlocked.Exchange(ref continuationThread,Environment.CurrentManagedThreadId),
                CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
            int callerWork=0;for(int i=0;i<100;i++)callerWork+=i;
            Check("render-thread-caller-progress",callerWork==4950&&!first.IsCompleted&&!release.IsSet,
                "Caller CPU work finishes while the owner is deliberately held inside a draw; no elapsed-time claim.");
            bool secondAccepted=lane.TryEnqueueFrame(r=>{r.Use("frame-2");return 22;},out var second);
            bool thirdAccepted=lane.TryEnqueueFrame(r=>{r.Use("unaccepted-frame");return 33;},out var third);
            var state=lane.Inspect();
            Check("render-thread-active-plus-queued-two",secondAccepted&&second is not null&&!thirdAccepted&&third is null
                &&state.ActiveFrames==1&&state.QueuedFrames==1,
                "The active frame and one queued frame fill the two-frame budget; false submission has no ticket or execution.");
            var control=lane.EnqueueControl(r=>{r.Use("control");return 44;});var barrier=lane.BarrierAsync();
            Check("render-thread-control-at-frame-capacity",!control.IsCompleted&&!barrier.IsCompleted,
                "Control and barrier are admitted through reserved control capacity, but do not overtake the blocked frame.");
            var close=lane.CloseAsync();
            Check("render-thread-close-rejects-new-frame",!lane.TryEnqueueFrame(r=>r.Use("after-close"),out var closedFrame)&&closedFrame is null&&!close.IsCompleted,
                "Close immediately stops frame admission and waits for all already accepted work.");
            release.Set();
            int firstResult=RenderThreadProbeAwait(first),secondResult=RenderThreadProbeAwait(second!),controlResult=RenderThreadProbeAwait(control);
            RenderThreadProbeAwait(barrier);RenderThreadProbeAwait(close);RenderThreadProbeAwait(lane.Completion);RenderThreadProbeAwait(continuation);
            var owner=resource!;var closed=lane.Inspect();
            Check("render-thread-owner-and-fifo",owner.OwnerThreadId!=caller&&lane.OwnerThreadId==owner.OwnerThreadId
                &&owner.Events.SequenceEqual(new[]{"frame-1","frame-2","control"})&&firstResult==11&&secondResult==22&&controlResult==44,
                "Factory, frame and control operations use one resident owner; accepted commands retain FIFO order without drops.");
            Check("render-thread-completion-not-inline",continuationThread!=0&&continuationThread!=owner.OwnerThreadId,
                "An ExecuteSynchronously continuation registered before completion cannot execute inline on the render owner.");
            Check("render-thread-close-drains-and-disposes",owner.Disposes==1&&owner.DisposeThreadId==owner.OwnerThreadId
                &&closed.Closed&&closed.ActiveFrames==0&&closed.QueuedFrames==0&&closed.ActiveControls==0&&closed.QueuedControls==0,
                "Close completes after the queue drains and the owned resource is destroyed on its creation thread.");
            RenderThreadProbeAwait(lane.CloseAsync());lane.Dispose();
            Check("render-thread-close-idempotent",owner.Disposes==1,"Repeated Close and Dispose do not release the owner twice.");
        }
        finally{release.Set();lane.Dispose();}
    }

    private static void RenderThreadControlReserveChecks()
    {
        RenderThreadFakeResource? resource=null;
        using var entered=new ManualResetEventSlim(false);using var release=new ManualResetEventSlim(false);
        var lane=new RenderThreadLane<RenderThreadFakeResource>(()=>resource=new(),r=>r.Dispose());
        try
        {
            if(!lane.TryEnqueueFrame(r=>{r.Use("frame");entered.Set();RenderThreadProbeWait(release);return 0;},out var first))throw new InvalidOperationException("VERIFY_RENDER_THREAD_ADMISSION");
            RenderThreadProbeWait(entered);var controls=new List<Task<int>>();
            for(int i=0;i<32;i++){int id=i;controls.Add(lane.EnqueueControl(r=>r.Use("control-"+id)));}
            Reject("render-thread-control-bounded",()=>lane.EnqueueControl(r=>r.Use("control-overflow")));
            var state=lane.Inspect();var close=lane.CloseAsync();
            Check("render-thread-close-has-reserved-slot",state.QueuedControls==32&&!close.IsCompleted,
                "Close remains admissible when all bounded control slots are occupied; it still respects FIFO drain.");
            release.Set();RenderThreadProbeAwait(first!);foreach(var command in controls)RenderThreadProbeAwait(command);RenderThreadProbeAwait(close);
            Check("render-thread-control-fifo-no-drop",resource!.Events.SequenceEqual(new[]{"frame"}.Concat(Enumerable.Range(0,32).Select(i=>"control-"+i)))&&resource.Disposes==1,
                "Every admitted control runs exactly once before teardown; the overflow command never runs.");
        }
        finally{release.Set();lane.Dispose();}
    }

    private static void RenderThreadCommandFailureChecks()
    {
        RenderThreadFakeResource? resource=null;
        using var lane=new RenderThreadLane<RenderThreadFakeResource>(()=>resource=new(),r=>r.Dispose());
        var failed=lane.EnqueueControl<int>(r=>{r.Use("recoverable-failure");throw new InvalidOperationException("fake-command");});
        var next=lane.EnqueueControl(r=>{r.Use("after-recoverable");return 42;});
        var error=RenderThreadProbeFailure(failed);int result=RenderThreadProbeAwait(next);
        Check("render-thread-command-failure-visible",error is InvalidOperationException&&error.Message=="fake-command"&&result==42&&!lane.Completion.IsCompleted,
            "A recoverable command exception faults its own ticket and leaves the owner available for later commands.");
        RenderThreadProbeAwait(lane.CloseAsync());
        Check("render-thread-recoverable-owner-released",resource!.Events.SequenceEqual(new[]{"recoverable-failure","after-recoverable"})&&resource.Disposes==1,
            "A failed command cannot leak the owner or suppress the next accepted command.");
    }

    private static void RenderThreadTerminalFailureChecks()
    {
        RenderThreadFakeResource? resource=null;
        using var entered=new ManualResetEventSlim(false);using var release=new ManualResetEventSlim(false);
        var lane=new RenderThreadLane<RenderThreadFakeResource>(()=>resource=new(),r=>r.Dispose(),error=>error is RenderThreadFakeFailure);
        try
        {
            if(!lane.TryEnqueueFrame<int>(r=>{r.Use("poison");entered.Set();RenderThreadProbeWait(release);throw new RenderThreadFakeFailure("fake-poison");},out var active))throw new InvalidOperationException("VERIFY_RENDER_THREAD_ADMISSION");
            RenderThreadProbeWait(entered);
            bool pendingAccepted=lane.TryEnqueueFrame(r=>r.Use("pending-frame"),out var pending);
            var control=lane.EnqueueControl(r=>r.Use("pending-control"));var barrier=lane.BarrierAsync();var close=lane.CloseAsync();
            Check("render-thread-poison-fixture-pending",pendingAccepted&&pending is not null&&!pending.IsCompleted&&!control.IsCompleted,
                "Failure is released only after accepted pending frame, control, barrier and Close tickets exist.");
            release.Set();
            var error=RenderThreadProbeFailure(active!);_=RenderThreadProbeFailure(pending!);_=RenderThreadProbeFailure(control);
            _=RenderThreadProbeFailure(barrier);_=RenderThreadProbeFailure(close);_=RenderThreadProbeFailure(lane.Completion);
            Check("render-thread-poison-terminates-tickets",error is RenderThreadFakeFailure&&error.Message=="fake-poison"
                &&active!.IsFaulted&&pending!.IsFaulted&&control.IsFaulted&&barrier.IsFaulted&&close.IsFaulted&&lane.Completion.IsFaulted,
                "A terminal resource failure is observable and gives every previously accepted ticket a terminal result.");
            Check("render-thread-poison-reclaims-owner",resource!.Events.SequenceEqual(new[]{"poison"})&&resource.Disposes==1
                &&resource.DisposeThreadId==resource.OwnerThreadId&&!lane.TryEnqueueFrame(r=>r.Use("after-poison"),out var rejected)&&rejected is null,
                "Poisoned resources receive no later commands, and teardown still occurs exactly once on their owner.");
        }
        finally{release.Set();RenderThreadProbeTerminalDispose(lane);}
    }

    private static void RenderThreadStartupAndTeardownChecks()
    {
        int caller=Environment.CurrentManagedThreadId,startupThread=0;
        var startup=new RenderThreadLane<RenderThreadFakeResource>(()=>{startupThread=Environment.CurrentManagedThreadId;throw new RenderThreadFakeFailure("fake-startup");},r=>r.Dispose());
        try
        {
            var error=RenderThreadProbeFailure(startup.Completion);
            Check("render-thread-factory-failure-visible",error is RenderThreadFakeFailure&&error.Message=="fake-startup"&&startupThread!=caller
                &&!startup.TryEnqueueFrame(r=>r.Use("never-created"),out var ticket)&&ticket is null,
                "Factory failure reaches Completion without an unhandled thread exception or a usable half-created owner.");
        }
        finally{RenderThreadProbeTerminalDispose(startup);}
        RenderThreadFakeResource? resource=null;
        var teardown=new RenderThreadLane<RenderThreadFakeResource>(()=>resource=new(){FailDispose=true},r=>r.Dispose());
        try
        {
            RenderThreadProbeAwait(teardown.BarrierAsync());var close=teardown.CloseAsync();var error=RenderThreadProbeFailure(close);_=RenderThreadProbeFailure(teardown.Completion);
            Check("render-thread-teardown-failure-visible",error is RenderThreadFakeFailure&&error.Message=="fake-teardown"&&resource!.Disposes==1&&resource.DisposeThreadId==resource.OwnerThreadId,
                "Teardown failure faults Close and Completion; it is not hidden or retried as a second destruction.");
        }
        finally{RenderThreadProbeTerminalDispose(teardown);}
    }

    private static void RenderThreadReentrantChecks()
    {
        RenderThreadLane<RenderThreadFakeResource>? lane=null;
        lane=new(()=>new(),r=>r.Dispose());
        try
        {
            var calls=lane.EnqueueControl(r=>
            {
                var results=new List<string>();
                void Refuse(Action action){try{action();results.Add("accepted");}catch(RenderContractException error){results.Add(error.Code);}}
                Refuse(()=>lane.BarrierAsync());Refuse(()=>lane.CloseAsync());Refuse(()=>lane.Dispose());
                Refuse(()=>lane.EnqueueControl(owner=>owner.Use("reentrant-control")));
                Refuse(()=>lane.TryEnqueueFrame(owner=>owner.Use("reentrant-frame"),out _));
                r.Use("outer-control");return results;
            });
            var errors=RenderThreadProbeAwait(calls);
            Check("render-thread-reentrant-rejected",errors.Count==5&&errors.All(code=>code=="RENDER_THREAD_REENTRANT"),
                "Owner-side enqueue, Barrier, Close and Dispose reject before a self-wait can deadlock the lane.");
            RenderThreadProbeAwait(lane.CloseAsync());
        }
        finally{lane.Dispose();}
    }

    private static void RenderThreadImmutablePacketChecks()
    {
        var template=Input(new string('a',64));var mesh=ForwardGeometry.Quad("thread-quad");
        var material=template.Scene.Materials[0] with{Id="thread-material",BaseColorSrgbRgba=[255,255,255,255]};
        var builder=new RenderSceneBuilder().AddMesh(mesh).AddMaterial(material)
            .AddInstance("thread-instance","thread-quad","thread-material",Matrix4x4.Identity,1,false)
            .AddCamera("thread-camera",template.Scene.Camera);
        var scene=builder.BuildFrame(template.Binding,"thread-camera",shadowEnabled:false);
        var intent=new RenderShaderBuilder(RenderShaderKind.Color);var gain=intent.Uniform("gain",1f);
        var color=intent.Graph.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor);
        var definition=intent.Build("threadGrade",intent.Graph.Scale(color,gain.Expression));
        var updates=new List<RenderShaderParameterUpdate>{new("grade",definition)};
        var packet=new RenderFramePacket(scene,"world",7,updates);
        var original=scene.ToForwardFrameInput();
        using var entered=new ManualResetEventSlim(false);using var release=new ManualResetEventSlim(false);
        var lane=new RenderThreadLane<RenderThreadFakeResource>(()=>new(),r=>r.Dispose());
        try
        {
            if(!lane.TryEnqueueFrame(r=>{entered.Set();RenderThreadProbeWait(release);return r.Use("blocker");},out var active))throw new InvalidOperationException("VERIFY_RENDER_THREAD_ADMISSION");
            RenderThreadProbeWait(entered);
            bool accepted=lane.TryEnqueueFrame(r=>
            {
                r.Use("packet");var input=packet.Scene.ToForwardFrameInput();ForwardFrameValidation.Validate(input);
                return input.Scene.Meshes[0].Vertices.SequenceEqual(original.Scene.Meshes[0].Vertices)
                    &&input.Scene.Materials[0].BaseColorSrgbRgba.SequenceEqual(original.Scene.Materials[0].BaseColorSrgbRgba)
                    &&input.Scene.Instances[0].World==Matrix4x4.Identity&&packet.SceneId=="world"&&packet.Sequence==7
                    &&packet.ParameterUpdates.Length==1&&packet.ParameterUpdates[0].PassId=="grade"&&packet.ParameterUpdates[0].Values.Uniforms["gain"][0]==1f;
            },out var observed);
            var exported=scene.ToForwardFrameInput();var vertex=exported.Scene.Meshes[0].Vertices[0];vertex.Position.X=float.NaN;
            exported.Scene.Meshes[0].Vertices[0]=vertex;exported.Scene.Materials[0].BaseColorSrgbRgba[3]=0;
            builder.SetTransform("thread-instance",Matrix4x4.CreateTranslation(5,0,0));material.BaseColorSrgbRgba[3]=0;
            updates.Clear();var publicUpdates=packet.ParameterUpdates;publicUpdates[0]=new("changed",definition.WithParameter(gain,2f));
            var values=definition.Uniforms;values["gain"][0]=float.NaN;
            release.Set();RenderThreadProbeAwait(active!);bool unchanged=RenderThreadProbeAwait(observed!);RenderThreadProbeAwait(lane.CloseAsync());
            Check("render-thread-packet-owned-inputs",accepted&&unchanged,
                "A queued packet owns scene and parameter-list inputs; builder changes, mutable exports and exported uniform arrays cannot change its later execution.");
        }
        finally{release.Set();lane.Dispose();}
    }

    private static void RenderThreadRawPacketIsolationCheck()
    {
        var values=new float[]{.25f,.5f};
        var uniforms=new Dictionary<string,IReadOnlyDictionary<string,float[]>>
        { ["user-pass"]=new Dictionary<string,float[]>{["value"]=values} };
        var raw=Input(new string('a',64)) with{Ui=[new(.02f,.03f,.1f,.05f,new(0,1,0,1))],ColorUniforms=uniforms};
        var packet=new RenderForwardFramePacket(raw,9);var expected=packet.Export();var exported=packet.Export();
        var vertex=raw.Scene.Meshes[0].Vertices[0];vertex.Position.X=float.NaN;raw.Scene.Meshes[0].Vertices[0]=vertex;
        raw.Scene.Meshes[0].Indices[0]=uint.MaxValue;raw.Scene.Materials[0].BaseColorSrgbRgba[3]=0;
        raw.Scene.Instances[0]=raw.Scene.Instances[0] with{World=Matrix4x4.CreateTranslation(float.NaN,0,0)};
        raw.Ui[0]=new(0,0,.1f,.1f,new(float.NaN,0,0,1));
        exported.Scene.Meshes[0].Vertices[1]=vertex;exported.Scene.Meshes[0].Indices[1]=uint.MaxValue;
        exported.Scene.Materials[0].BaseColorSrgbRgba[0]=0;exported.Scene.Instances[0]=raw.Scene.Instances[0];exported.Ui[0]=raw.Ui[0];
        values[0]=float.NaN;exported.ColorUniforms!["user-pass"]["value"][1]=float.NaN;
        var retained=packet.Export();ForwardFrameValidation.Validate(retained);
        Check("render-thread-raw-packet-isolation",packet.Sequence==9&&retained.Binding==expected.Binding
            &&retained.Scene.Meshes[0].Vertices.SequenceEqual(expected.Scene.Meshes[0].Vertices)
            &&retained.Scene.Meshes[0].Indices.SequenceEqual(expected.Scene.Meshes[0].Indices)
            &&retained.Scene.Materials[0].BaseColorSrgbRgba.SequenceEqual(expected.Scene.Materials[0].BaseColorSrgbRgba)
            &&retained.Scene.Instances.SequenceEqual(expected.Scene.Instances)&&retained.Ui.SequenceEqual(expected.Ui)
            &&retained.ColorUniforms!["user-pass"]["value"].SequenceEqual(new[]{.25f,.5f}),
            "Raw caller frame and every public export own separate nested arrays; asynchronous submission retains the original validated geometry, material, pose, UI and binding.");
    }

    private static void RenderThreadCloseRaceChecks()
    {
        RenderThreadFakeResource? resource=null;
        using var entered=new ManualResetEventSlim(false);using var release=new ManualResetEventSlim(false);using var start=new ManualResetEventSlim(false);
        var lane=new RenderThreadLane<RenderThreadFakeResource>(()=>resource=new(),r=>r.Dispose());
        try
        {
            if(!lane.TryEnqueueFrame(r=>{r.Use("active");entered.Set();RenderThreadProbeWait(release);return 0;},out var active))throw new InvalidOperationException("VERIFY_RENDER_THREAD_ADMISSION");
            RenderThreadProbeWait(entered);
            Task<int>? acceptedTicket=null;Task? closeTicket=null;Exception? producerFailure=null,closerFailure=null;bool accepted=false;
            var producer=new Thread(()=>{try{RenderThreadProbeWait(start);accepted=lane.TryEnqueueFrame(r=>r.Use("raced-frame"),out acceptedTicket);}catch(Exception error){producerFailure=error;}}){IsBackground=true};
            var closer=new Thread(()=>{try{RenderThreadProbeWait(start);closeTicket=lane.CloseAsync();}catch(Exception error){closerFailure=error;}}){IsBackground=true};
            producer.Start();closer.Start();start.Set();
            if(!producer.Join(TimeSpan.FromSeconds(10))||!closer.Join(TimeSpan.FromSeconds(10)))throw new TimeoutException("VERIFY_RENDER_THREAD_RACE_JOIN");
            Check("render-thread-submit-close-race-admission",producerFailure is null&&closerFailure is null&&closeTicket is not null
                &&(accepted?acceptedTicket is not null:acceptedTicket is null),
                "A synchronized Submit/Close race either accepts an owned ticket before closure or returns false without a ticket.");
            release.Set();RenderThreadProbeAwait(active!);if(accepted)RenderThreadProbeAwait(acceptedTicket!);RenderThreadProbeAwait(closeTicket!);RenderThreadProbeAwait(lane.Completion);
            Check("render-thread-submit-close-race-release",resource!.Events.SequenceEqual(accepted?new[]{"active","raced-frame"}:new[]{"active"})
                &&resource.Disposes==1&&lane.Inspect().Closed,
                "Both linearization outcomes drain accepted work, produce terminal tickets and destroy the owner exactly once.");
        }
        finally{start.Set();release.Set();lane.Dispose();}
    }
}
