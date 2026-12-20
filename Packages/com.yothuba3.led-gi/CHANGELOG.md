# Changelog

## [0.3.0] - 2026-12-20

- **`LedGi/LEDLit`.** A lit surface shader with the maps of URP Lit (base, metallic and smoothness, normal, occlusion, emission, alpha clipping), lit by the LED light and the URP lights. From Unity 6.7 (URP 17.7) it takes part in the screen space reflections of URP: where a reflection is found it stands in for the LED light's own reflection. It also reads Surface Cache GI and screen space ambient occlusion. In older Unity versions it gives the picture of `LedGi/Surface`.
- **Traced shadows.** **Led Gi Traced Shadows** gives the shadows of moving objects without a shadow map per LED: for curved panels, panel groups and moving panels too, in every active area a camera sees. Rays through the ray tracing hardware of the GPU, or through voxels without it; **Building** lets everything block by rays where nothing can be baked (ray tracing hardware only). `LedGiSampleLight` multiplies the result in (`LedGiTracedOpen`), so no shader has to change. From a script: `LedGiArea.CurrentWeights`, `LedGiTracedShadows.TilePoints`.
- **Renamed: `LedGiStage` is now `LedGiArea`** (**Led Gi Area** in the Inspector), and `LedGiBars.addToStage` is `addToArea`. It is a box of space with the panels that light it, not a stage. Scenes and prefabs of 0.2.0 open as before. In scripts, replace the two names (Unity offers to update `LedGiStage` by itself).
- **Baked shadows of static objects.** **Panels > Bake Static** bakes the shadows of the objects marked Static (Contribute GI) into a panel's weights: they cost nothing per frame, keep the light from passing through walls, and work for curved panels and panels without a shadow map. The shadow map of such a panel draws only the other objects. With **Panels Follow Renderers** on, the panel keeps its baked light while the others follow. From a script: `LedGiArea.Panel.bakeStatic`, then `LedGiBaker.Rebake`.
- **Panel groups.** **Led Gi Panel Group** lets many LEDs, each with its own renderer and material, light the scene as one panel of the area. The tiles are shared out by size, the images are read from the materials (or drawn by a `LedGiImage` pass, see `LedGiImagePass.hlsl`), and each group either stays and has baked shadows, or moves as one rigid object.
- **Several areas at once.** Up to 8 active areas light the scene together, each inside its own volume, with a fade where two volumes overlap (**Several Areas > Fade**). The area with the highest **Priority** is the main one: its Receiver Mode and Screen-Space Mask settings count for all. Shadows and fog work in all of them (each area has its own fog density, and the fog fades over with the light), and the shadow maps of the others are drawn only while a camera sees their volume. `LedGiSampleLight`, `LedGiShade` and the sub graphs include all of them, so shaders need no change. From a script: `LedGiArea.priority`, `fadeMin`, `fadeMax`, `alwaysEndAtVolume`, `MainArea`, `LitAreas`. A scene with one active area gives the same picture as before.
- **LED bars** belong to one area (a parent, or the one with the same volume), and several bars components show their own colors.
- **Weight Columns** is lowered automatically when the weights would be wider than a texture can be.
- **Weight baking** casts no rays when no occlusion is baked, so it is faster. The weights are the same as before.
- **Shadows > Auto Render off** no longer halves the light while no script has drawn a shadow mask.
- **Surface Cache GI.** From Unity 6.7 (URP 17.7), `LedGi/Surface` adds the indirect light of Surface Cache GI to the LED light, and has a Meta pass so that Surface Cache GI takes its materials into account. In older Unity versions the shader gives the same picture as before.

## [0.2.0] - 2026-12-10

- **Panel images.** Each panel has an **Image**: a texture, or a render texture that something else draws into (a Video Player, a camera). A panel without one reads the main texture of its renderer's shared material, and shows the test pattern if there is none. From a script: `LedGiStage.SetPanelImage`.
- **Material images and UVs.** `LedGi/Led` has an **Image** texture slot that works without a stage. The main texture's tiling and offset apply to both stage and material images, with Repeat, Clamp, Mirror and Mirror Once wrapping per axis. `LedGiStage.GetPanelSourceImage` returns the selected texture.
- **Panel display.** The stage overrides the material's main texture only when needed, and clears its property blocks when disabled or when a renderer leaves the stage. `_LedGiVideo` is still set for older shaders, with `_LedGiVideoST` for tiling and offset.
- **Shader Graph.** Two sub graphs, **LED Panel GI Lit** and **LED Panel GI Light** (Create Node > LED Panel GI), and the functions behind them in `Shaders/LedGiShaderGraph.hlsl`.
- **Rendering paths.** The forward passes of `LedGi/Surface`, `LedGi/Led` and `LedGi/Bar` are now tagged `UniversalForwardOnly`. With `UniversalForward` the deferred renderers did not draw them at all. Forward, Forward+, Deferred and Deferred+ give the same picture.
- **Sample.** **Basic Stage** in the Samples tab of the package: a small scene that needs no bake, with a stage image, the test pattern and a material image tiled 2 x 1.

## [0.1.0] - 2026-12-09

First version as a package.

- The components, shaders and editor code moved from `Assets/_LedGi` into this package (`Runtime`, `Shaders`, `Editor`). The demo scenes stay in the repository's Unity project.
- Weight baking is now `LedGiBaker` (it was part of `LedGiBuilder`, which is left with the generation of the demo scenes). New weights are created next to the scene.
- A new `LedGiStage` gets the package's compute shader, a volume around its object and **Panels Follow Renderers**, so that it lights the scene as soon as a panel is added. A new `LedGiBars` gets the compute shader.
- Inspector: a warning with a button when the compute shader is missing, a hint while there are no panels, and **Panels Follow Renderers** at the top of Setup.
