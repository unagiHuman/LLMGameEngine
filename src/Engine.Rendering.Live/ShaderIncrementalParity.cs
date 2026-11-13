#if SHADER_DEVELOPMENT_WORKER
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using System.Text;

namespace Engine.Rendering.Live;

internal static class ShaderIncrementalParity
{
    internal static int Run()
    {
        const string original = "#define FLAG\nusing System;\npublic class Demo { const float Value = .5f; public static string Text => \"波\"; }\n";
        string[] samples = [original,
            original.Replace(".5f", ".8f", StringComparison.Ordinal),
            original.Replace(".5f", ".8f", StringComparison.Ordinal).Replace("public static", "// comment\npublic static", StringComparison.Ordinal),
            original.Replace(".5f", ".8f", StringComparison.Ordinal).Replace(" }\n", " public int X() => 3; }\n", StringComparison.Ordinal),
            original + "public class Broken { invalid thing;\n",
            "#if FLAG\r\npublic class Other { string 名 = \"雪\"; }\r\n#endif\r\n",
            "", original, original.Replace("波", "波🌊", StringComparison.Ordinal), original];
        var options=new CSharpParseOptions(LanguageVersion.CSharp14);
        SyntaxTree previous=CSharpSyntaxTree.ParseText(SourceText.From(samples[0],Encoding.UTF8,SourceHashAlgorithm.Sha256),options,"fixture.cs");
        for(int i=1;i<samples.Length;i++)
        {
            var actual=RenderLiveCompiler.ParseChanged(previous,samples[i]);
            var expected=CSharpSyntaxTree.ParseText(SourceText.From(samples[i],Encoding.UTF8,SourceHashAlgorithm.Sha256),options,"fixture.cs");
            var a=actual.GetRoot();var b=expected.GetRoot();
            if(a.ToFullString()!=b.ToFullString() || !SyntaxFactory.AreEquivalent((CSharpSyntaxNode)a,(CSharpSyntaxNode)b) ||
                !actual.GetText().GetChecksum().SequenceEqual(expected.GetText().GetChecksum()) ||
                !actual.GetDiagnostics().Select(d=>d.ToString()).SequenceEqual(expected.GetDiagnostics().Select(d=>d.ToString())))
                throw new InvalidOperationException("INCREMENTAL_PARSE_MISMATCH: case="+i);
            previous=actual;
        }
        return samples.Length-1;
    }
}
#endif
