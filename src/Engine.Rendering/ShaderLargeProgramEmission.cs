using System.Globalization;
using System.Text.RegularExpressions;

namespace Engine.Rendering;

// Outline only ordinary consecutive node declarations. Control-flow boundaries and
// special multi-result declarations remain in their original lexical scopes.
internal static class ShaderLargeProgramEmission
{
    private const int ChunkSize = 128;
    private const int MinimumChunkSize = 32;
    private static readonly Regex Declaration = new(@"^\s*(float[234]?|bool) (_engineN\d+) = (.*);$", RegexOptions.CultureInvariant);
    private static readonly Regex Reference = new(@"\b_engineN\d+\b", RegexOptions.CultureInvariant);

    internal static void Split(List<string> lines, List<ShaderSourceMapEntry> map, ShaderProgram program, int entry)
    {
        var original = lines.ToArray();
        var nodes = program.NodeData.ToArray();
        // Keep the original compiler protection for long straight-line regions
        // and long Fold bodies. This selects an emission strategy, not a limit
        // on accepted programs or their declared budgets.
        var folds = nodes.Where(node=>node.Operation==ShaderOperation.FoldRange)
            .Select(node=>(Start:(int)node.Values[1],End:node.Id))
            .OrderBy(region=>region.Start).ToArray();
        // Graph callees introduce additional compiler inlining inside each chunk.
        // Keep chunks outlined in that case so the combined body stays bounded.
        bool inlineChunks=folds.Length!=0 && program.GraphFunctionData.Count==0;
        int regionStart=0;
        foreach(var fold in folds)
        {
            if(fold.Start-regionStart>3072||fold.End-fold.Start>1024)inlineChunks=false;
            regionStart=fold.End+1;
        }
        if(nodes.Length-regionStart>3072)inlineChunks=false;
        var types = new Dictionary<string,string>(StringComparer.Ordinal);
        var lastUse = new Dictionary<string,int>(StringComparer.Ordinal);
        for (int i=entry+2;i<original.Length;i++)
        {
            var declaration=Declaration.Match(original[i]);
            if(declaration.Success)types[declaration.Groups[2].Value]=declaration.Groups[1].Value;
            foreach(Match reference in Reference.Matches(original[i]))lastUse[reference.Value]=i;
        }
        bool Eligible(int i)
        {
            var m=Declaration.Match(original[i]);
            if(!m.Success || m.Groups[3].Value.Contains("_engineViewGroup",StringComparison.Ordinal))return false;
            string id=m.Groups[2].Value[8..];
            if(!int.TryParse(id,NumberStyles.None,CultureInfo.InvariantCulture,out int n)||n<0||n>=nodes.Length)return false;
            return nodes[n].Operation is not (ShaderOperation.Input or ShaderOperation.Uniform or ShaderOperation.FoldIndex);
        }
        var helpers=new List<(string Text,int Original)>();
        var body=new List<(string Text,int Original)>();
        string prefix="_engineLargeChunk";
        while(original.Any(line=>line.Contains(prefix,StringComparison.Ordinal)))prefix+="_";
        for(int i=entry+2;i<original.Length;)
        {
            int end=i;
            while(end<original.Length && end-i<ChunkSize && Eligible(end))end++;
            if(end-i<MinimumChunkSize){body.Add((original[i],i));i++;continue;}
            var group=original[i..end].Select(line=>Declaration.Match(line)).ToArray();
            var definitions=group.Select(m=>m.Groups[2].Value).ToHashSet(StringComparer.Ordinal);
            var inputs=group.SelectMany(m=>Reference.Matches(m.Groups[3].Value).Cast<Match>().Select(x=>x.Value))
                .Where(name=>!definitions.Contains(name)).Distinct(StringComparer.Ordinal).ToArray();
            if(inputs.Any(name=>!types.ContainsKey(name)))
            {for(;i<end;i++)body.Add((original[i],i));continue;}
            var outputs=group.Select(m=>m.Groups[2].Value).Where(name=>lastUse[name]>=end).ToArray();
            var outputSet=outputs.ToHashSet(StringComparer.Ordinal);
            string name=prefix+helpers.Count.ToString(CultureInfo.InvariantCulture);
            var parameters=inputs.Select(value=>types[value]+" "+value).Concat(outputs.Select(value=>"out "+types[value]+" "+value));
            helpers.Add(($"{(inlineChunks?"":"[noinline] ")}void {name}({string.Join(", ",parameters)}) {{",-1));
            for(int j=0;j<group.Length;j++)
            {
                var m=group[j];string target=m.Groups[2].Value;
                helpers.Add((outputSet.Contains(target)?"    "+target+" = "+m.Groups[3].Value+";":original[i+j],i+j));
            }
            helpers.Add(("}",-1));
            foreach(string value in outputs)body.Add(($"    {types[value]} {value};",-1));
            body.Add(($"    {name}({string.Join(", ",inputs.Concat(outputs))});",-1));
            i=end;
        }
        if(helpers.Count==0)return;
        var transformed=new List<string>();
        var remap=new int[original.Length];
        void Add(string text,int old){transformed.Add(text);if(old>=0)remap[old]=transformed.Count;}
        for(int i=0;i<entry;i++)Add(original[i],i);
        foreach(var item in helpers)Add(item.Text,item.Original);
        Add(original[entry],entry);Add(original[entry+1],entry+1);
        foreach(var item in body)Add(item.Text,item.Original);
        for(int i=0;i<map.Count;i++)
        {
            var item=map[i];int start=remap[item.GeneratedLineStart-1],end=remap[item.GeneratedLineEnd-1];
            map[i]=item with { GeneratedLineStart=Math.Min(start,end),GeneratedLineEnd=Math.Max(start,end) };
        }
        lines.Clear();lines.AddRange(transformed);
    }
}
