# Retain static mesh data

Generate a game with `new-game.ps1` and replace its `GameRules.cs` with this example. Run the ordinary game or a development session. Each `Describe` registers the floor while reusing its private mesh snapshot.

Build a new `RetainedForwardMesh` when the geometry changes. The builder validates the candidate geometry and keeps the accepted declaration if it rejects the change. See `find-api.ps1 -Type RetainedForwardMesh` and `find-api.ps1 -Type RenderSceneBuilder -Member AddRetainedMesh`.
