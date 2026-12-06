# Retained forest with a shadow-only caster

Generate a Windows game skeleton with `new-game.ps1`. Copy `GameRules.cs` and
the `AuthorShaders` directory into it.
Start a development session with `dev-game.ps1` on an SDK that includes this example.

One `RetainedInstanceSet` registers 1,089 trees. The main camera draws each
tree's trunk and three crowns. The sun's cascade selects the forest by its
shared mask. Its depth pass draws two crossed cards per tree, deformed by
the named caster's vertex shader and trimmed by its fragment `discard`.
Other color views select the same retained rows with their own `Layers` masks.

The color layer lookup uses `RenderViews.InstanceLayers`, then the set mask,
then bit 1. The cascade uses its own `RenderDirectionalShadow.WithInstanceLayers`
overrides, followed by the same set fallback. Set `FOREST_SHADOW_PROXY=off` before
launch to measure the original detailed geometry casting the sun shadow.

The caster requires Windows Vulkan Forward and registered static geometry.
Omit the caster's mesh ID to reuse the color mesh with its separate depth shader.
Point-light cube shadows and portable scene export reject the runtime declaration.
