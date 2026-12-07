# LED Panel GI Sample

A lightweight approximation of the light that LED panels (surfaces that show video) cast on their surroundings, for Unity URP.

https://github.com/user-attachments/assets/cb2c8290-630c-4aaf-9001-383b3bb56b7e

https://github.com/user-attachments/assets/8f3e53f4-d8b6-4dc5-a49c-b5209fcb17f6

- The video is reduced to the average color of a grid of tiles.
- Baked weights x tile colors update an L1 spherical harmonics volume every frame.
- Per-panel shadow maps add occlusion (soft shadows with a contact-hardening penumbra).
- The shadows are computed once per screen pixel at reduced resolution, either as one visibility per panel or as a single shadow ratio for all panels.
- Optional fog reads the same volume and shadow maps (light shafts).
- LED bars (rows of small light segments) can be added to the same lighting.
- The sample surface shader also receives the regular URP lights, so the LED light can be mixed with point and spot lights.

Receivers read the volume instead of the image, so the cost on the receiving side does not depend on the video resolution or on the number of tiles.

## Requirements

- Unity 6000.3.27f2
- Universal Render Pipeline 17.3.0 (Forward+, linear color space)

## Scenes

| Scene | Contents |
|---|---|
| `Assets/_LedGiSample/Scenes/LedGiSample.unity` | Minimal setup: one panel in a small room |
| `Assets/_LedGiSample/Scenes/LedGiSampleSet.unity` | Three panels and a stage set, with shadows and fog. Enter play mode to move the set and some props |
| `Assets/_LedGiSample/Scenes/LedGiSampleArena.unity` | Arena-sized box (70 x 22 x 100 m) with a stage, stands, an audience of about 5,000 and LED bars on the ceiling and along the stands. In play mode some objects and a point light fly around |
| `Assets/_LedGiSample/Scenes/LedGiSampleBars.unity` | A corridor lit by LED bars only |

The scenes run in the editor as they are; play mode is only needed for the motion.

The weights of the LED bars are larger than 100 MB and are not in the repository. In the arena and corridor scenes, select the `LedGiSampleBars` object and press **Re-bake Weights** once to light the bars.

## How it works

```mermaid
flowchart LR
    V["LED video<br/>1920 x 1080 per panel"] --> T["Tile averages<br/>e.g. 16 x 9 colors per panel"]
    W[("Baked weights<br/>voxel x tile")] --> U
    T --> U["Volume update<br/>(compute shader)"]
    U --> SH["L1 SH volume<br/>3 x RGBA 3D textures"]
    SH --> S["Surfaces"]
    SH --> F["Fog<br/>ray march"]
    SM["Per-panel shadow maps"] --> M["Screen-space shadows<br/>(mask or ratio, reduced resolution)"] --> S
    SM --> F
```

The idea is to split the problem into a part that never changes (where each piece of the panel sends its light) and a part that changes every frame (what color that piece currently shows).

### 1. The video becomes a few hundred colors

Each panel image is reduced to a coarse grid of tiles by area averages (three 2 x 2 downsampling steps, then one block average per tile). In the set scene a 1920 x 1080 image becomes 16 x 9 colors. A diffuse or rough surface gathers light from a large part of the panel at once, so the fine detail of the image averages out on it; the tile averages carry almost everything that matters for this kind of lighting.

![Tile grid and tile colors drawn by the gizmos](Docs/images/tiles.jpg)

*Scene view with the tile gizmo: each panel is represented by 16 x 9 average colors.*

### 2. Weights are baked once

For every voxel of a volume around the stage and every tile, the bake stores the vector form factor **F** from that tile to that voxel: `xyz` is the direction-weighted amount of light and `w` is its length `|F|`. This never depends on the image, so it is done once in the editor.

The weights texture is `tiles x voxels` texels of half-float RGBA (8 bytes per texel). That is the main memory cost: 432 tiles x 14,400 voxels is about 47 MB of texture data in the set scene.

### 3. The volume is rebuilt every frame

A compute shader multiplies the weights by the current tile colors and sums them into an L1 spherical harmonics volume (one RGBA 3D texture per color channel: `xyz` is the directional part, `w` is the constant part). One such volume per panel is packed side by side in the same textures:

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

One volume costs three texture reads whatever the image resolution or the number of tiles. How many volumes a receiver reads depends on the receiver mode (step 6): three reads per panel, or three reads in total.

