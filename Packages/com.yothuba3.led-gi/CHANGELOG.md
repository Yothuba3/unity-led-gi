# Changelog

## [0.1.0] - 2026-12-09

First version as a package.

- The components, shaders and editor code moved from `Assets/_LedGi` into this package (`Runtime`, `Shaders`, `Editor`). The demo scenes stay in the repository's Unity project.
- Weight baking is now `LedGiBaker` (it was part of `LedGiBuilder`, which is left with the generation of the demo scenes). New weights are created next to the scene.
- A new `LedGiStage` gets the package's compute shader, a volume around its object and **Panels Follow Renderers**, so that it lights the scene as soon as a panel is added. A new `LedGiBars` gets the compute shader.
- Inspector: a warning with a button when the compute shader is missing, a hint while there are no panels, and **Panels Follow Renderers** at the top of Setup.
