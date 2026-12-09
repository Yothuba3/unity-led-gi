# Changelog

## [0.2.0] - 2026-12-10

- **Panel images.** Each panel has an **Image**: a texture, or a render texture that something else draws into (a Video Player, a camera). A panel without one shows the test pattern as before. From a script: `LedGiStage.SetPanelImage`.
- **Shader Graph.** Two sub graphs, **LED Panel GI Lit** and **LED Panel GI Light** (Create Node > LED Panel GI), and the functions behind them in `Shaders/LedGiShaderGraph.hlsl`.
- **Rendering paths.** The forward passes of `LedGi/Surface`, `LedGi/Led` and `LedGi/Bar` are now tagged `UniversalForwardOnly`. With `UniversalForward` the deferred renderers did not draw them at all. Forward, Forward+, Deferred and Deferred+ give the same picture.
- **Sample.** **Basic Stage** in the Samples tab of the package: a small scene that needs no bake.

## [0.1.0] - 2026-12-09

First version as a package.

- The components, shaders and editor code moved from `Assets/_LedGi` into this package (`Runtime`, `Shaders`, `Editor`). The demo scenes stay in the repository's Unity project.
- Weight baking is now `LedGiBaker` (it was part of `LedGiBuilder`, which is left with the generation of the demo scenes). New weights are created next to the scene.
- A new `LedGiStage` gets the package's compute shader, a volume around its object and **Panels Follow Renderers**, so that it lights the scene as soon as a panel is added. A new `LedGiBars` gets the compute shader.
- Inspector: a warning with a button when the compute shader is missing, a hint while there are no panels, and **Panels Follow Renderers** at the top of Setup.
