using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// <summary>Build-host source analysis only. Declared literal/const/helper keys are frozen, including absent values.
/// Runtime-derived key construction is refused rather than silently changing the exported game configuration.</summary>
internal static class SourceConfigurationKeys
{
    public static string[] Find(IEnumerable<string> sources)
    {
        var roots=sources.Select(s=>CSharpSyntaxTree.ParseText(s).GetRoot()).ToArray();
        var calls=roots.SelectMany(r=>r.DescendantNodes().OfType<InvocationExpressionSyntax>()).ToArray();
        var constants=roots.SelectMany(r=>r.DescendantNodes().OfType<VariableDeclaratorSyntax>())
            .Where(v=>v.Parent is VariableDeclarationSyntax {Type:PredefinedTypeSyntax type}&&type.Keyword.IsKind(SyntaxKind.StringKeyword)
                &&v.Parent.Parent is FieldDeclarationSyntax field&&field.Modifiers.Any(SyntaxKind.ConstKeyword))
            .Where(v=>v.Initializer?.Value is LiteralExpressionSyntax literal&&literal.IsKind(SyntaxKind.StringLiteralExpression))
            .GroupBy(v=>v.Identifier.ValueText,StringComparer.Ordinal).ToDictionary(g=>g.Key,g=>g.Select(v=>((LiteralExpressionSyntax)v.Initializer!.Value).Token.ValueText).Distinct(StringComparer.Ordinal).ToArray(),StringComparer.Ordinal);
        var keys=new HashSet<string>(StringComparer.Ordinal);
        foreach(var call in calls.Where(c=>c.Expression is MemberAccessExpressionSyntax access&&access.Name.Identifier.ValueText=="GetEnvironmentVariable"&&access.Expression.ToString() is "Environment" or "System.Environment"))
        {
            if(call.ArgumentList.Arguments.Count!=1)throw new ArgumentException("SOURCE_ENVIRONMENT_TARGET_UNSUPPORTED: use the process configuration getter.");
            Resolve(call.ArgumentList.Arguments[0].Expression,call,0,new HashSet<string>(StringComparer.Ordinal));
        }
        return keys.Order(StringComparer.Ordinal).ToArray();

        void Resolve(ExpressionSyntax expression,SyntaxNode context,int depth,HashSet<string> visited)
        {
            if(depth>8)throw new ArgumentException("SOURCE_ENVIRONMENT_KEY_RECURSIVE");
            if(expression is LiteralExpressionSyntax literal&&literal.IsKind(SyntaxKind.StringLiteralExpression)){keys.Add(literal.Token.ValueText);return;}
            string name=expression switch{IdentifierNameSyntax id=>id.Identifier.ValueText,MemberAccessExpressionSyntax member=>member.Name.Identifier.ValueText,_=>""};
            if(constants.TryGetValue(name,out var values)&&values.Length==1){keys.Add(values[0]);return;}
            var method=context.AncestorsAndSelf().OfType<MethodDeclarationSyntax>().FirstOrDefault();
            int parameter=method?.ParameterList.Parameters.IndexOf(method.ParameterList.Parameters.FirstOrDefault(p=>p.Identifier.ValueText==name)!)??-1;
            if(method is not null&&parameter>=0)
            {
                string identity=method.Identifier.ValueText+"/"+parameter;if(!visited.Add(identity))throw new ArgumentException("SOURCE_ENVIRONMENT_KEY_RECURSIVE: "+identity);
                var callers=calls.Where(c=>(c.Expression switch{IdentifierNameSyntax id=>id.Identifier.ValueText,MemberAccessExpressionSyntax member=>member.Name.Identifier.ValueText,_=>""})==method.Identifier.ValueText&&c.ArgumentList.Arguments.Count>parameter).ToArray();
                if(callers.Length==0)throw new ArgumentException("SOURCE_ENVIRONMENT_KEY_UNDECLARED: "+identity);
                foreach(var caller in callers)Resolve(caller.ArgumentList.Arguments[parameter].Expression,caller,depth+1,new HashSet<string>(visited,StringComparer.Ordinal));
                return;
            }
            throw new ArgumentException("SOURCE_ENVIRONMENT_KEY_UNDECLARED: "+expression+". Use a literal/const key or a bounded helper whose callers declare literal/const keys.");
        }
    }
}
