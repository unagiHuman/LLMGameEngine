using System.Text;
using System.Text.Json;

namespace Engine.Rendering;

public static partial class RenderSceneDocumentJson
{
    public static RenderSceneDocument Load(string path,RenderBudgetPolicy budget)
    {
        ArgumentNullException.ThrowIfNull(budget);
        budget.ValidateInput(new FileInfo(path).Length);
        return ParseBudget(File.ReadAllText(path),budget);
    }
    private static RenderSceneDocument ParseBudget(string json,RenderBudgetPolicy budget)
    {
        ArgumentNullException.ThrowIfNull(budget);ArgumentNullException.ThrowIfNull(json);
        budget.ValidateInput(Encoding.UTF8.GetByteCount(json));
        using var document=JsonDocument.Parse(json,new JsonDocumentOptions{MaxDepth=18});var root=document.RootElement;
        int schema = root.GetProperty("schemaVersion").GetInt32();
        if(schema is 17 or 18 or 19 or 20 or 21)return ReadRenderViews(root,budget);
        if(schema!=10)return ParseCore(json,null);
        return ReadBudgetedScene(root, budget);
    }

    // ThreeAssetSnapshot has already verified the product hash. Use its embedded
    // policy for both the JSON and the decoded scene, without inventing a reader limit.
    internal static RenderSceneDocument ParseCookedModel(string json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 18 });
        var root = document.RootElement;
        if (root.GetProperty("schemaVersion").GetInt32() != 10) return ParseCore(json, null);
        var policy = RenderBudgetPolicy.Read(root.GetProperty("budget"));
        policy.ValidateInput(Encoding.UTF8.GetByteCount(json));
        return ReadBudgetedScene(root, policy);
    }

    private static RenderSceneDocument ReadBudgetedScene(JsonElement root, RenderBudgetPolicy budget)
    {
        Fields(root,"schemaVersion","capability","budget","scene");
        if(Text(root,"capability")!=RenderSceneBudget.Capability)throw new RenderContractException("SCENE_DOCUMENT_CAPABILITY");
        var requested=RenderBudgetPolicy.Read(root.GetProperty("budget"));
        if(requested.InputBytes>budget.InputBytes||requested.NativeBytes>budget.NativeBytes)throw new RenderContractException("SCENE_DOCUMENT_READER_BUDGET");
        return ParseCore(root.GetProperty("scene").GetRawText(),requested);
    }
}
