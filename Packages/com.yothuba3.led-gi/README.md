# LED Panel GI

A lightweight approximation of the light that LED panels (surfaces that show video) cast on their surroundings, for Unity URP.

- Unity 6000.3, Universal Render Pipeline 17.3 (Forward+, linear color space)
- Documentation, demo scenes and an explanation of the method: https://github.com/Yothuba3/unity-led-gi

## Quick start

1. Add the **Led Gi Stage** component to an empty GameObject. A new stage has a volume of 12 x 6 x 8 m around the object and needs no bake.
2. Give the renderer that shows the LED image (a Quad, or any mesh with UVs from 0 to 1) a material with the **LedGi/Led** shader, then press **Add Panel** on the stage and assign the renderer.
3. Set **Setup > Volume** so that the box holds the panels and everything they should light.
4. Give the objects to be lit a material with the **LedGi/Surface** shader, or call `LedGiShade` (`Shaders/LedGiLighting.hlsl`) from a shader of your own; `LedGiSampleLight` in the same file gives the light alone, for a BRDF of your own.

The image on the panels is one of the built-in test patterns (**Pattern**).

For a player build, add `Hidden/LedGi/Depth` and `Hidden/LedGi/Fog` to **Project Settings > Graphics > Always Included Shaders**.

## Contents

| Folder | Contents |
|---|---|
| `Runtime/` | `LedGiStage` (panels, volume, shadows, fog), `LedGiBars` (LED bars) and what they use |
| `Shaders/` | The compute shader, the receiver functions (`LedGiLighting.hlsl`), the sample surface shader and the shaders of the panels and bars |
| `Editor/` | Inspectors and weight baking (`LedGiBaker`) |

## License

MIT. See [LICENSE.md](LICENSE.md).
