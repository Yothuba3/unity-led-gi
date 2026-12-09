# LED Panel GI

A lightweight approximation of the light that LED panels (surfaces that show video) cast on their surroundings, for Unity URP.

https://github.com/user-attachments/assets/cb2c8290-630c-4aaf-9001-383b3bb56b7e

https://github.com/user-attachments/assets/8f3e53f4-d8b6-4dc5-a49c-b5209fcb17f6

- The video is reduced to the average color of a grid of tiles.
- Baked weights x tile colors update an L1 spherical harmonics volume every frame.
- Per-panel shadow maps add occlusion (soft shadows with a contact-hardening penumbra).
- The shadows are computed once per screen pixel at reduced resolution, either as one visibility per panel or as a single shadow ratio for all panels.
- Optional fog reads the same volume and shadow maps (light shafts).
- A panel is any mesh the image is mapped on: a quad, a flat cut-out shape or a curved surface.
- Optionally the panels follow their renderers, so they can move, turn and scale while the scene runs.
- LED bars (rows of small light segments) can be added to the same lighting.
- The point and spot lights of the scene light the fog too, and spot lights draw sharp beams with shadows and gobos.
- The sample surface shader also receives the regular URP lights, so the LED light can be mixed with point and spot lights.

Receivers read the volume instead of the image, so the cost on the receiving side does not depend on the video resolution or on the number of tiles.

## Requirements

- Unity 6000.3.27f2
- Universal Render Pipeline 17.3.0 (Forward+, linear color space)

## Scenes

| Scene | Contents |
|---|---|
| `Assets/_LedGi/Demo/Scenes/LedGi.unity` | Minimal setup: one panel in a small room |
| `Assets/_LedGi/Demo/Scenes/LedGiSet.unity` | Three panels and a stage set, with shadows and fog. Enter play mode to move the set and some props |
| `Assets/_LedGi/Demo/Scenes/LedGiArena.unity` | Arena-sized box (70 x 22 x 100 m) with a stage, stands, an audience of about 5,000 and LED bars on the ceiling and along the stands. In play mode some objects and a point light fly around |
| `Assets/_LedGi/Demo/Scenes/LedGiBars.unity` | A corridor lit by LED bars only |
| `Assets/_LedGi/Demo/Scenes/LedGiShow.unity` | The arena as a show, with LED bars, spot beams and fog: 13 panels that follow their renderers, among them a ring, a hexagon, a bent wall, a twisted ribbon and four rectangles marked **Moving**. To move those four, enable the `LedGiKineticPanels` component on the `KineticPanels` object and enter play mode |

The scenes run in the editor as they are; play mode is only needed for the motion.

The weights of the LED bars in the arena and corridor scenes are larger than 100 MB and are not in the repository. In those scenes, select the `LedGiBars` object and press **Re-bake Weights** once to light the bars.

## How it works

