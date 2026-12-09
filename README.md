# LED Panel GI

A lightweight approximation of the light that LED panels (surfaces that show video) cast on their surroundings, for Unity URP.

https://github.com/user-attachments/assets/cb2c8290-630c-4aaf-9001-383b3bb56b7e

https://github.com/user-attachments/assets/8f3e53f4-d8b6-4dc5-a49c-b5209fcb17f6

- The video is reduced to the average color of a grid of tiles.
- Baked weights x tile colors update an L1 spherical harmonics volume every frame.
- Optional per-panel shadow maps add occlusion (soft shadows with a contact-hardening penumbra).
- Optional screen-space shadow mask computes those shadows once per screen pixel at reduced resolution.
- Optional fog reads the same volume and shadow maps (light shafts).
- A panel is any mesh the image is mapped on: a quad, a flat cut-out shape or a curved surface.
- Optionally the panels follow their renderers, so they can move, turn and scale while the scene runs.

Receivers read the volume instead of the image, so the cost on the receiving side does not depend on the video resolution or on the number of tiles.

## Requirements

- Unity 6000.3.27f2
- Universal Render Pipeline 17.3.0 (Forward+, linear color space)

## Scenes

| Scene | Contents |
|---|---|
| `Assets/_LedGi/Demo/Scenes/LedGi.unity` | Minimal setup: one panel, one volume |
| `Assets/_LedGi/Demo/Scenes/LedGiSet.unity` | Three panels and a stage set, with shadows and fog. Enter play mode to move the set and some props |
| `Assets/_LedGi/Demo/Scenes/LedGiArena.unity` | Arena-sized box (70 x 22 x 100 m) with a stage, stands and an audience of about 5,000 |
| `Assets/_LedGi/Demo/Scenes/LedGiShow.unity` | The arena as a show: 15 panels that follow their renderers, among them a ring, a hexagon, a bent wall and a twisted ribbon. Enter play mode to move six of the panels |

The scenes run in the editor as they are; play mode is only needed for the motion in the set and show scenes.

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

For every voxel of a volume around the stage and every tile, the bake stores the vector form factor **F** from that tile to that voxel: `xyz` is the direction-weighted amount of light and `w` is its length `|F|`. This never depends on the image, so it is done once in the editor.

The weights texture is `tiles x voxels` texels of half-float RGBA (8 bytes per texel). That is the main memory cost: 432 tiles x 14,400 voxels is about 47 MB of texture data in the set scene.

A tile gives its light from a few points (2 x 2), each with a position, the way it faces and the area it stands for. These points are read from the panel's mesh through its UVs (UV 0 to 1 is the image), so the panel does not have to be a rectangle: where the mesh does not cover a tile the area is zero, and on a curved mesh every point faces its own way. See [Panel shapes](#panel-shapes).

