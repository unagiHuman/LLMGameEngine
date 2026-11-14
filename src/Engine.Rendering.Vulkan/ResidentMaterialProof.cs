#if SHADER_DEVELOPMENT_WORKER
using System.Collections.Concurrent;
using System.Security.Cryptography;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private DevelopmentMaterialProof? _developmentMaterialProof;

    // The proof renderer belongs to a dedicated thread for its entire lifetime. It is
    // reusable only for the exact immutable frame and a stateless, unchanged plan.
    private sealed class DevelopmentMaterialProof : IDisposable
    {
        internal sealed record Observation(bool Reused,long Live,long AllocationBytes);
        private sealed record Job(ForwardShaderPaths Paths,RenderPipelineSettings Settings,RenderPipelineShaderPaths Effects,
            RenderSceneFrame Scene,ForwardFrameInput Input,string Validator,TaskCompletionSource<Observation> Completion);
        private readonly BlockingCollection<Job> jobs=new(1);
        private readonly Thread thread;
        private bool disposed;
        private Exception? teardownFailure;
        private sealed class FixedInputs : IDisposable
        {
            private readonly List<FileStream> streams=[];
            internal string Fingerprint {get;}
            internal FixedInputs(ForwardShaderPaths paths,RenderPipelineShaderPaths effects)
            {
                try
                {
                    var files=new[]{paths.Vertex,paths.Fragment,paths.ShadowVertex,paths.UiVertex,paths.UiFragment,paths.ReflectionJson,effects.EffectsCompute};
                    var hashes=new List<string>();
                    foreach(string file in files)
                    {
                        string path=Path.GetFullPath(file);var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
                        streams.Add(stream);hashes.Add(path+":"+Convert.ToHexString(SHA256.HashData(stream)));
                    }
                    Fingerprint=string.Join("|",hashes);
                }
                catch{Dispose();throw;}
            }
            public void Dispose(){foreach(var stream in streams)stream.Dispose();streams.Clear();}
        }
        internal DevelopmentMaterialProof()
        {
            thread=new Thread(Run){IsBackground=true,Name="Shader material proof"};
            if(ExecutionContext.IsFlowSuppressed())thread.Start();else{using(ExecutionContext.SuppressFlow())thread.Start();}
        }
        internal Task<Observation> Verify(ForwardShaderPaths paths,RenderPipelineSettings settings,RenderPipelineShaderPaths effects,
            RenderSceneFrame scene,ForwardFrameInput input,string validator)
        {
            ObjectDisposedException.ThrowIf(disposed,this);
            var completion=new TaskCompletionSource<Observation>(TaskCreationOptions.RunContinuationsAsynchronously);
            if(!jobs.TryAdd(new(paths,settings,effects,scene,input,validator,completion)))throw new RenderContractException("SHADER_DEV_PIPELINE_BUSY");
            return completion.Task;
        }
        private void Run()
        {
            ForwardRenderer? proof=null;ForwardShaderPaths? fixedPaths=null;RenderPipelineSettings? previousSettings=null;
            RenderPipelineShaderPaths? previousEffects=null;RenderSceneFrame? previousScene=null;string? previousValidator=null,previousFingerprint=null;
            ForwardNativeResources? baseline=null;
            void Close()
            {
                if(proof is null)return;
                var current=proof;proof=null;current.Dispose();var resources=current.Resources();
                if(resources.Live!=0||resources.AllocationBytes!=0||resources.Poisoned)throw new RenderContractException("SHADER_DEV_MATERIAL_PROOF_TEARDOWN");
                baseline=null;
            }
            try
            {
                foreach(var job in jobs.GetConsumingEnumerable())
                {
                    try
                    {
                        using var lockedInputs=new FixedInputs(job.Paths,job.Effects);
                        var shape=job.Paths with{MaterialPackage=null};
                        bool same=proof is not null&&fixedPaths==shape&&previousSettings==job.Settings
                            &&ReferenceEquals(previousEffects,job.Effects)&&ReferenceEquals(previousScene,job.Scene)
                            &&previousValidator==job.Validator&&previousFingerprint==lockedInputs.Fingerprint;
                        if(!same)Close();
                        if(proof is null)
                        {
                            proof=CreatePipeline(job.Paths,job.Settings,job.Effects,gpuPresentation:true);
                            PipelineCandidateValidation.Validate(proof,job.Effects,job.Input,out _,out _);
                            proof.ValidatePipelineFiniteOutputs(job.Validator);
                            baseline=proof.Resources();fixedPaths=shape;previousSettings=job.Settings;
                            previousEffects=job.Effects;previousScene=job.Scene;previousValidator=job.Validator;previousFingerprint=lockedInputs.Fingerprint;
                        }
                        else
                        {
                            proof.ValidateResidentMaterial(job.Paths.MaterialPackage!,job.Effects,job.Input,job.Validator);
                            var current=proof.Resources();
                            if(baseline is null||current.Live!=baseline.Live||current.AllocationBytes!=baseline.AllocationBytes||current.Poisoned)
                                throw new RenderContractException("SHADER_DEV_MATERIAL_PROOF_RETAINED");
                        }
                        var observation=proof.Resources();job.Completion.TrySetResult(new(same,observation.Live,observation.AllocationBytes));
                    }
                    catch(Exception error)
                    {
                        try{Close();}catch(Exception close){error=new AggregateException(error,close);}
                        job.Completion.TrySetException(error);
                    }
                }
            }
            finally { try{Close();}catch(Exception error){teardownFailure=error;} }
        }
        public void Dispose()
        {
            if(disposed)return;disposed=true;jobs.CompleteAdding();thread.Join();jobs.Dispose();
            if(teardownFailure is not null)throw new RenderContractException("SHADER_DEV_MATERIAL_PROOF_TEARDOWN",teardownFailure.Message);
        }
    }

    private void DisposeDevelopmentMaterialProof()
    {
        var proof=_developmentMaterialProof;_developmentMaterialProof=null;proof?.Dispose();
    }

    private void ValidateResidentMaterial(MaterialShaderPackage package,RenderPipelineShaderPaths effects,ForwardFrameInput input,string validator)
    {
        Own();var previousPackage=_defaultMaterialPackage??throw new RenderContractException("SHADER_DEV_MATERIAL_REQUIRED");
        CompareDevelopmentMaterial(previousPackage,package);Wait();
        var asset=package.Asset("hdr");var pipeline=Pipeline(_vertex,asset,_forwardPass,_pipelineLayout,false,false,true);
        var previousPipeline=_forwardPipeline;var previousFragment=_fragment;var previousLayout=ShaderLayoutJson;
        var previousGraph=_pipelineGraph;var previousDiagnostic=_pipelineDiagnosticGraph;var previousGpu=_pipelineGpuGraph;
        CompiledRenderGraph? Graph(CompiledRenderGraph? graph)=>graph is null?null:graph with{Passes=graph.Passes.Select(p=>p.Id=="forward-pass"?p with{ShaderSha256=asset.Sha256}:p).ToArray()};
        try
        {
            _forwardPipeline=pipeline;_fragment=asset;_defaultMaterialPackage=package;ShaderLayoutJson=package.Reflection;
            _pipelineGraph=Graph(previousGraph);_pipelineDiagnosticGraph=Graph(previousDiagnostic);_pipelineGpuGraph=Graph(previousGpu);
            var checkedFrame=PipelineCandidateValidation.Validate(this,effects,input,out _,out _);
            if(Environment.GetEnvironmentVariable("SHADER_DEV_PROOF_DIAGNOSTIC") is {Length:>0} diagnostic)
            {
                var tensor=ReadPipelineTensor("extracted");var bytes=System.Runtime.InteropServices.MemoryMarshal.AsBytes(tensor.AsSpan());
                File.AppendAllText(diagnostic,$"key={package.Manifest.CacheKey} fragment={asset.Sha256} nonfinite={tensor.Count(v=>!float.IsFinite(v))} visible={ForwardGeometryVisibleCount} draws={_pipelineDraws} tensor={Convert.ToHexStringLower(SHA256.HashData(bytes))} rgba={Convert.ToHexStringLower(SHA256.HashData(checkedFrame.ColorRgba))}\n");
            }
            ValidatePipelineFiniteOutputs(validator);FreePipeline(previousPipeline);
        }
        catch
        {
            if(!_poisoned)
            {
                _forwardPipeline=previousPipeline;_fragment=previousFragment;_defaultMaterialPackage=previousPackage;ShaderLayoutJson=previousLayout;
                _pipelineGraph=previousGraph;_pipelineDiagnosticGraph=previousDiagnostic;_pipelineGpuGraph=previousGpu;FreePipeline(pipeline);
            }
            else _reloadPipelineQuarantine.Add(previousPipeline);
            throw;
        }
    }
}
#endif
