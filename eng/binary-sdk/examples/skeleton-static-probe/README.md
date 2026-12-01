# Static local diffuse probe

Use this example's `GameRules.cs` and `AuthorShaders` in a new skeleton. `SceneDraw.DiffuseProbe` takes the static placement and a direct-light capture scene. It bakes six HDR faces and a cosine-convolved cube at the first GPU frame, then supplies `canopyCube` to the receiver. The GLSL material controls its falloff and diffuse contribution. Capture `near` and `far`. The startup receiver uses a single HDR Forward view.