### 5. Shadows come from one shadow map per panel

Baked occlusion would freeze the set, so the stage scenes bake no occlusion at all. Instead, each panel keeps its own volume and its own shadow map, rendered from the center of the panel with a wide field of view (150 degrees by default). Each panel's light is multiplied by that panel's visibility.

A panel is a large area light, but the shadow map only sees the scene from one point. The soft shadow is therefore an approximation: the shadow is filtered with a blocker search followed by a variable-width filter (PCSS style), which makes it sharp where the occluder touches the receiver and wider with distance. **Light Size** sets how wide the penumbra gets.

| Per-panel volumes, no shadows | Per-panel volumes + shadow maps |
|---|---|
| ![No shadows](Docs/images/shadow_off.jpg) | ![Shadow maps](Docs/images/shadow_on.jpg) |

*Only the centre panel is lit, in white, behind a slatted screen.*

Voxels do not stop at a panel, so the trilinear interpolation would leak a panel's light about one voxel behind it. The receiver therefore cuts each panel's light behind its plane. The bake also gives the voxels just behind a panel the mirrored weights of the front side, so that the interpolation stays correct right up to the panel.

### 6. Shadows are computed once per screen pixel

Filtering the shadow of every panel in every material would be expensive, so it is moved out of the materials. Before each camera renders, the scene depth is drawn once more, and the shadows are computed at reduced resolution (half by default) into one screen-sized texture, which is blurred with a depth-aware filter. Materials read that texture instead of the shadow maps. There are two ways to store the result, selected by **Receiver Mode**:

**Per-panel volumes + shadow mask.** The texture holds the visibility of up to three panels in `rgb`. The receiver reads every panel's volume (three reads per panel) and multiplies each one by its visibility. Panels after the third are not shadowed.

**Merged volume + shadow ratio.** After the volume update, one more compute pass adds all the per-panel volumes into a single merged volume. The reduced-resolution pass evaluates every panel at the pixel, with a normal rebuilt from the depth, and stores one color:

```
ratio = sum(visibility_p * light_p) / sum(light_p)
```

The receiver reads the merged volume once (three reads) and multiplies it by the ratio. The cost in the materials no longer grows with the number of panels, and every panel is shadowed (up to 8). The per-panel work still exists, but it runs at reduced resolution.

| Per-panel volumes + shadow mask | Merged volume + shadow ratio |
|---|---|
| ![Shadow mask](Docs/images/mode_mask.jpg) | ![Shadow ratio](Docs/images/mode_ratio.jpg) |

The two modes give almost the same picture. The ratio is exact for the diffuse light at the depth normal; the specular term and surfaces with strong normal detail reuse the same ratio, which is where the small differences come from.

Measured in the editor on an RTX 5070 Ti in the arena scene with fog (whole frame, GPU):

| | Shadow mask | Shadow ratio |
|---|---|---|
| 3 panels, 3840 x 2160 | 9.0 ms | 8.7 ms |
| 3 panels, 1920 x 1080 | 4.7 ms | 4.5 ms |
| 5 panels, 3840 x 2160 | 12.0 ms (3 panels shadowed) | 12.0 ms (5 panels shadowed) |

### 7. Fog uses the same data

The fog marches the view ray through the volume. At each step it reads the constant SH term of each panel's volume (the mean radiance, since the scattering is isotropic) and one hard shadow-map lookup per panel, which is what produces the light shafts. It runs at reduced resolution with the same kind of depth-aware blur and upsample, and is added to the camera color by a URP render pass. The fog only adds light; it does not dim what is behind it.

Fog exists inside the volume only, and the march covers just the part of the ray that crosses it, so no steps are spent on the empty space between a distant camera and the volume. The fog always reads the per-panel volumes, whatever the receiver mode.

![Light shafts in the fog](Docs/images/fog_shafts.jpg)

### 8. LED bars (experimental)

An LED bar is a row of segments, and every segment is treated like one tile: a color, and baked weights from that segment to every voxel. `LedGiSampleBars` updates a volume from the segment colors in the same way as the panels. The bars have no shadows.

With **Add To Stage** on, the bars write to their own volume, which receivers and the fog add to the light of the panels. When that volume has the same bounds and resolution as the stage volume, the shadow ratio mode merges it into the merged volume, so the bars cost no extra reads in the materials. Without **Add To Stage** the component lights the scene by itself (the corridor scene).