With **Setup > Panels Follow Renderers** the same weights are worked out by a compute shader instead, into a texture of the same layout, and only for the panels that moved. See [Moving panels](#moving-panels).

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

Baked occlusion would freeze the set, so the stage scenes bake no occlusion at all. Instead, each panel keeps its own volume and its own shadow map, rendered from the center of the panel with a wide field of view (150 degrees by default). The receiver multiplies each panel's light by that panel's visibility.

Shadows are a per-panel choice (**Panels > Shadows**), and so is the resolution of each shadow map (**Panels > Map Size**): drawing the maps is the main cost of a panel that casts shadows, so a small panel can use a smaller one. A panel that casts shadows costs one volume and one shadow map. Every panel that does not needs no shadow map and shares its volumes with all the other such panels, so it adds nothing per frame beyond its tiles. There are two shared volumes, so that the light is still cut off behind each of those panels: one holds every panel on both sides and is read in front of all of them; the other leaves each panel out of the voxels behind it and is read behind any of them, at a position moved up to one cell away from the panel's plane so that the read never mixes voxels from both sides. The cut is exactly at the panel, and the light of the other panels is kept behind it. A stage holds up to 16 panels.

The voxels can be spread in two ways (**Setup > Volume > Voxel Layout**; re-bake after switching). **Uniform** gives every voxel the same size. **Denser Near Panels** treats *Resolution* as the base grid: far from the panels the voxels keep that size, and near the panels (along the direction each panel faces) they get smaller by *Density Near Panels*, which adds voxels (the status box shows the actual count). The light next to the panels gets more exact for the memory spent, and next to a panel without shadows the read position is moved by one of these small voxels instead of a large one. *Density Near Panels*, *Range* and a *Detail* value per panel set where the voxels go. LED bars that are added to the stage and cover the same box with the same resolution are baked for the same voxel positions (re-bake the bars too after switching), so their volume still merges with the stage's.

A panel is a large area light, but the shadow map only sees the scene from one point. The soft shadow is therefore an approximation: the shadow is filtered with a blocker search followed by a variable-width filter (PCSS style), which makes it sharp where the occluder touches the receiver and wider with distance. **Light Size** sets how wide the penumbra gets.

| Per-panel volumes, no shadows | Per-panel volumes + shadow maps |
|---|---|
| ![No shadows](Docs/images/shadow_off.jpg) | ![Shadow maps](Docs/images/shadow_on.jpg) |

*Only the centre panel is lit, in white, behind a slatted screen.*

Voxels do not stop at a panel, so the trilinear interpolation would leak a panel's light about one voxel behind it. The receiver therefore cuts each panel's light behind its plane. The bake also gives the voxels just behind a panel the mirrored weights of the front side, so that the interpolation stays correct right up to the panel.

### 6. Optional: shadows once per screen pixel

In step 5 every shaded pixel filters the shadow of every panel in the material. The screen-space shadow mask moves this out of the materials: before each camera renders, the scene depth is drawn once more, and the visibility of up to three panels is computed at reduced resolution into the `rgb` of one texture (with the distance in `a`) and blurred with a depth-aware filter. Materials then read that one texture instead of the shadow maps.

| Shadow maps filtered per pixel | Screen-space shadow mask (half resolution) |
|---|---|
| ![Shadow maps](Docs/images/mode_shadow_maps.jpg) | ![Screen-space mask](Docs/images/mode_screen_mask.jpg) |

### 7. Fog uses the same data

The fog marches the view ray through the volume. At each step it reads the constant SH term of each panel's volume (the mean radiance, since the scattering is isotropic) and one hard shadow-map lookup per panel, which is what produces the light shafts. It runs at reduced resolution with the same kind of depth-aware blur and upsample, and is added to the camera color by a URP render pass. The fog only adds light; it does not dim what is behind it.

Fog exists inside the volume only, and the march covers just the part of the ray that crosses it, so no steps are spent on the empty space between a distant camera and the volume. Fog needs per-panel volumes.

![Light shafts in the fog](Docs/images/fog_shafts.jpg)

### Inspector

<img src="Docs/images/inspector.png" width="320" alt="Inspector of LedGiStage">

The header shows what the current settings cost: tile count, voxel count, size of the weights and the number of weight reads per update.

## Using it

Select the `LedGiStage` object. The inspector has a tooltip on every field.

- **Panels**: one row per panel: its renderer, the shape read from its mesh, whether it casts shadows, the size of its shadow map and its brightness. Panels are added and removed here.
- **Pattern**: the image shown on the panels.
- **Lighting > Receiver Mode**: how surfaces evaluate the LED light (per-panel volumes with the screen-space shadow mask, or one merged volume with the screen-space shadow ratio). The fog is not affected by this setting.
- **Shadows**: the shadow maps and the screen-space mask.
- **Fog**: turn on **Enabled** and it is added to every camera. The fog exists inside the irradiance volume only.
- **Setup (baked layout)**: volume bounds and resolution, tile counts, panels.
- **Gizmos**: volume bounds, voxels, tiles and shadow frustums in the Scene view.

### Panel shapes

Assign the renderer that shows the image; the stage reads the shape from its mesh. The **Shape** column shows what it found:

| Shape | Mesh | Notes |
|---|---|---|
| Rectangle | A quad | |
| Flat Mesh | Any flat mesh, such as a hexagon or a cut-out | Only the part the mesh covers gives light |
| Curved | Any mesh that is not flat: a bent wall, a ring, a dome, a twisted ribbon | Lights from its surface. Casts no shadows, and shares its volumes with the other panels without shadows |

The image is where the UVs run from 0 to 1, and the light leaves the front faces of the mesh. The panel shader draws the back faces in a plain dark colour (**Back Color** on the material).

The mesh is read in the editor and the result is stored with the stage, so a build needs no readable mesh. Call `LedGiStage.FitPanelsToMeshes()` after changing a panel's mesh from a script.

### Moving panels

By default the weights are baked for a fixed panel layout. After moving, rotating or scaling a panel renderer, the inspector shows a warning with a **Sync Panels And Re-bake** button. **Setup > Re-bake Weights** bakes again for the stored layout (needed after changing the volume or the tile counts).

With **Setup > Panels Follow Renderers** each panel is wherever its renderer is: move, rotate or scale the renderer, in the editor or from a script or an animation, and the light, the shadows and the fog follow. The weights are worked out on the GPU for the panels that moved in that frame; a panel that stands still costs nothing extra. The baked weights are not used in this mode, so panels can be added without baking. The panels move rigidly: a mesh that changes its shape (a skinned mesh) is not followed.

Occlusion is not baked for the stage scenes; shadows come from the shadow maps at runtime, so the set can move freely.

## Main files

| File | Role |
|---|---|
| `LedGiStage.cs` | Tile averages, volume update, shadow maps, screen-space mask and fog (several panels) |
| `LedGiPanelSamples.cs` | The points a panel gives light from, read from its mesh |
| `Legacy/LedGiVolume.cs` | Volume update for the minimal single-panel scene |
| `LedGi.compute` | Test pattern, tile averages and volume update |
| `LedGiLighting.hlsl` | Shader functions for receivers |
| `LedGiSurface.shader` | Receiver shader |
| `LedGiFog.shader`, `LedGiFogPass.cs` | Fog march, shadow mask and the pass that adds the fog to the camera |
| `Demo/Scripts/LedGiSetMotion.cs` | Play-mode motion for the set scene |
| `Demo/Scripts/LedGiKineticPanels.cs` | Play-mode motion of the panels in the show scene |
| `Editor/LedGiInspectors.cs` | Inspectors |
| `Editor/LedGi*Builder.cs`, `Demo/Editor/LedGi*Builder.cs` | Weight baking and scene generation |

## Rebuilding the scenes

The scenes are generated by editor scripts. `Tools > LedGi > Build Scene And Bake` rebuilds the minimal scene. The others are started from an editor script:

```csharp
LedGiBuilder.Schedule("build_set", outDir);    // rebuild the set scene and bake its weights
LedGiBuilder.Schedule("build_arena", outDir);  // rebuild the arena scene and bake its weights
```

The result is written to `outDir/job_NAME.txt`.

## Notes and limits

- Only the light that arrives straight from the panels is computed. Light bounced off the set or the floor is not.
- The weights are large. The texture data is voxels x tiles x 8 bytes (about 47 MB for the set scene, 37 MB for the arena); the asset files are about twice that on disk.
- Up to 4 panels are supported with shadow maps, and up to 3 with the screen-space shadow mask.
- The shadow mask and the fog draw their own depth from the `MeshRenderer`s in the scene (and `SkinnedMeshRenderer`s when enabled). Anything rendered another way is not included, and objects flagged `HideFlags.DontSave` are skipped.
- The arena scene uses 2 m voxels, so the light varies smoothly; fine detail comes from the shadows.
- A curved panel casts no shadows, and there is no plane to cut its light at: about one voxel of light leaks behind its surface.
- The outline and the bend of a panel are only as fine as its tiles. Where triangles overlap in UV space only the first one counts, and every triangle of the mesh with UVs between 0 and 1 is taken as part of the panel.
- With Panels Follow Renderers the weights texture must fit the largest texture size: lower **Setup > Weight Columns** when the inspector says it does not. The baked weights of the show scene are for its first five panels only (all 15 would be about 280 MB on disk), so that scene needs the mode to stay on.

## License

MIT. See [LICENSE](LICENSE).
