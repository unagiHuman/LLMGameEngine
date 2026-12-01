# Terrain height in material and post

Use this example's `GameRules.cs` and `AuthorShaders` in a new skeleton. The material calls `WorldTerrainHeightAuthoring.Bind` on its shader graph and binds the immutable Data asset through its named program. The final GLSL post consumes the same typed exact triangle lookup as a scalar. `ConfigurePost` uses `colors.BindTerrainHeight` to bind the post's texture. The sample colors the slope by height and uses its center height to grade the whole frame.
