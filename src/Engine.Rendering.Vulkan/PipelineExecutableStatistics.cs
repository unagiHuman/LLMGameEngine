using System.Text;
using System.Text.Json;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    // Environment is read once per owner. The default device and pipeline create infos remain unchanged.
    private readonly bool _pipelineStatsRequested=Environment.GetEnvironmentVariable("ENGINE_GPU_PIPELINE_STATS")=="1";
    private bool _pipelineStatsEnabled;
    private string? _pipelineStatsUnavailable;
    internal static string? PipelineStatisticsUnavailable(bool requested,bool extension,bool feature)
        => !requested?null:!extension?"VK_KHR_pipeline_executable_properties is unavailable":!feature?"pipelineExecutableInfo feature is unavailable":null;

    private static string StatsText(byte* text)
    {
        int length=0;while(length<256 && text[length]!=0)length++;
        return Encoding.UTF8.GetString(new ReadOnlySpan<byte>(text,length));
    }

    private void WritePipelineStatistics()
    {
        if(!_pipelineStatsRequested)return;
        string? directory=GpuProfileOutput.DirectoryPath;
        if(directory is null)throw new RenderContractException("GPU_PIPELINE_STATS_DIRECTORY_REQUIRED");
        Directory.CreateDirectory(directory);
        string path=Path.Combine(directory,$"pipeline-statistics-{Environment.ProcessId}-{Guid.NewGuid():N}.json");
        using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read);
        using var json=new Utf8JsonWriter(file,new JsonWriterOptions{Indented=true});
        json.WriteStartObject();json.WriteNumber("schemaVersion",1);json.WriteBoolean("requested",true);
        json.WriteBoolean("enabled",_pipelineStatsEnabled);
        json.WriteString("scope","Initial authored Compute/Color, GBuffer raster/lighting and base Forward pipelines. Statistics are compiler metadata, not runtime occupancy.");
        if(_pipelineStatsUnavailable is not null)json.WriteString("unavailableReason",_pipelineStatsUnavailable);
        nint propertiesPtr=0,statisticsPtr=0;
        if(_pipelineStatsEnabled)
        {
            propertiesPtr=_vk.GetDeviceProcAddr(_device,"vkGetPipelineExecutablePropertiesKHR");
            statisticsPtr=_vk.GetDeviceProcAddr(_device,"vkGetPipelineExecutableStatisticsKHR");
            if(propertiesPtr==0||statisticsPtr==0)json.WriteString("unavailableReason","Vulkan device entry point unavailable");
        }
        json.WriteStartArray("passes");
        if(_pipelineStatsEnabled && propertiesPtr!=0 && statisticsPtr!=0)
        {
            var getProperties=(delegate* unmanaged<Device,PipelineInfoKHR*,uint*,PipelineExecutablePropertiesKHR*,Result>)propertiesPtr;
            var getStatistics=(delegate* unmanaged<Device,PipelineExecutableInfoKHR*,uint*,PipelineExecutableStatisticKHR*,Result>)statisticsPtr;
            var pipelines=new List<(string PassId,Pipeline Pipeline,string Program)>();
            foreach(var step in _effectSteps.Where(s=>s.Mode is not (7 or 9 or 15)))
            {
                var pipeline=step.Mode>=10?_neuralPipeline:step.Mode==8?_imagePackingPipeline:_colorPipelines.TryGetValue(step.Id,out var custom)?custom:
                    step.Mode==2&&_authoredPostPipeline.Handle!=0?_authoredPostPipeline:_effectPipeline;
                pipelines.Add((step.Id,pipeline,""));
            }
            foreach(var target in _gBuffers.Values)
                foreach(var pair in target.Pipelines)pipelines.Add(($"gbuffer-{target.Handle.Id}-raster",pair.Value,pair.Key));
            foreach(var target in _gBufferLighting.Values)pipelines.Add(($"gbuffer-lighting-{target.Handle.Id}-compute",target.Pipeline,""));
            if(!IsDeferred){pipelines.Add(("forward-pass",_forwardPipeline,""));pipelines.Add(("ui-pass",_uiPipeline,""));}
            pipelines.Add(("shadow-pass",_shadowPipeline,""));
            foreach(var item in pipelines)
            {
                var pipeline=item.Pipeline;
                if(pipeline.Handle==0)continue;
                json.WriteStartObject();json.WriteString("passId",item.PassId);json.WriteString("program",item.Program);json.WriteBoolean("sharedEffectPipeline",pipeline.Handle==_effectPipeline.Handle);
                var info=new PipelineInfoKHR{SType=StructureType.PipelineInfoKhr,Pipeline=pipeline};uint count=0;
                var result=getProperties(_device,&info,&count,null);
                if(result!=Result.Success || count>4096){json.WriteString("unavailableReason",$"properties count: {result}, count={count}");json.WriteEndObject();continue;}
                var properties=new PipelineExecutablePropertiesKHR[count];
                for(int i=0;i<properties.Length;i++)properties[i].SType=StructureType.PipelineExecutablePropertiesKhr;
                json.WriteStartArray("executables");
                fixed(PipelineExecutablePropertiesKHR* items=properties)
                {
                    result=getProperties(_device,&info,&count,items);
                    if(result==Result.Success)
                    for(uint i=0;i<count;i++)
                    {
                        json.WriteStartObject();json.WriteString("name",StatsText(items[i].Name));json.WriteString("description",StatsText(items[i].Description));
                        json.WriteString("stages",items[i].Stages.ToString());json.WriteNumber("subgroupSize",items[i].SubgroupSize);
                        var executable=new PipelineExecutableInfoKHR{SType=StructureType.PipelineExecutableInfoKhr,Pipeline=pipeline,ExecutableIndex=i};uint n=0;
                        var status=getStatistics(_device,&executable,&n,null);
                        if(status!=Result.Success || n>4096)json.WriteString("unavailableReason",$"statistics count: {status}, count={n}");
                        else
                        {
                            var values=new PipelineExecutableStatisticKHR[n];for(int j=0;j<values.Length;j++)values[j].SType=StructureType.PipelineExecutableStatisticKhr;
                            fixed(PipelineExecutableStatisticKHR* s=values)
                            {
                                status=getStatistics(_device,&executable,&n,s);
                                if(status!=Result.Success)json.WriteString("unavailableReason",$"statistics: {status}");
                                else
                                {
                                    json.WriteStartArray("statistics");
                                    for(uint j=0;j<n;j++)
                                    {
                                        json.WriteStartObject();json.WriteString("name",StatsText(s[j].Name));json.WriteString("description",StatsText(s[j].Description));
                                        json.WriteString("format",s[j].Format.ToString());json.WriteNull("unit");
                                        switch(s[j].Format)
                                        {
                                            case PipelineExecutableStatisticFormatKHR.Bool32Khr:json.WriteBoolean("value",s[j].Value.B32);break;
                                            case PipelineExecutableStatisticFormatKHR.Int64Khr:json.WriteNumber("value",s[j].Value.I64);break;
                                            case PipelineExecutableStatisticFormatKHR.Uint64Khr:json.WriteNumber("value",s[j].Value.U64);break;
                                            case PipelineExecutableStatisticFormatKHR.Float64Khr:
                                                if(double.IsFinite(s[j].Value.F64))json.WriteNumber("value",s[j].Value.F64);else json.WriteString("value",s[j].Value.F64.ToString(System.Globalization.CultureInfo.InvariantCulture));break;
                                            default:json.WriteNull("value");break;
                                        }
                                        json.WriteEndObject();
                                    }
                                    json.WriteEndArray();
                                }
                            }
                        }
                        json.WriteEndObject();
                    }
                    else json.WriteStringValue($"properties unavailable: {result}");
                }
                json.WriteEndArray();json.WriteEndObject();
            }
        }
        json.WriteEndArray();json.WriteEndObject();
    }
}
