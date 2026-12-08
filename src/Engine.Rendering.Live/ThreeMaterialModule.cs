using THREE = Engine.Three.THREE;

namespace Engine.Rendering.Live;

/// <summary>Cook the named materials discovered in the shared Three.js-style scene factory.</summary>
public abstract class ThreeMaterialModule<TScene> : ISkeletonMaterialPrograms where TScene : THREE.IScene
{
    public IReadOnlyList<SkeletonMaterialProgram> BuildMaterialPrograms()
        => THREE.WebGLRenderer.CreateScene<TScene>().CapturePrograms().Select(recipe =>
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
