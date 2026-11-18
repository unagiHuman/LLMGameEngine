# GLSL translucent water

The source project links the [SDK scene and shader code](../../eng/binary-sdk/examples/glsl-translucent-water/WaterScene.cs). Build with `EnableGameDevelopment=true`. Run the product with a command, the source root, the fixed cooked shader directory and a new output directory.

- `capture` writes the two fixed-camera 1920×1080 phases.
- `compare` captures the same phases with the refraction offset set to zero and captures the opaque scene by itself.
- `verify` exchanges a translucent material in a live development session, then checks that a GPU-rejected candidate leaves the accepted frame and its resources in place.
- `stats` presents at 1920×1080 for 30 seconds with producer Vulkan timestamps and no image readback.
