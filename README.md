# LED Panel GI Sample

A lightweight approximation of the light that LED panels (surfaces that show video) cast on their surroundings, for Unity URP.

https://github.com/user-attachments/assets/cb2c8290-630c-4aaf-9001-383b3bb56b7e

https://github.com/user-attachments/assets/8f3e53f4-d8b6-4dc5-a49c-b5209fcb17f6

- The video is reduced to the average color of a grid of tiles.
- Baked weights x tile colors update an L1 spherical harmonics volume every frame.
- Optional per-panel shadow maps add occlusion (soft shadows with a contact-hardening penumbra).
- Optional screen-space shadow mask computes those shadows once per screen pixel at reduced resolution.
- Optional fog reads the same volume and shadow maps (light shafts).

Receivers read the volume instead of the image, so the cost on the receiving side does not depend on the video resolution or on the number of tiles.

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
    V["LED video<br/>1920 x 1080 per panel"] --> T["Tile averages<br/>e.g. 16 x 9 colors per panel"]
    W[("Baked weights<br/>voxel x tile")] --> U
    T --> U["Volume update<br/>(compute shader)"]
    U --> SH["L1 SH volume<br/>3 x RGBA 3D textures"]
    SH --> S["Surfaces"]
    SH --> F["Fog<br/>ray march"]
    SM["Per-panel shadow maps"] --> S
    SM --> M["Screen-space mask<br/>(optional)"] --> S
    SM --> F
