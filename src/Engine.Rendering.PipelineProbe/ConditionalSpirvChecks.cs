using System.Buffers.Binary;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    internal sealed record ConditionalDepthFetchProof(bool Valid,int ResourceBinding,int ImageFetches,
        int GuardedFetches,int TextureHandleLoads,int ConditionalBlocks,string Detail);

    internal static bool ValidateConditionalDepthFetch(byte[] spirv,int resourceBinding)
        => InspectConditionalDepthFetch(spirv,resourceBinding).Valid;

    /// <summary>
    /// A deliberately narrow proof for the cooked Compute fixture: uniformValues[0] > 0 enables
    /// one explicit Depth binding. This is not a general SPIR-V validator or a hardware timing claim.
    /// Texture-handle OpLoad may precede the branch; the actual OpImageFetch must remain guarded.
    /// </summary>
    internal static ConditionalDepthFetchProof InspectConditionalDepthFetch(byte[] spirv,int resourceBinding)
    {
        const ushort OpTypeInt=21,OpTypeFloat=22,OpTypeImage=25,OpTypePointer=32,OpConstant=43,
            OpFunction=54,OpFunctionEnd=56,OpFunctionCall=57,OpVariable=59,OpLoad=61,OpStore=62,
            OpAccessChain=65,OpInBoundsAccessChain=66,OpDecorate=71,OpCopyObject=83,
            OpSampledImage=86,OpImageFetch=95,OpImage=100,OpLogicalNot=168,
            OpFOrdLessThan=184,OpFOrdGreaterThan=186,OpPhi=245,OpLoopMerge=246,OpSelectionMerge=247,
            OpLabel=248,OpBranch=249,OpBranchConditional=250,OpSwitch=251,
            OpKill=252,OpReturn=253,OpReturnValue=254,OpUnreachable=255;
        // Instruction layouts and opcode numbers: Khronos SPIRV-Headers core grammar.
        // https://github.com/KhronosGroup/SPIRV-Headers/blob/main/include/spirv/unified1/spirv.core.grammar.json
        var instructions=new List<ConditionalSpirvInstruction>();
        var definitions=new Dictionary<uint,ConditionalSpirvInstruction>();
        var bindings=new Dictionary<uint,uint>();var sets=new Dictionary<uint,uint>();
        var blocks=new Dictionary<uint,ConditionalSpirvBlock>();
        int fetchCount=0,handleLoads=0,conditionals=0;
        ConditionalDepthFetchProof Fail(string detail)=>new(false,resourceBinding,fetchCount,0,handleLoads,conditionals,detail);
        if(spirv is null||resourceBinding<0||spirv.Length is <20 or >1048576||spirv.Length%4!=0)
            return Fail("Unsupported SPIR-V byte size or descriptor binding.");
        var words=new uint[spirv.Length/4];
        for(int i=0;i<words.Length;i++)words[i]=BinaryPrimitives.ReadUInt32LittleEndian(spirv.AsSpan(i*4,4));
        if(words[0]!=0x07230203||words[4]!=0||words[3] is 0 or >262144)
            return Fail("Invalid SPIR-V header or unsupported ID bound.");
        uint function=0,block=0,entryFunction=0,entryBlock=0;int computeEntries=0;
        for(int at=5;at<words.Length;)
        {
            int count=(int)(words[at]>>16);ushort opcode=(ushort)(words[at]&65535);
            if(count<1||count>words.Length-at)return Fail("Truncated or zero-length SPIR-V instruction.");
            var a=words.AsSpan(at+1,count-1).ToArray();
            if(opcode==15)
            {
                if(a.Length<3||a[0]!=5)return Fail("Only the single Compute entry fixture is supported.");
                entryFunction=a[1];computeEntries++;
            }
            if(opcode==OpFunction)
            {if(a.Length!=4||function!=0)return Fail("Invalid function boundary.");function=a[1];block=0;}
            if(opcode==OpLabel)
            {
                if(a.Length!=1||function==0||a[0]==0||a[0]>=words[3]||blocks.ContainsKey(a[0]))return Fail("Invalid or duplicate block label.");
                block=a[0];blocks.Add(block,new(block,function));
                if(function==entryFunction&&entryBlock==0)entryBlock=block;
            }
            var instruction=new ConditionalSpirvInstruction(opcode,a,function,block);
            instructions.Add(instruction);
            if(block!=0&&opcode!=OpFunctionEnd)blocks[block].Instructions.Add(instruction);
            if(opcode==OpDecorate)
            {
                if(a.Length<2)return Fail("Truncated decoration.");
                if(a[1] is 33 or 34)
                {
                    if(a.Length!=3)return Fail("Invalid descriptor decoration.");
                    var target=a[1]==33?bindings:sets;
                    if(!target.TryAdd(a[0],a[2]))return Fail("Duplicate descriptor decoration.");
                }
            }
            bool singleResult=opcode is OpTypeInt or OpTypeFloat or OpTypeImage or OpTypePointer;
            bool typedResult=opcode is OpConstant or OpFunction or OpVariable or OpLoad or OpAccessChain
                or OpInBoundsAccessChain or OpCopyObject or OpSampledImage or OpImageFetch or OpImage
                or OpLogicalNot or OpFOrdLessThan or OpFOrdGreaterThan or OpPhi;
            if(singleResult||typedResult)
            {
                int index=singleResult?0:1;
                if(a.Length<=index||a[index]==0||a[index]>=words[3]||!definitions.TryAdd(a[index],instruction))
                    return Fail("Invalid or duplicate tracked result ID.");
            }
            if(opcode==OpFunctionEnd)
            {if(a.Length!=0||function==0)return Fail("Invalid function end.");function=0;block=0;}
            at+=count;
        }
        if(function!=0||computeEntries!=1||entryBlock==0)return Fail("The Compute entry function is incomplete.");

        uint[] VariableAt(uint binding)=>bindings.Where(p=>p.Value==binding&&sets.GetValueOrDefault(p.Key,uint.MaxValue)==0
            &&definitions.TryGetValue(p.Key,out var d)&&d.Opcode==OpVariable).Select(p=>p.Key).ToArray();
        var selected=VariableAt((uint)resourceBinding);var uniforms=VariableAt(3);
        if(selected.Length!=1||uniforms.Length!=1)return Fail("Expected one set-zero Depth variable and uniformValues binding three.");
        uint targetVariable=selected[0],uniformVariable=uniforms[0];
        var variable=definitions[targetVariable];
        if(variable.Arguments.Length<3||!definitions.TryGetValue(variable.Arguments[0],out var pointer)
            ||pointer.Opcode!=OpTypePointer||pointer.Arguments.Length!=3
            ||!definitions.TryGetValue(pointer.Arguments[2],out var imageType)||imageType.Opcode!=OpTypeImage)
            return Fail("The selected binding is not an image descriptor.");

        uint PointerRoot(uint id,int depth=0)
        {
            if(depth>32||!definitions.TryGetValue(id,out var d))return 0;
            if(d.Opcode==OpVariable)return id;
            if(d.Opcode is OpAccessChain or OpInBoundsAccessChain or OpCopyObject&&d.Arguments.Length>=3)
                return PointerRoot(d.Arguments[2],depth+1);
            return 0;
        }
        uint ImageVariable(uint id,int depth=0)
        {
            if(depth>32||!definitions.TryGetValue(id,out var d)||d.Arguments.Length<3)return 0;
            if(d.Opcode==OpLoad&&definitions.TryGetValue(d.Arguments[0],out var t)&&t.Opcode==OpTypeImage)
                return PointerRoot(d.Arguments[2]);
            if(d.Opcode is OpCopyObject or OpImage or OpSampledImage)return ImageVariable(d.Arguments[2],depth+1);
            return 0;
        }
        var entryBlocks=new Dictionary<uint,ConditionalSpirvBlock>();var reachable=new HashSet<uint>();
        bool Float32(uint id)=>definitions.TryGetValue(id,out var type)&&type.Opcode==OpTypeFloat
            &&type.Arguments.Length==2&&type.Arguments[1]==32;
        bool LocalValues(ConditionalSpirvInstruction load,out uint[] values)
        {
            values=[];
            if(load.Opcode!=OpLoad||load.Arguments.Length<3||load.Function!=entryFunction||!reachable.Contains(load.Block)
                ||!Float32(load.Arguments[0]))return false;
            uint local=PointerRoot(load.Arguments[2]);
            if(!definitions.TryGetValue(local,out var localDeclaration)||localDeclaration.Opcode!=OpVariable||localDeclaration.Function!=entryFunction
                ||localDeclaration.Arguments.Length is <3 or >4||localDeclaration.Arguments[2]!=7
                ||!definitions.TryGetValue(localDeclaration.Arguments[0],out var localPointer)||localPointer.Opcode!=OpTypePointer
                ||localPointer.Arguments.Length!=3||localPointer.Arguments[1]!=7||!Float32(localPointer.Arguments[2]))return false;
            var writes=instructions.Where(i=>i.Function==entryFunction&&reachable.Contains(i.Block)&&i.Opcode==OpStore
                &&i.Arguments.Length==2&&PointerRoot(i.Arguments[0])==local).ToArray();
            values=writes.Select(i=>i.Arguments[1]).Concat(localDeclaration.Arguments.Length==4?[localDeclaration.Arguments[3]]:Array.Empty<uint>()).ToArray();
            if(values.Length==0)return false;
            if(localDeclaration.Arguments.Length==4)return true;
            // Follow only paths with no assignment yet. Reaching this load on any such path is unsafe.
            // The enclosing CFG has already been proven acyclic, and unknown store aliases are rejected.
            var visited=new HashSet<uint>();var pending=new Stack<uint>();pending.Push(entryBlock);
            while(pending.TryPop(out uint id))
            {
                if(!visited.Add(id))continue;bool assigned=false;
                foreach(var instruction in entryBlocks[id].Instructions)
                {
                    if(ReferenceEquals(instruction,load))return false;
                    if(instruction.Opcode==OpStore&&instruction.Arguments.Length==2&&PointerRoot(instruction.Arguments[0])==local)
                    {assigned=true;break;}
                }
                if(!assigned)foreach(uint next in entryBlocks[id].Successors)pending.Push(next);
            }
            return true;
        }
        bool Zero(uint id,ushort type,int depth=0)
        {
            if(depth>32||!definitions.TryGetValue(id,out var d)||d.Arguments.Length<3)return false;
            if(d.Opcode==OpCopyObject)return Zero(d.Arguments[2],type,depth+1);
            if(type==OpTypeFloat&&d.Opcode==OpPhi&&Float32(d.Arguments[0])&&d.Arguments.Length>=4&&d.Arguments.Length%2==0)
                return Enumerable.Range(0,(d.Arguments.Length-2)/2).All(i=>Zero(d.Arguments[2+i*2],type,depth+1));
            if(type==OpTypeFloat&&LocalValues(d,out var values))return values.All(value=>Zero(value,type,depth+1));
            if(d.Opcode!=OpConstant||d.Arguments.Length!=3||!definitions.TryGetValue(d.Arguments[0],out var t)
                ||t.Opcode!=type||t.Arguments.Length<2||t.Arguments[1]!=32)return false;
            return type==OpTypeFloat?(d.Arguments[2]&0x7fffffff)==0:d.Arguments[2]==0;
        }
        bool FirstUniformValue(uint id,int depth=0)
        {
            if(depth>32||!definitions.TryGetValue(id,out var d)||d.Arguments.Length<3)return false;
            if(d.Opcode==OpCopyObject)return FirstUniformValue(d.Arguments[2],depth+1);
            uint[] values=[];
            bool merged=d.Opcode==OpPhi&&Float32(d.Arguments[0])&&d.Arguments.Length>=4&&d.Arguments.Length%2==0;
            if(merged)values=Enumerable.Range(0,(d.Arguments.Length-2)/2).Select(i=>d.Arguments[2+i*2]).ToArray();
            else merged=LocalValues(d,out values);
            if(merged)return values.All(value=>FirstUniformValue(value,depth+1)||Zero(value,OpTypeFloat,depth+1))
                &&values.Any(value=>FirstUniformValue(value,depth+1));
            if(d.Opcode!=OpLoad||!definitions.TryGetValue(d.Arguments[0],out var t)||t.Opcode!=OpTypeFloat
                ||t.Arguments.Length!=2||t.Arguments[1]!=32)return false;
            if(!definitions.TryGetValue(d.Arguments[2],out var address)||address.Opcode is not(OpAccessChain or OpInBoundsAccessChain)
                ||address.Arguments.Length<4||PointerRoot(address.Arguments[2])!=uniformVariable)return false;
            return Zero(address.Arguments[^1],OpTypeInt);
        }
        bool PositivePredicate(uint id,out bool positiveOnTrue,int depth=0)
        {
            positiveOnTrue=true;
            if(depth>32||!definitions.TryGetValue(id,out var d)||d.Arguments.Length<3)return false;
            if(d.Opcode==OpCopyObject)return PositivePredicate(d.Arguments[2],out positiveOnTrue,depth+1);
            if(d.Opcode==OpLogicalNot)
            {bool valid=PositivePredicate(d.Arguments[2],out positiveOnTrue,depth+1);positiveOnTrue=!positiveOnTrue;return valid;}
            return d.Arguments.Length==4&&(d.Opcode==OpFOrdLessThan&&Zero(d.Arguments[2],OpTypeFloat)&&FirstUniformValue(d.Arguments[3])
                ||d.Opcode==OpFOrdGreaterThan&&FirstUniformValue(d.Arguments[2])&&Zero(d.Arguments[3],OpTypeFloat));
        }

        var fetches=new List<ConditionalSpirvInstruction>();
        foreach(var instruction in instructions)
        {
            if(instruction.Opcode==OpLoad&&instruction.Arguments.Length>=3&&PointerRoot(instruction.Arguments[2])==targetVariable
                &&definitions.TryGetValue(instruction.Arguments[0],out var t)&&t.Opcode==OpTypeImage)handleLoads++;
            if(instruction.Opcode is >=87 and <=98&&instruction.Opcode!=OpImageFetch)
            {
                if(instruction.Arguments.Length<3||ImageVariable(instruction.Arguments[2])==targetVariable)
                    return Fail("The target uses an image access other than the fixture's OpImageFetch.");
            }
            if(instruction.Opcode!=OpImageFetch)continue;
            if(instruction.Arguments.Length<4)return Fail("Truncated image fetch.");
            uint root=ImageVariable(instruction.Arguments[2]);
            if(root==0)return Fail("An image fetch has unsupported descriptor provenance.");
            if(root==targetVariable)fetches.Add(instruction);
        }
        fetchCount=fetches.Count;
        if(fetchCount==0||handleLoads==0)return Fail("No actual target Depth fetch and image-handle load were found.");
        if(fetches.Any(i=>i.Function!=entryFunction||i.Block==0||i.Block==entryBlock))
            return Fail("A target fetch escaped the non-entry Compute block scope.");
        entryBlocks=blocks.Values.Where(b=>b.Function==entryFunction).ToDictionary(b=>b.Id);
        foreach(var b in entryBlocks.Values)
        {
            if(b.Instructions.Any(i=>i.Opcode is OpLoopMerge or OpFunctionCall))
                return Fail("Loops and uninlined calls are outside this direct-fixture proof.");
            var last=b.Instructions.LastOrDefault();
            if(last is null)return Fail("A Compute block has no terminator.");
            if(last.Opcode==OpBranch&&last.Arguments.Length==1)b.Successors.Add(last.Arguments[0]);
            // Slang lowers an inlined function's early return to a default-only structured switch.
            // With no literal cases this has exactly one possible successor, regardless of selector.
            else if(last.Opcode==OpSwitch&&last.Arguments.Length==2)b.Successors.Add(last.Arguments[1]);
            else if(last.Opcode==OpSwitch)return Fail("A switch with literal cases is outside this direct-fixture proof.");
            else if(last.Opcode==OpBranchConditional&&last.Arguments.Length is 3 or 5)
            {b.Successors.Add(last.Arguments[1]);b.Successors.Add(last.Arguments[2]);conditionals++;}
            else if(last.Opcode is not(OpKill or OpReturn or OpReturnValue or OpUnreachable))return Fail("Unsupported Compute block terminator.");
            if(b.Successors.Any(s=>!entryBlocks.ContainsKey(s)))return Fail("A branch targets another function or a missing block.");
        }
        HashSet<uint> Reach(uint start)
        {
            var reached=new HashSet<uint>();var pending=new Stack<uint>();pending.Push(start);
            while(pending.TryPop(out uint id))if(reached.Add(id))foreach(uint next in entryBlocks[id].Successors)pending.Push(next);
            return reached;
        }
        reachable=Reach(entryBlock);
        if(fetches.Any(i=>!reachable.Contains(i.Block)))return Fail("The target fetch is unreachable from Compute entry.");
        if(instructions.Any(i=>i.Function==entryFunction&&reachable.Contains(i.Block)&&i.Opcode==OpStore
            &&(i.Arguments.Length!=2||PointerRoot(i.Arguments[0])==0)))return Fail("A reachable store has unsupported pointer provenance.");
        var predecessors=reachable.ToDictionary(id=>id,_=>new List<uint>());
        foreach(uint id in reachable)foreach(uint next in entryBlocks[id].Successors)if(reachable.Contains(next))predecessors[next].Add(id);
        // Acyclic direct fixture only: false reachability must not re-enter its enabling branch.
        var degrees=predecessors.ToDictionary(p=>p.Key,p=>p.Value.Count);var ready=new Queue<uint>(degrees.Where(p=>p.Value==0).Select(p=>p.Key));int removed=0;
        while(ready.TryDequeue(out uint id)){removed++;foreach(uint next in entryBlocks[id].Successors)if(degrees.ContainsKey(next)&&--degrees[next]==0)ready.Enqueue(next);}
        if(removed!=reachable.Count)return Fail("A cyclic CFG is outside this direct-fixture proof.");
        var dominators=reachable.ToDictionary(id=>id,id=>id==entryBlock?new HashSet<uint>{id}:new HashSet<uint>(reachable));
        bool changed;
        do
        {
            changed=false;
            foreach(uint id in reachable.Where(id=>id!=entryBlock))
            {
                var next=new HashSet<uint>(reachable);
                foreach(uint predecessor in predecessors[id])next.IntersectWith(dominators[predecessor]);
                next.Add(id);if(!dominators[id].SetEquals(next)){dominators[id]=next;changed=true;}
            }
        }while(changed);
        foreach(var guard in entryBlocks.Values.Where(b=>reachable.Contains(b.Id)))
        {
            var branch=guard.Instructions[^1];
            if(branch.Opcode!=OpBranchConditional||!guard.Instructions.Any(i=>i.Opcode==OpSelectionMerge)
                ||!PositivePredicate(branch.Arguments[0],out bool positiveOnTrue))continue;
            uint enabled=branch.Arguments[positiveOnTrue?1:2],disabled=branch.Arguments[positiveOnTrue?2:1];
            if(enabled==disabled)continue;
            var on=Reach(enabled);var off=Reach(disabled);
            if(fetches.All(i=>on.Contains(i.Block)&&!off.Contains(i.Block)&&dominators[i.Block].Contains(guard.Id)&&dominators[i.Block].Contains(enabled)))
                return new(true,resourceBinding,fetchCount,fetchCount,handleLoads,conditionals,
                    $"set=0 binding={resourceBinding}; target OpImageFetch={fetchCount}, guarded={fetchCount}, handle OpLoad={handleLoads}; a positive raw-uniform/zero-only value successor dominates every fetch and disabled successor cannot reach any fetch. Default-only switches retain their sole edge; local values require definite assignment and known writes.");
        }
        return Fail("No uniform-positive branch dominates every actual target fetch while excluding its disabled path.");
    }

    private sealed record ConditionalSpirvInstruction(ushort Opcode,uint[] Arguments,uint Function,uint Block);
    private sealed class ConditionalSpirvBlock(uint id,uint function)
    {
        internal uint Id {get;}=id;
        internal uint Function {get;}=function;
        internal List<ConditionalSpirvInstruction> Instructions {get;}=[];
        internal List<uint> Successors {get;}=[];
    }
}
