# LED Panel GI Sample

A lightweight approximation of the indirect light coming from LED panels (surfaces that show video), for Unity URP.

https://github.com/user-attachments/assets/cb2c8290-630c-4aaf-9001-383b3bb56b7e

https://github.com/user-attachments/assets/8f3e53f4-d8b6-4dc5-a49c-b5209fcb17f6

- The video is reduced to the average color of a grid of tiles.
- Baked weights x tile colors update an L1 spherical harmonics volume every frame.
- Optional per-panel shadow maps add occlusion (soft shadows with a contact-hardening penumbra).
- Optional screen-space shadow mask computes those shadows once per screen pixel at reduced resolution.
- Optional fog reads the same volume and shadow maps (light shafts).

Receivers only read the volume, so the cost on the receiving side does not depend on the video resolution or on the number of tiles.

## Requirements

- Unity 6000.3.27f2
- Universal Render Pipeline 17.3.0 (Forward+, linear color space)

## Scenes

| Scene | Contents |
|---|---|
| `Assets/_LedGiSample/LedGiSample.unity` | Minimal setup: one panel, one volume |
| `Assets/_LedGiSample/LedGiSampleSet.unity` | Three panels and a stage set, with shadows and fog. Enter play mode to move the set and some props |
| `Assets/_LedGiSample/LedGiSampleArena.unity` | Arena-sized box (70 x 22 x 100 m) with a stage, stands and an audience of about 5,000 |

The scenes run in the editor as they are; play mode is only needed for the motion in the set scene.

## How it works

```mermaid
flowchart LR
    V["LED video<br/>1920 x 1080 per panel"] --> T["Tile averages<br/>16 x 9 colors per panel"]
    W[("Baked weights<br/>voxel x tile")] --> U
    T --> U["Volume update<br/>(compute shader)"]
    U --> SH["L1 SH volume<br/>3 x RGBA 3D textures"]
    SH --> S["Surfaces<br/>3 texture reads"]
    SH --> F["Fog<br/>ray march"]
    SM["Per-panel shadow maps"] --> S
    SM --> M["Screen-space mask<br/>(optional)"] --> S
    SM --> F
```

The idea is to split the problem into a part that never changes (where each piece of the panel sends its light) and a part that changes every frame (what color that piece currently shows).

### 1. The video becomes a few hundred colors

Each panel image is reduced to a coarse grid of tiles by exact area averages (repeated 2 x 2 downsampling, then one block average per tile). A 1920 x 1080 image becomes 16 x 9 colors. Indirect light is low-frequency, so the fine detail of the image does not matter for what it does to the room; only the tile averages do.

![Tile grid and tile colors drawn by the gizmos](Docs/images/tiles.jpg)

*Scene view with the tile gizmo: each panel is represented by 16 x 9 average colors.*

### 2. Weights are baked once

For every voxel of a volume around the stage and every tile, the bake stores the vector form factor **F** from that tile to that voxel: `xyz` is the direction-weighted amount of light and `w` is its length `|F|`. This depends only on the geometry of the panels and the volume, never on the image, so it is done once in the editor.

The weights texture is `tiles x voxels` texels of RGBA float. That is the main memory cost: 432 tiles x 14,400 voxels is about 95 MB in the set scene.

### 3. The volume is rebuilt every frame

A compute shader multiplies the weights by the current tile colors and sums them into an L1 spherical harmonics volume (one RGBA 3D texture per color channel: `xyz` is the directional part, `w` is the constant part):

```hlsl
// for each voxel, for each tile k
basis = float4(F.xyz * 0.5, |F| * 0.25);   // L1 projection of a small light
shR  += tileColor.r * basis;               // same for g and b
```

The work per frame is `voxels x tiles` weight reads and does not depend on the screen resolution.

![Voxels colored by the light stored in the volume](Docs/images/voxels.jpg)

*One slice of the volume with a red / blue test pattern: every voxel stores how much light arrives and from which direction.*

### 4. Surfaces read the volume

A receiver reads the three 3D textures once (trilinear) and evaluates them twice: along the normal for diffuse and along the reflection vector for specular. The evaluation uses the non-linear L1 reconstruction (the Geomerics form), which keeps the light directional instead of the washed-out result of a linear evaluation. The specular lobe gets a little narrower on smooth surfaces; mirror-like reflections are left to other techniques.

The cost on the receiving side is the same whatever the image resolution, the number of tiles or the number of panels.

### 5. Shadows come from one shadow map per panel

Baked occlusion would freeze the set, so the stage scenes bake no occlusion at all. Instead, each panel keeps its own volume and its own shadow map, rendered from the center of the panel with a wide field of view. The receiver multiplies each panel's light by that panel's visibility.

A panel is a large area light, so the shadow is filtered with a blocker search followed by a variable-width filter (PCSS style): sharp where the occluder touches the receiver and wider with distance. **Light Size** sets how wide the penumbra gets.

