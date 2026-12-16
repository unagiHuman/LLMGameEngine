using THREE = Engine.Three.THREE;

namespace Engine.Rendering.Live;

/// <summary>Cook the named materials discovered in the shared Three.js-style scene factory.</summary>
public abstract class ThreeMaterialModule<TScene> : ISkeletonMaterialPrograms
#if SHADER_DEVELOPMENT_WORKER
    , IDevelopmentThreeModule, IDevelopmentThreePrograms
#endif
    where TScene : THREE.IScene
{
#if SHADER_DEVELOPMENT_WORKER
    private THREE.WebGLRenderer? shared;
    THREE.WebGLRenderer IDevelopmentThreeModule.SharedRenderer { set => shared = value; }
    private IReadOnlyList<THREE.ThreeMaterialRecipe>? recipes;
    IReadOnlyList<THREE.ThreeMaterialRecipe>? IDevelopmentThreePrograms.Recipes => recipes;
#endif
    public IReadOnlyList<SkeletonMaterialProgram> BuildMaterialPrograms()
        =>
#if SHADER_DEVELOPMENT_WORKER
        (recipes =
#endif
        (
#if SHADER_DEVELOPMENT_WORKER
            shared ??
#endif
            THREE.WebGLRenderer.CreateScene<TScene>()).CapturePrograms()
#if SHADER_DEVELOPMENT_WORKER
        )
#endif
        .Select(recipe =>
        {
            var material = recipe.Cook();
            return new SkeletonMaterialProgram(recipe.Id, material.Fragment, material.Vertex,
                InitialUniforms: material.InitialUniforms)
            {
                CookFacingNormals = recipe.CookFacingNormals,
                AuthorMaterialLabel = recipe.Material.DiagnosticLabel(recipe.Id)
            };
        }).ToArray();
}