```mermaid
flowchart LR
    V["LED video<br/>1920 x 1080 per panel"] --> T["Tile averages<br/>e.g. 16 x 9 colors per panel"]
    W[("Baked weights<br/>voxel x tile")] --> U
    T --> U["Volume update<br/>(compute shader)"]
    U --> SH["L1 SH volume<br/>3 x RGBA 3D textures"]
    SH --> S["Surfaces"]
    SH --> F["Fog<br/>camera-aligned grid"]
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

A tile gives its light from a few points (2 x 2), each with a position, the way it faces and the area it stands for. These points are read from the panel's mesh through its UVs (UV 0 to 1 is the image), so the panel does not have to be a rectangle: where the mesh does not cover a tile the area is zero, and on a curved mesh every point faces its own way. See [Panel shapes](#panel-shapes).

With **Setup > Panels Follow Renderers** the same weights are worked out by a compute shader instead, into a texture of the same layout, and only for the panels that moved. A panel marked **Moving** has no weights at all: its light is worked out in this step every frame. See [Moving panels](#moving-panels).

### 3. The volume is rebuilt every frame

A compute shader multiplies the weights by the current tile colors and sums them into an L1 spherical harmonics volume (one RGBA 3D texture per color channel: `xyz` is the directional part, `w` is the constant part). Several such volumes are packed side by side in the same textures: one for each panel that casts shadows, and two shared by all the panels that do not (step 5).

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

One volume costs three texture reads whatever the image resolution or the number of tiles (with **Lighting > Smooth Volume** the merged volume and the bar volume are read with a cubic filter instead, which takes eight reads for one). How many volumes a receiver reads depends on the receiver mode (step 6): one per volume, or one in total.

### 5. Shadows come from one shadow map per panel

Baked occlusion would freeze the set, so the stage scenes bake no occlusion at all. Instead, each panel keeps its own volume and its own shadow map, rendered from the center of the panel with a wide field of view (150 degrees by default). Each panel's light is multiplied by that panel's visibility.

Shadows are a per-panel choice (**Panels > Shadows**), and so is the resolution of each shadow map (**Panels > Map Size**): drawing the maps is the main cost of a panel that casts shadows, so a small panel can use a smaller one. A panel that casts shadows costs one volume and one shadow map. Every panel that does not needs no shadow map and shares its volumes with all the other such panels, so it adds nothing per frame beyond its tiles. There are two shared volumes, so that the light is still cut off behind each of those panels: one holds every panel on both sides and is read in front of all of them; the other leaves each panel out of the voxels behind it and is read behind any of them, at a position moved up to one cell away from the panel's plane so that the read never mixes voxels from both sides. The cut is exactly at the panel, and the light of the other panels is kept behind it. A stage holds up to 16 panels.

The voxels can be spread in two ways (**Setup > Volume > Voxel Layout**; re-bake after switching). **Uniform** gives every voxel the same size. **Denser Near Panels** treats *Resolution* as the base grid: far from the panels the voxels keep that size, and near the panels (along the direction each panel faces) they get smaller by *Density Near Panels*, which adds voxels (the status box shows the actual count). The light next to the panels gets more exact for the memory spent, and next to a panel without shadows the read position is moved by one of these small voxels instead of a large one. *Density Near Panels*, *Range* and a *Detail* value per panel set where the voxels go. LED bars that are added to the stage and cover the same box with the same resolution are baked for the same voxel positions (re-bake the bars too after switching), so their volume still merges with the stage's.

A panel is a large area light, but the shadow map only sees the scene from one point. The soft shadow is therefore an approximation: the shadow is filtered with a blocker search followed by a variable-width filter (PCSS style), which makes it sharp where the occluder touches the receiver and wider with distance. **Light Size** sets how wide the penumbra gets.

| Per-panel volumes, no shadows | Per-panel volumes + shadow maps |
|---|---|
| ![No shadows](Docs/images/shadow_off.jpg) | ![Shadow maps](Docs/images/shadow_on.jpg) |

*Only the centre panel is lit, in white, behind a slatted screen.*

Voxels do not stop at a panel, so the trilinear interpolation would leak a panel's light about one voxel behind it. The receiver therefore cuts each panel's light behind its plane. The bake also gives the voxels just behind a panel the mirrored weights of the front side, so that the interpolation stays correct right up to the panel.

A panel is solid, so it also blocks the light of the other panels. The shadow maps do not show that (the panels are not drawn into them), so it is worked out from the panel rectangles: the line from the centre of the lit panel to the receiver is tested against every other flat panel, with an edge as soft as the penumbra of a light of that size.

### 6. Shadows are computed once per screen pixel

Filtering the shadow of every panel in every material would be expensive, so it is moved out of the materials. Before each camera renders, the scene depth is drawn once more, and the shadows are computed at reduced resolution (half by default) into one screen-sized texture, which is blurred with a depth-aware filter. Materials read that texture instead of the shadow maps. There are two ways to store the result, selected by **Receiver Mode**:

**Per-panel volumes + shadow mask.** The texture holds the visibility of up to three panels in `rgb`. The receiver reads every volume (three reads each) and multiplies each one by its visibility. Only the first three panels that cast shadows are shadowed.

**Merged volume + shadow ratio.** After the volume update, one more compute pass adds all the per-panel volumes into a single merged volume. The reduced-resolution pass evaluates every panel at the pixel, with a normal rebuilt from the depth, and stores one color:

```
ratio = sum(visibility_p * light_p) / sum(light_p)
```

The receiver reads the merged volume once (three reads) and multiplies it by the ratio. The cost in the materials no longer grows with the number of panels, and every panel that casts shadows is shadowed. The per-panel work still exists, but it runs at reduced resolution.

| Per-panel volumes + shadow mask | Merged volume + shadow ratio |
|---|---|
| ![Shadow mask](Docs/images/mode_mask.jpg) | ![Shadow ratio](Docs/images/mode_ratio.jpg) |

The two modes give almost the same picture. The ratio is exact for the diffuse light at the depth normal; the specular term and surfaces with strong normal detail reuse the same ratio, which is where the small differences come from.

Measured in the editor on an RTX 5070 Ti in the arena scene with fog (whole frame, GPU; taken with an earlier version, before the fog moved to a grid):

| | Shadow mask | Shadow ratio |
|---|---|---|
| 3 panels, 3840 x 2160 | 9.0 ms | 8.7 ms |
| 3 panels, 1920 x 1080 | 4.7 ms | 4.5 ms |
| 5 panels, 3840 x 2160 | 12.0 ms (3 panels shadowed) | 12.0 ms (5 panels shadowed) |

### 7. Fog uses the same data

The fog is computed on a coarse grid aligned with the camera (froxels: 160 x 90 cells across the view and 96 slices in depth by default) instead of per screen pixel. One compute pass works out the light scattered in every cell: the constant SH term of each volume (the mean radiance, since the scattering is isotropic) times that panel's shadow. A second pass adds the cells up from the camera outwards, and the screen then reads the result once per pixel in a URP render pass. The cost depends on the size of the grid, not on the screen resolution. The fog only adds light; it does not dim what is behind it.

The shadows in the fog are what produces the light shafts. They are read from a small copy of each shadow map that stores the mean distance and the mean squared distance (variance shadow maps) with mip levels, so one filtered read gives a soft shadow whose width follows the penumbra of the panel. With **Fog > Dim Light With Distance** the fog also dims the light on its way from a panel, so each part of the fog is lit mostly by the panels near it.

Fog exists inside the volume only: the grid starts where the view enters the volume, so no cells are spent on the empty space between a distant camera and the volume. The fog always reads the per-panel volumes, whatever the receiver mode.

![Light shafts in the fog](Docs/images/fog_shafts.jpg)

The point and spot lights of the scene light the same fog (**Fog > Point And Spot Lights**, at most 128 lights), without shadows. With **Sharp Spot Beams** each spot light is drawn as a cone instead, and its light is computed per screen pixel, so the beam has a clean edge; the cost depends on how much of the screen the beams cover. The beams can show the shadows of the scene (the lit part of each view ray is counted at reduced resolution from the shadow maps URP draws for the light) and the cookie of the light (gobo), which is read from a table that is built once per cookie image.

### 8. LED bars (experimental)

An LED bar is a row of segments, and every segment is treated like one tile: a color, and baked weights from that segment to every voxel. `LedGiBars` updates a volume from the segment colors in the same way as the panels. The bars have no shadows.

With **Add To Stage** on, the bars write to their own volume, which receivers and the fog add to the light of the panels. When that volume has the same bounds and resolution as the stage volume, the shadow ratio mode merges it into the merged volume, so the bars cost no extra reads in the materials. Without **Add To Stage** the component lights the scene by itself (the corridor scene).

![Arena with LED bars](Docs/images/arena_bars.jpg)

### 9. Regular lights

The sample surface shader adds the URP main light and additional lights (point, spot, with their shadows) on top of the LED light, using the URP Lit BRDF. URP ambient light and reflection probes are not read.

### Inspector

<img src="Docs/images/inspector.png" width="320" alt="Inspector of LedGiStage">

The header shows what the current settings cost: tile count, voxel count, size of the weights and the number of weight reads per update.

## Using it

Select the `LedGiStage` object. The inspector has a tooltip on every field.

- **Panels**: one row per panel: its renderer, the shape read from its mesh, whether it casts shadows, the size of its shadow map, whether its light is worked out without weights (**Moving**) and its brightness. Panels are added and removed here.
- **Pattern**: the image shown on the panels.
- **Lighting > Receiver Mode**: how surfaces read the LED light and its shadows: per-panel volumes with the shadow mask, or the merged volume with the shadow ratio (step 6). The fog is not affected by this setting.
- **Shadows**: the shadow maps and the screen-space pass.
- **Fog**: turn on **Enabled** and it is added to every camera. The fog exists inside the irradiance volume only. The grid size, the regular lights and the spot beams are set here.
- **Setup**: volume bounds and resolution, voxel layout, tile counts, and whether the panels follow their renderers.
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

Working out the weights of a panel again touches every voxel and every tile, in every frame the panel moves. For a panel that moves all the time, turn on **Panels > Moving** (it needs Panels Follow Renderers): the panel then has no weights, and the volume update works out its light directly from where the panel is.

- **A rectangle**: for a voxel far from the panel the tiles are merged into fewer, larger patches (2 x 2 tiles at a time, down to a single patch) with their mean color, so that voxel needs a few form factors instead of one per tile. **Setup > Moving Panel Detail** sets how large a patch may look from a voxel. At the default the light differs from the weights' by 1 to 3 % in total.
- **Any other mesh** (a cut-out, a curved panel): the merged patches are the nodes of a tree, built once from the mesh's points. A node stands for its points only where it looks small from the voxel and all its points face the voxel; elsewhere the finer nodes are used, down to the points themselves. The light is the weights' to within their rounding (about 0.1 %). Moving and rotating the mesh costs nothing; scaling it builds the tree again.

Measured in the editor on an RTX 5070 Ti in the show scene with four moving rectangles (whole frame): 250 fps with the panels standing still, 200 fps moving them with weights, 240 fps moving them marked Moving. A curved panel marked Moving costs slightly more than its weights while it stands still (about 0.02 ms each), so leave the setting off for panels that do not move.

Occlusion is not baked for the stage scenes; shadows come from the shadow maps at runtime, so the set can move freely.

## Main files

| File | Role |
|---|---|
| `Scripts/LedGiStage.cs` | Tile averages, volume update, shadow maps, screen-space shadows and fog (one or more panels) |
| `Scripts/LedGiPanelSamples.cs` | The points a panel gives light from, read from its mesh |
| `Scripts/LedGiVoxelGrid.cs` | Where the voxels are (uniform, or denser near the panels) |
| `Scripts/LedGiBars.cs` | LED bars |
| `Scripts/LedGiFogPass.cs` | The pass that adds the fog and the beams to the camera |
| `Shaders/LedGi.compute` | Test pattern, tile averages, volume update and merge, weights and direct light of moving panels, fog grid |
| `Shaders/LedGiLighting.hlsl` | Shader functions for receivers |
| `Shaders/LedGiSurface.shader` | Sample receiver shader |
| `Shaders/LedGiLed.shader`, `LedGiBar.shader` | The panels and the bars themselves |
| `Shaders/LedGiFog.shader` | Shadow mask, shadow ratio, fog composite and spot beams |
| `Editor/LedGiInspectors.cs`, `LedGiBarsInspector.cs` | Inspectors |
| `Editor/LedGiBuilder.cs`, `LedGiBarsBuilder.cs` | Weight baking |
| `Legacy/` | The minimal single-panel volume (`LedGiVolume.cs`), and earlier receiver modes and the earlier fog kept as memos |
| `Demo/Editor/LedGi*Builder.cs` | Scene generation |
| `Demo/Scripts/` | Play-mode motion for the demo scenes (`LedGiSetMotion`, `LedGiKineticPanels`, `LedGiFlyers`, `LedGiLightMover`, ...) |
| `Demo/Baked/` | Baked weights and generated meshes |

## Rebuilding the scenes

The scenes are generated by editor scripts. `Tools > LedGi > Build Scene And Bake` rebuilds the minimal scene. The others are started from an editor script:

```csharp
LedGiBuilder.Schedule("build_set", outDir);    // rebuild the set scene and bake its weights
LedGiBuilder.Schedule("build_arena", outDir);  // rebuild the arena scene and bake its weights
LedGiBuilder.Schedule("build_bars", outDir);   // rebuild the corridor scene and bake its weights
LedGiBuilder.Schedule("build_show", outDir);   // rebuild the show scene and bake its weights
```

The result is written to `outDir/job_NAME.txt`.

## Notes and limits

- Only the light that arrives straight from the panels is computed. Light bounced off the set or the floor is not.
- The weights are large. The texture data is voxels x tiles x 8 bytes (about 47 MB for the set scene, 37 MB for the arena); the asset files are about twice that on disk.
- Up to 16 panels. The shadow mask mode shadows the first 3 that cast shadows; the shadow ratio mode shadows all of them.
- A panel blocks the light of the other panels only where both are flat; a curved panel neither blocks nor is blocked this way.
- LED bars have no shadows, and their weights grow quickly with the number of segments (over 400 MB on disk for the arena).
- The regular lights cast no shadows in the fog grid. The beams of the spot lights do, from the shadow maps URP draws for them, so the light needs shadows enabled and must lie within the shadow distance of the URP asset.
- The shadow mask and the fog draw their own depth from the `MeshRenderer`s in the scene (and `SkinnedMeshRenderer`s when enabled). Anything rendered another way is not included, and objects flagged `HideFlags.DontSave` are skipped.
- The arena scene uses 2 m voxels, so the light varies smoothly; fine detail comes from the shadows.
- A curved panel casts no shadows, and there is no plane to cut its light at: about one voxel of light leaks behind its surface.
- The outline and the bend of a panel are only as fine as its tiles. Where triangles overlap in UV space only the first one counts, and every triangle of the mesh with UVs between 0 and 1 is taken as part of the panel.
- With Panels Follow Renderers the weights texture must fit the largest texture size: lower **Setup > Weight Columns** when the inspector says it does not. The baked weights of the show scene are for its first five panels only (all 13 would be about 245 MB on disk), so that scene needs the mode to stay on.

## License

MIT. See [LICENSE](LICENSE).
