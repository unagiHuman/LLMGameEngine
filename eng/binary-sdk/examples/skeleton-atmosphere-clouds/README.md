# HDR Forward sky, aerial perspective and clouds

Copy this example's `GameRules.cs` and `AuthorShaders` into a new `game-skeleton`. `ConfigureScene` builds the sky, aerial perspective and finite cloud layer in linear HDR using the same scene depth. It applies ACES Filmic at exposure 1 after the cloud composite. Capture `near` and `far`; change the tick to see the density offset sent through `SceneDraw.SetShaderValue`.

The atmosphere returns scattered radiance per steradian. In `PostModule.cs.txt` and `GameRules.cs`, the example uses the same elevated sun direction and explicit `SolarIrradiance` of 14 in scene units. The higher irradiance gives the sky usable radiance at exposure 1. The ground material uses a separate light intensity multiplier to keep its highlights in range. The higher, partly open cloud layer adds explicit diffuse incident radiance to keep clouds lit away from the solar direction. Ground albedo and a larger sky cube make the horizon less abrupt.

For cloud ground shadows, use `CloudGroundShadowAuthoring.Build` in a Deferred lighting graph.

To sample cloud transmittance in an author post shader, use `VolumetricCloudLowResolutionAuthoring.Build` and bind its `Transport.Transmittance` buffer by name in `SkeletonPostPass.Samples`. `CloudGroundShadowAuthoring.RequireDeferredReceiver` checks whether a view can receive the Deferred ground-shadow contribution.