```

The idea is to split the problem into a part that never changes (where each piece of the panel sends its light) and a part that changes every frame (what color that piece currently shows).

### 1. The video becomes a few hundred colors

Each panel image is reduced to a coarse grid of tiles by area averages (three 2 x 2 downsampling steps, then one block average per tile). In the set scene a 1920 x 1080 image becomes 16 x 9 colors. A diffuse or rough surface gathers light from a large part of the panel at once, so the fine detail of the image averages out on it; the tile averages carry almost everything that matters for this kind of lighting.

![Tile grid and tile colors drawn by the gizmos](Docs/images/tiles.jpg)

*Scene view with the tile gizmo: each panel is represented by 16 x 9 average colors.*

### 2. Weights are baked once

For every voxel of a volume around the stage and every tile, the bake stores the vector form factor **F** from that tile to that voxel: `xyz` is the direction-weighted amount of light and `w` is its length `|F|`. This never depends on the image, so it is done once in the editor. In the stage scenes it depends only on the placement of the panels and the volume; the minimal scene also bakes the occlusion by the scene geometry into the weights.

The weights texture is `tiles x voxels` texels of half-float RGBA (8 bytes per texel). That is the main memory cost: 432 tiles x 14,400 voxels is about 47 MB of texture data in the set scene.

### 3. The volume is rebuilt every frame

A compute shader multiplies the weights by the current tile colors and sums them into an L1 spherical harmonics volume (one RGBA 3D texture per color channel: `xyz` is the directional part, `w` is the constant part). With per-panel volumes, one such volume per panel is packed side by side in the same textures:

```hlsl
// for each voxel, for each tile k
basis = float4(F.xyz * 0.5, |F| * 0.25);   // L1 projection of a small light
shR  += tileColor.r * basis;               // same for g and b
```

The work per frame is `voxels x tiles` weight reads and does not depend on the screen resolution.

![Voxels colored by the light stored in the volume](Docs/images/voxels.jpg)

*One slice of the volume with a red / blue test pattern: every voxel stores how much light arrives and from which direction.*

### 4. Surfaces read the volume

A receiver reads the three 3D textures (trilinear) and evaluates them twice: along the normal for diffuse and along the reflection vector for specular. The evaluation uses the non-linear L1 reconstruction (the Geomerics form), which never goes negative and follows a directional light more closely than the linear evaluation. The specular term is a broad lobe that only gets a little narrower on smooth surfaces; it is not a reflection of the image, and mirror-like reflections are left to other techniques.

With the merged volume this is three texture reads whatever the image resolution, the number of tiles or the number of panels. With per-panel volumes (steps 5 and 6) it is three reads per panel.

### 5. Shadows come from one shadow map per panel

Baked occlusion would freeze the set, so the stage scenes bake no occlusion at all. Instead, each panel keeps its own volume and its own shadow map, rendered from the center of the panel with a wide field of view (150 degrees by default). The receiver multiplies each panel's light by that panel's visibility. Points outside that field of view, close to the plane of the panel, are not shadowed.

A panel is a large area light, but the shadow map only sees the scene from one point. The soft shadow is therefore an approximation: the shadow is filtered with a blocker search followed by a variable-width filter (PCSS style), which makes it sharp where the occluder touches the receiver and wider with distance. **Light Size** sets how wide the penumbra gets; it is a manual setting, not derived from the size of the panel.

| Per-panel volumes, no shadows | Per-panel volumes + shadow maps |
|---|---|
| ![No shadows](Docs/images/shadow_off.jpg) | ![Shadow maps](Docs/images/shadow_on.jpg) |

*Only the centre panel is lit, in white, behind a slatted screen.*

Voxels do not stop at a panel, so the trilinear interpolation would leak a panel's light about one voxel behind it. The receiver therefore cuts each panel's light behind its plane. The bake also gives the voxels just behind a panel the mirrored weights of the front side, so that the interpolation stays correct right up to the panel.

### 6. Optional: shadows once per screen pixel

In step 5 every shaded pixel filters the shadow of every panel in the material (12 + 16 shadow-map samples per panel with the default settings). The screen-space shadow mask moves this out of the materials: before each camera renders, the scene depth is drawn once more, and the visibility of up to three panels is computed at reduced resolution into the `rgb` of one texture (with the distance in `a`) and blurred with a depth-aware filter. Materials then read that one texture (four point samples, weighted by depth) instead of the shadow maps.

| Shadow maps filtered per pixel | Screen-space shadow mask (half resolution) |
|---|---|
| ![Shadow maps](Docs/images/mode_shadow_maps.jpg) | ![Screen-space mask](Docs/images/mode_screen_mask.jpg) |

### 7. Fog uses the same data

The fog marches the view ray through the volume. At each step it reads the constant SH term of each panel's volume (the mean radiance, since the scattering is isotropic) and one hard shadow-map lookup per panel, which is what produces the light shafts. It runs at reduced resolution with the same kind of depth-aware blur and upsample, and is added to the camera color by a URP render pass. The fog only adds light; it does not dim what is behind it.

Fog exists inside the volume only, and the march covers just the part of the ray that crosses it, so no steps are spent on the empty space between a distant camera and the volume. Fog needs per-panel volumes.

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

- Only the light that arrives straight from the panels is computed. Light bounced off the set or the floor is not.
- The weights are large. The texture data is voxels x tiles x 8 bytes (about 47 MB for the set scene, 37 MB for the arena). The asset files are about twice that on disk (95 MB and 74 MB) because Unity stores them as text, and the textures are marked readable, so a CPU copy is kept as well.
- The tile averages are exact when the tile counts divide 240 x 135 (the image after the three downsampling steps), as 16 x 9 does. The arena uses 12 x 7, which does not divide evenly along V: its tile rows are slightly misaligned and the last row is darker than it should be.
- Up to 4 panels are supported with shadow maps, and up to 3 with the screen-space shadow mask.
- The shadow mask and the fog draw their own depth from the `MeshRenderer`s in the scene (and `SkinnedMeshRenderer`s when enabled). Anything rendered another way is not included, and objects flagged `HideFlags.DontSave` are skipped.
- The arena scene uses 2 m voxels, so the light varies smoothly; fine detail comes from the shadows.

## License

MIT. See [LICENSE](LICENSE).