| Per-panel volumes, no shadows | Per-panel volumes + shadow maps |
|---|---|
| ![No shadows](Docs/images/shadow_off.jpg) | ![Shadow maps](Docs/images/shadow_on.jpg) |

*Only the centre panel is lit, in white, behind a slatted screen.*

Behind a panel, that panel's light is cut by its plane, and the bake mirrors the weights of the voxels just behind it. Without this the trilinear interpolation leaks light one voxel behind the panel.

### 6. Optional: shadows once per screen pixel

Filtering the shadow of every panel in every material is the expensive part of step 5. The screen-space shadow mask moves it out of the materials: before each camera renders, the visibility of up to three panels is computed at reduced resolution into the `rgb` of one texture (with the distance in `a`), blurred with a depth-aware filter, and upsampled with a depth-aware filter when it is read. Materials then do a single lookup.

| Shadow maps filtered per pixel | Screen-space shadow mask (half resolution) |
|---|---|
| ![Shadow maps](Docs/images/mode_shadow_maps.jpg) | ![Screen-space mask](Docs/images/mode_screen_mask.jpg) |

### 7. Fog uses the same data

The fog marches the view ray through the volume. At each step it reads the constant SH term of each panel's volume (the mean radiance, since the scattering is isotropic) and one hard shadow-map lookup per panel, which is what produces the light shafts. It runs at reduced resolution with the same depth-aware blur and upsample, and is added to the camera color by a URP render pass.

Fog exists inside the volume only, and the march covers just the part of the ray that crosses it, so the result does not depend on how far away the camera is.

![Light shafts in the fog](Docs/images/fog_shafts.jpg)

### Inspector

<img src="Docs/images/inspector.png" width="320" alt="Inspector of LedGiSampleStage">

The header shows what the current settings cost: tile count, voxel count, size of the weights and the number of weight reads per update.

## Using it

Select the `LedGiSampleStage` object. The inspector has a tooltip on every field.

- **Test Pattern**: the image shown on the panels.
- **Lighting > Receiver Mode**: how surfaces evaluate the LED light (merged volume, per-panel volumes with shadow maps, without shadows, or with the screen-space shadow mask). The fog is not affected by this setting.
- **Shadows**: per-panel volumes and shadow maps, and the screen-space mask.
- **Fog**: turn on **Enabled** and it is added to every camera. The fog exists inside the irradiance volume only.
- **Setup (baked layout)**: volume bounds and resolution, tile counts, panels.
- **Gizmos**: volume bounds, voxels, tiles and shadow frustums in the Scene view.

### Moving a panel

The weights are baked for a fixed panel layout. After moving, rotating or scaling a panel renderer, the inspector shows a warning with a **Sync Panels And Re-bake** button. **Setup > Re-bake Weights** bakes again for the stored layout (needed after changing the volume or the tile counts).

Occlusion is not baked for the stage scenes; shadows come from the shadow maps at runtime, so the set can move freely.

## Main files

| File | Role |
|---|---|
| `LedGiSampleStage.cs` | Tile averages, volume update, shadow maps, screen-space mask and fog (several panels) |
| `LedGiSampleVolume.cs` | Volume update for the minimal single-panel scene |
| `LedGiSample.compute` | Test pattern, tile averages and volume update |
| `LedGiSampleLighting.hlsl` | Shader functions for receivers |
| `LedGiSampleSurface.shader` | Sample receiver shader |
| `LedGiSampleFog.shader`, `LedGiSampleFogPass.cs` | Fog march, shadow mask and the pass that adds the fog to the camera |
| `LedGiSampleSetMotion.cs` | Play-mode motion for the set scene |
| `Editor/LedGiSampleInspectors.cs` | Inspectors |
| `Editor/LedGiSample*Builder.cs` | Scene generation and weight baking |

## Rebuilding the scenes

The scenes are generated by editor scripts. `Tools > LedGiSample > Build Scene And Bake` rebuilds the minimal scene. The others are started from an editor script:

```csharp
LedGiSampleBuilder.Schedule("build_set", outDir);    // rebuild the set scene and bake its weights
LedGiSampleBuilder.Schedule("build_arena", outDir);  // rebuild the arena scene and bake its weights
```

The result is written to `outDir/job_NAME.txt`.

## Notes and limits

- The weights assets are large (about 95 MB for the set scene, 75 MB for the arena). Their size is voxels x tiles x 16 bytes.
- Up to 4 panels are supported for shadows.
- The shadow mask and the fog draw their own depth from the `MeshRenderer`s in the scene (and `SkinnedMeshRenderer`s when enabled). Anything rendered another way is not included, and objects flagged `HideFlags.DontSave` are skipped.
- The arena scene uses 2 m voxels, so the light varies smoothly; fine detail comes from the shadows.

## License

MIT. See [LICENSE](LICENSE).
