# glTF model, HDR sky and orbit camera

Create a Windows game with `new-game.ps1 -Template game-three -Name ThreeGltf`. Copy the example's `AuthorShaders/ThreeScene.cs` and `assets` folder into it. Generate the sky locally with `node make-sky.mjs <game>/assets/studio.hdr`, then run `build-game.ps1 -Project <game> -OutputDirectory <new-output>`.

Drag left to orbit, drag right to pan and scroll to change distance. Fox uses the glTF bind pose. The sky lights the model and floor, and the directional light casts the model's shadow. The final screen uses ACES Filmic tone mapping. Saving a changed glTF or HDR in a development session prepares a replacement generation before retiring the active one.

Fox comes from the Khronos glTF Sample Assets. Model by PixelMannen (CC0 1.0), rigging and animation by tomkranis (CC BY 4.0), and glTF conversion by Asobo Studio and scurest (CC BY 4.0). See the included licenses. [Upstream attribution](https://github.com/KhronosGroup/glTF-Sample-Assets/tree/main/Models/Fox)
