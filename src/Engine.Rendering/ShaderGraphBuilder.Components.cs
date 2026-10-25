namespace Engine.Rendering;

public sealed partial class ShaderGraphBuilder
{
    public const int MaximumComponentInvocations = 128;
    private bool componentConstructionFailed;
    private int componentConstructionDepth;
    private sealed record ComponentReceipt(int Invocation, ShaderComponentContract Contract, int Start, int End,
        int[] Roots, int[] Inputs, string[] Resources, ShaderSourceSpan Source);
    private readonly List<ComponentReceipt> componentReceipts = [];

    internal T ComposeComponent<T>(ShaderComponentContract contract, ShaderComponentBindings inputs,
        Func<T> compose, Func<T, ShaderComponentBindings> projectOutputs, ShaderSourceSpan source)
    {
        Mutable(); ArgumentNullException.ThrowIfNull(inputs);
        if (componentReceipts.Count + componentConstructionDepth >= MaximumComponentInvocations)
            throw ShaderErrors.Fail("SHADER_COMPONENT_BOUNDS", "The graph supports at most 128 component invocations.", actual: contract.Id);
        int[] inputRoots = ValidateComponentValues(contract.Inputs, inputs.Values, contract.Id, "input");
        string[] inputResources = ValidateComponentResources(contract.Resources, inputs.Resources, contract.Id);
        var allowedDependencies = ShaderAuthoringInspection.Dependencies(nodes, inputRoots);
        var allowedResources = inputResources.ToHashSet(StringComparer.Ordinal);
        var previousResources = resources.Keys.ToHashSet(StringComparer.Ordinal);
        int start = nodes.Count, invocation = componentReceipts.Count + componentConstructionDepth;
        componentConstructionDepth++;
        try
        {
            T output = compose(); var binding = projectOutputs(output) ?? throw ShaderErrors.Fail("SHADER_COMPONENT_OUTPUT", "The output projection cannot be null.");
            if (resources.Keys.Any(name => !previousResources.Contains(name)))
                throw ShaderErrors.Fail("SHADER_COMPONENT_HIDDEN_RESOURCE", "Bind owned resources before composing the component.", actual: contract.Id);
            if (binding.Resources.Length != 0) throw ShaderErrors.Fail("SHADER_COMPONENT_OUTPUT_RESOURCE", "Resources are input requirements; components return expression ports.");
            int[] roots = ValidateComponentValues(contract.Outputs, binding.Values, contract.Id, "output");
            foreach (var node in nodes.Skip(start))
            {
                if (node.Operation is ShaderOperation.Input or ShaderOperation.Uniform)
                    throw ShaderErrors.Fail("SHADER_COMPONENT_HIDDEN_PARAMETER", "Project parameters as explicit input ports before composing the component.", node, actual: contract.Id);
                foreach (int argument in node.Arguments) if (argument < start && !allowedDependencies.Contains(argument))
                    throw ShaderErrors.Fail("SHADER_COMPONENT_HIDDEN_INPUT", "A captured expression was not declared by an input port.", node, actual: contract.Id);
                if (node.Name is { } name && resources.ContainsKey(name) && !allowedResources.Contains(name))
                    throw ShaderErrors.Fail("SHADER_COMPONENT_HIDDEN_RESOURCE", "Declare every resource sampled by the component as a real resource input.", node, actual: name);
                if (node.Operation == ShaderOperation.DirectLightingShadowed && !allowedResources.Contains("sceneLights"))
                    throw ShaderErrors.Fail("SHADER_COMPONENT_HIDDEN_RESOURCE", "Shadowed direct lighting also reads sceneLights.", node, actual: "sceneLights");
            }
            foreach (int root in roots) if (root < start && !allowedDependencies.Contains(root))
                throw ShaderErrors.Fail("SHADER_COMPONENT_HIDDEN_INPUT", "An output references an undeclared captured expression.", Node(root), actual: contract.Id);
            componentReceipts.Add(new(invocation, contract, start, nodes.Count, roots, inputRoots, inputResources, source)); return output;
        }
        catch (ShaderBuildException error)
        {
            componentConstructionFailed = true;
            throw new ShaderBuildException(error.Diagnostic with { Hint = "Component " + contract.Id + ": " + (error.Diagnostic.Hint ?? "construct a separate candidate graph.") });
        }
        catch { componentConstructionFailed = true; throw; }
        finally { componentConstructionDepth--; }
    }