![Arena with LED bars](Docs/images/arena_bars.jpg)

### 9. Regular lights

The sample surface shader adds the URP main light and additional lights (point, spot, with their shadows) on top of the LED light, using the URP Lit BRDF. URP ambient light and reflection probes are not read.

### Inspector

<img src="Docs/images/inspector.png" width="320" alt="Inspector of LedGiSampleStage">

The header shows what the current settings cost: tile count, voxel count, size of the weights and the number of weight reads per update.

## Using it

Select the `LedGiSampleStage` object. The inspector has a tooltip on every field.

- **Test Pattern**: the image shown on the panels.
- **Lighting > Receiver Mode**: how surfaces read the LED light and its shadows: per-panel volumes with the shadow mask, or the merged volume with the shadow ratio (step 6). The fog is not affected by this setting.
- **Shadows**: shadow maps and the screen-space pass.
- **Fog**: turn on **Enabled** and it is added to every camera. The fog exists inside the irradiance volume only.
- **Setup (baked layout)**: volume bounds and resolution, tile counts, panels.
- **Gizmos**: volume bounds, voxels, tiles and shadow frustums in the Scene view.

### Moving a panel

The weights are baked for a fixed panel layout. After moving, rotating or scaling a panel renderer, the inspector shows a warning with a **Sync Panels And Re-bake** button. **Setup > Re-bake Weights** bakes again for the stored layout (needed after changing the volume or the tile counts).

Occlusion is not baked for the stage scenes; shadows come from the shadow maps at runtime, so the set can move freely.

## Main files

| File | Role |
|---|---|
| `Scripts/LedGiSampleStage.cs` | Tile averages, volume update, shadow maps, screen-space shadows and fog (one or more panels) |
| `Scripts/LedGiSampleBars.cs` | LED bars |
| `Scripts/LedGiSampleFogPass.cs` | The pass that adds the fog to the camera |
| `Scripts/LedGiSampleSetMotion.cs`, `LedGiSampleFlyers.cs`, `LedGiSampleLightMover.cs` | Play-mode motion for the set and arena scenes |
| `Shaders/LedGiSample.compute` | Test pattern, tile averages, volume update and volume merge |
| `Shaders/LedGiSampleLighting.hlsl` | Shader functions for receivers |
| `Shaders/LedGiSampleSurface.shader` | Sample receiver shader |
| `Shaders/LedGiSampleFog.shader` | Fog march, shadow mask and shadow ratio |
| `Baked/` | Baked weights and generated meshes |
| `Editor/LedGiSampleInspectors.cs`, `LedGiSampleBarsInspector.cs` | Inspectors |
| `Editor/LedGiSample*Builder.cs` | Scene generation and weight baking |
| `Legacy/` | Earlier receiver modes, kept as a memo. Not used |

## Rebuilding the scenes

The scenes are generated by editor scripts. `Tools > LedGiSample > Build Scene And Bake` rebuilds the minimal scene. The others are started from an editor script:

```csharp
LedGiSampleBuilder.Schedule("build_set", outDir);    // rebuild the set scene and bake its weights
LedGiSampleBuilder.Schedule("build_arena", outDir);  // rebuild the arena scene and bake its weights
LedGiSampleBuilder.Schedule("build_bars", outDir);   // rebuild the corridor scene and bake its weights
```

The result is written to `outDir/job_NAME.txt`.

## Notes and limits

- Only the light that arrives straight from the panels is computed. Light bounced off the set or the floor is not.
- The weights are large. The texture data is voxels x tiles x 8 bytes (about 47 MB for the set scene, 37 MB for the arena); the asset files are about twice that on disk.
- Up to 8 panels. The shadow mask mode shadows the first 3 only; the shadow ratio mode shadows all of them. Per-panel brightness is available for the first 4.
- LED bars have no shadows, and their weights grow quickly with the number of segments (over 400 MB on disk for the arena).
- The shadow mask and the fog draw their own depth from the `MeshRenderer`s in the scene (and `SkinnedMeshRenderer`s when enabled). Anything rendered another way is not included, and objects flagged `HideFlags.DontSave` are skipped.
- The arena scene uses 2 m voxels, so the light varies smoothly; fine detail comes from the shadows.

## License

MIT. See [LICENSE](LICENSE).
