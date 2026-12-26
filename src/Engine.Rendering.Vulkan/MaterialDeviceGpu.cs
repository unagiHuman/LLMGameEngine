using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private void CreateDedicatedMaterialLayout(ProgramTarget target)
    {
        var program=target.Package.Fragment;
        bool deviceAbi=MaterialShaderAuthoring.UsesDeviceAbi(program);
        if(deviceAbi&&(ActiveDeviceBudget is null||_materialProgramLibrary?.DeviceBudget is null))throw ActiveDeviceBudget is null
            ?RenderBudgetPipelineDiagnostics.PipelineRequired("MATERIAL_DEVICE_BUDGET_PIPELINE_REQUIRED","A material program using the device ABI")
            :new RenderContractException("MATERIAL_DEVICE_BUDGET_PIPELINE_REQUIRED","A material program using the device ABI needs a MaterialProgramLibrary built with a RenderBudgetPolicy; build the library with the pipeline's policy.");
        int bytes=MaterialShaderAuthoring.UniformByteCount(program,target.Package.Vertex);
        if(bytes>_deviceLimits.MaxUniformBufferRange)throw new RenderContractException("MATERIAL_UNIFORM_DEVICE_RANGE",$"必要UBO={bytes} byte、device上限={_deviceLimits.MaxUniformBufferRange} byte");
        var values=new List<DescriptorSetLayoutBinding>{new(0,DescriptorType.UniformBuffer,1,ShaderStageFlags.VertexBit|ShaderStageFlags.FragmentBit)};
        var textures=MaterialShaderAuthoring.TextureResources(program);
        for(int i=0;i<(deviceAbi?textures.Length:4);i++)values.Add(new((uint)MaterialShaderAuthoring.TextureBinding(program,i),DescriptorType.SampledImage,1,ShaderStageFlags.FragmentBit));
        if(textures.Any(r=>r.Kind=="textureCube"))values.Add(new(5,DescriptorType.Sampler,1,ShaderStageFlags.FragmentBit));
        if(MaterialLighting.RequiresLights(program))values.Add(new(6,deviceAbi?DescriptorType.StorageBuffer:DescriptorType.UniformBuffer,1,ShaderStageFlags.FragmentBit));
        if(target.HasShadow){values.Add(new(7,DescriptorType.UniformBuffer,1,ShaderStageFlags.FragmentBit));for(uint i=0;i<(target.HasCascades?4u:1u);i++)values.Add(new(8+i,DescriptorType.SampledImage,1,ShaderStageFlags.FragmentBit));}
        var fragmentFields=MaterialShaderAuthoring.FieldResources(program);
        var fields=MaterialShaderAuthoring.FieldResources(program,target.Package.Vertex);
        for(int i=0;i<fields.Length;i++)
        {
            string name=fields[i].Name;
            ShaderStageFlags stages=fragmentFields.Any(r=>r.Name==name)?ShaderStageFlags.FragmentBit:0;
            if(VertexReadsField(target.Package,name))stages|=ShaderStageFlags.VertexBit;
            values.Add(new((uint)MaterialShaderAuthoring.FieldBinding(program,i),
                fields[i].ThreeSampler is null ? DescriptorType.StorageBuffer : DescriptorType.CombinedImageSampler,1,stages));
        }
        foreach (var sampler in target.Package.ImageSamplers())
            values.Add(new((uint)sampler.Binding, DescriptorType.Sampler, 1, ShaderStageFlags.FragmentBit));
        Func<string>? threeInputs = program.UsesThreeNumericPolicy ? () =>
            $"Three material '{target.Id}'. " + DescribeThreeDescriptors("vertex", MaterialShaderAuthoring.FieldResources(target.Package.Vertex)) +
            " " + DescribeThreeDescriptors("fragment", program.Resources) : null;
        var bindings=values.ToArray();
        fixed(DescriptorSetLayoutBinding* pointer=bindings)
        {
            var create=new DescriptorSetLayoutCreateInfo{SType=StructureType.DescriptorSetLayoutCreateInfo,BindingCount=(uint)bindings.Length,PBindings=pointer};
            Check(CreateBudgetDescriptorSetLayout(_device,in create,null,out target.InputLayout,threeInputs),"CreateDeviceMaterialInputLayout");Created();
        }
        bool attributes = UsesForwardVertexAttributes(target.Package);
        if (attributes) CreateAttributeFrameLayout();
        DescriptorSetLayout* layouts=stackalloc DescriptorSetLayout[4]{attributes ? _attributeFrameLayout : _frameLayout,_materialLayout,target.InputLayout,default};
        var layout=new PipelineLayoutCreateInfo{SType=StructureType.PipelineLayoutCreateInfo,SetLayoutCount=3,PSetLayouts=layouts};
        var sceneRange=SceneReadPushRange;
        var environmentRange = new PushConstantRange(ShaderStageFlags.FragmentBit, 0, 80);
        if (MaterialShaderAuthoring.IsGlslLit(program))
        {
            CreateSceneEnvironmentLayout();
            layouts[3] = _sceneEnvironmentDescriptorLayout;
            layout.SetLayoutCount = 4;
            layout.PushConstantRangeCount = 1;
            layout.PPushConstantRanges = &environmentRange;
        }
        // BindMaterialProgram pushes the frame values to every program that reads the opaque depth or its place on the screen.
        else if(target.Package.Vertex.UsesGlslVertexFields || MaterialSceneSampling.UsesFrame(program))
            ConfigureSceneReadPushRange(ref layout,&sceneRange);
        Check(CreateBudgetPipelineLayout(_device,in layout,null,out target.Layout,threeInputs),"CreateDeviceMaterialPipelineLayout");Created();
        if (target.Package.HasSceneLights) RememberForwardLightLayout(target.Layout, in layout);
    }

    private void ValidateDeviceMaterialBinding(ShaderProgram program,ShaderProgram vertex,MaterialProgramBinding binding)
    {
        if(!MaterialShaderAuthoring.UsesDeviceAbi(program))return;
        var policy=ActiveDeviceBudget??throw RenderBudgetPipelineDiagnostics.PipelineRequired("MATERIAL_DEVICE_BUDGET_PIPELINE_REQUIRED",$"Material program '{binding.ProgramId}' using the device ABI");
        long bytes=checked(MaterialShaderAuthoring.UniformByteCount(program,vertex)+(long)(binding.Lighting?.BufferBytes??0));
        policy.ValidateInput(bytes);binding.DeviceBudget!.ValidateInput(bytes);
        if(binding.Lighting is{} lights&&lights.BufferBytes>_deviceLimits.MaxStorageBufferRange)throw new RenderContractException("MATERIAL_LIGHT_DEVICE_RANGE",$"必要storage={lights.BufferBytes} byte、device上限={_deviceLimits.MaxStorageBufferRange} byte");
        if(bytes>policy.NativeBytes)throw new RenderContractException("DEVICE_BUDGET_LOGICAL",$"Material必要量={bytes} byte、予算={policy.NativeBytes} byte");
    }
}
