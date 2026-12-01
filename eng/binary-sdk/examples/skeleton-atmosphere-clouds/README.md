# HDR Forward sky, aerial perspective and clouds

Use this example's `GameRules.cs` and `AuthorShaders` in a new skeleton. `ConfigureScene` composes the existing sky, aerial perspective and finite cloud layer against the same scene depth. The atmosphere and cloud lighting share the sun, and tone mapping follows cloud compositing. The game varies the density offset through `SceneDraw.SetShaderValue`. Capture `near` and `far`. For cloud ground shadows, use `CloudGroundShadowAuthoring.Build` in a Deferred lighting graph.

To sample cloud transmittance in an author post shader, use `VolumetricCloudLowResolutionAuthoring.Build` and bind its `Transport.Transmittance` buffer by name in `SkeletonPostPass.Samples`. `CloudGroundShadowAuthoring.RequireDeferredReceiver` checks whether a view can receive the Deferred ground-shadow contribution.