    /// <summary>Development-side component receipts. Inspection never prunes a node or changes the canonical Shader IR.</summary>
    public ShaderComponentInspection[] InspectComponents()
    {
        return componentReceipts.OrderBy(r => r.Invocation).Select(r =>
        {
            var reachable = ShaderAuthoringInspection.Dependencies(nodes, r.Roots);
            var authored = nodes.Skip(r.Start).Take(r.End - r.Start).ToArray();
            int ownReachable = reachable.Count(id => id >= r.Start && id < r.End);
            return new ShaderComponentInspection(r.Invocation, r.Contract.Id, r.Start, authored.Length, ownReachable,
                authored.Length - ownReachable, reachable.Count(id => id < r.Start), authored.Count(n => n.Operation == ShaderOperation.Native),
                authored.Count(ShaderAuthoringInspection.IsSample), authored.Where(n => n.Name is { } name && resources.ContainsKey(name))
                    .Select(n => n.Name!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
                authored.Where(n => n.Operation == ShaderOperation.Native).Select(n => n.Name!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
                [.. r.Roots], r.Contract.Stages);
        }).ToArray();
    }

    /// <summary>Isolated typed ports and actual resource names for the already authored component receipts.</summary>
    public ShaderComponentDeclaration[] InspectComponentDeclarations()
    {
        var structures = InspectComponents().ToDictionary(s => s.Invocation);
        return componentReceipts.OrderBy(r => r.Invocation).Select(r => new ShaderComponentDeclaration(
            structures[r.Invocation], r.Source,
            r.Contract.Inputs.Select((p, i) => new ShaderComponentValueInspection(p.Name, p.Type, p.Semantic,
                r.Inputs[i], Node(r.Inputs[i]).Source)).ToArray(),
            r.Contract.Outputs.Select((p, i) => new ShaderComponentValueInspection(p.Name, p.Type, p.Semantic,
                r.Roots[i], Node(r.Roots[i]).Source)).ToArray(),
            r.Contract.Resources.Select((p, i) => new ShaderComponentResourceInspection(p.Name, r.Resources[i],
                p.Kind, p.Type, p.Semantic)).ToArray())).ToArray();
    }

    private int[] ValidateComponentValues(ShaderComponentPort[] ports, ShaderComponentValue[] values, string id, string side)
    {
        if (values.Length != ports.Length || values.Select(v => v.Name).Distinct(StringComparer.Ordinal).Count() != values.Length)
            throw ShaderErrors.Fail("SHADER_COMPONENT_PORT_BINDING", "Bind every declared " + side + " port exactly once.", actual: id);
        var result = new int[ports.Length];
        for (int i = 0; i < ports.Length; i++)
        {
            var port = ports[i]; var match = values.Where(v => v.Name == port.Name).ToArray();
            if (match.Length != 1) throw ShaderErrors.Fail("SHADER_COMPONENT_PORT_BINDING", "A declared " + side + " port is missing.", actual: id + "/" + port.Name);
            var value = match[0].Value;
            if (!ReferenceEquals(value.Builder, this)) throw ShaderErrors.Fail("SHADER_GRAPH_OWNER", "A component port belongs to another graph or is a default value.", actual: id + "/" + port.Name);
            var node = Node(value.NodeId); RequireConditionalReference(node); RequireFoldReference(node);
            if (node.Type != port.Type || node.Semantic != port.Semantic)
                throw ShaderErrors.Fail("SHADER_COMPONENT_PORT_TYPE", "The value does not satisfy the typed port contract.", node,
                    port.Type + "/" + port.Semantic, node.Type + "/" + node.Semantic, "Component " + id + "/" + side + "/" + port.Name);
            result[i] = node.Id;
        }
        return result;
    }

    private string[] ValidateComponentResources(ShaderComponentResourcePort[] ports, ShaderComponentResource[] values, string id)
    {
        if (values.Length != ports.Length || values.Any(v => v is null) || values.Select(v => v.Name).Distinct(StringComparer.Ordinal).Count() != values.Length)
            throw ShaderErrors.Fail("SHADER_COMPONENT_RESOURCE_BINDING", "Bind every resource port exactly once.", actual: id);
        var result = new string[ports.Length];
        for (int i = 0; i < ports.Length; i++)
        {
            var port = ports[i]; var match = values.Where(v => v.Name == port.Name).ToArray();
            if (match.Length != 1) throw ShaderErrors.Fail("SHADER_COMPONENT_RESOURCE_BINDING", "A declared resource port is missing.", actual: id + "/" + port.Name);
            var value = match[0]; var binding = value.Binding;
            if (!ReferenceEquals(value.Owner, this) || !resources.TryGetValue(binding.Name, out var owned) || owned != binding)
                throw ShaderErrors.Fail("SHADER_RESOURCE_OWNER", "A component resource belongs to another graph or is missing.", actual: id + "/" + port.Name);
            if (binding.Kind != port.Kind || binding.Type != port.Type || binding.Semantic != port.Semantic)
                throw ShaderErrors.Fail("SHADER_COMPONENT_RESOURCE_TYPE", "The resource does not satisfy its port contract.",
                    expected: port.Kind + "/" + port.Type + "/" + port.Semantic, actual: binding.Kind + "/" + binding.Type + "/" + binding.Semantic,
                    hint: "Component " + id + "/resource/" + port.Name);
            result[i] = binding.Name;
        }
        return result;
    }

    private void RequireComponentStage(ShaderStage stage)
    {
        if (componentConstructionDepth != 0) throw ShaderErrors.Fail("SHADER_COMPONENT_BUILD", "Build cannot be called from a component factory.");
        foreach (var receipt in componentReceipts) if (!receipt.Contract.Stages.Contains(stage))
            throw ShaderErrors.Fail("SHADER_COMPONENT_STAGE", "A component does not support the requested Shader stage.", expected: string.Join(",", receipt.Contract.Stages), actual: receipt.Contract.Id + "/" + stage);
    }
    private void RequireValidComponentConstruction()
    {
        if (componentConstructionFailed) throw ShaderErrors.Fail("SHADER_COMPONENT_CONSTRUCTION_FAILED", "A component factory failed; construct a separate candidate graph.");
    }
}
