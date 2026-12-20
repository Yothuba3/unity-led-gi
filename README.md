



<p align="center">
  <b>English</b> &nbsp;|&nbsp; <a href="README.ja.md">日本語</a>
</p>

<h1 align="center">
  <img src="Docs/images/header.jpg" alt="LED Panel GI" width="100%">
</h1>

<p align="center">
  A lightweight approximation of the light that LED panels (surfaces that show video) cast on their surroundings, for Unity URP.
</p>

<p align="center">
  <a href="#requirements"><img alt="Unity 6000.3" src="https://img.shields.io/badge/Unity-6000.3-4f8cff?style=flat-square&labelColor=1b2230&logo=unity&logoColor=white"></a>
  <a href="#requirements"><img alt="URP 17.3" src="https://img.shields.io/badge/URP-17.3-8b5cff?style=flat-square&labelColor=1b2230"></a>
  <a href="#install"><img alt="Install with a git URL" src="https://img.shields.io/badge/UPM-git%20URL-22b8cf?style=flat-square&labelColor=1b2230"></a>
  <a href="LICENSE"><img alt="License: MIT" src="https://img.shields.io/badge/License-MIT-64748b?style=flat-square&labelColor=1b2230"></a>
</p>

<p align="center">
  <a href="#features">Features</a> &nbsp;·&nbsp;
  <a href="#install">Install</a> &nbsp;·&nbsp;
  <a href="#how-to-use">How to use</a> &nbsp;·&nbsp;
  <a href="#traced-shadows-leds-of-any-shape">Traced shadows</a> &nbsp;·&nbsp;
  <a href="#your-own-shaders">Your shaders</a> &nbsp;·&nbsp;
  <a href="#demo-scenes">Demo scenes</a> &nbsp;·&nbsp;
  <a href="#performance">Performance</a> &nbsp;·&nbsp;
  <a href="#how-it-works">How it works</a> &nbsp;·&nbsp;
  <a href="#notes-and-limits">Limits</a>
</p>

https://github.com/user-attachments/assets/f9104ce2-3d67-4f27-b82e-1283c5e1624f

## Features

<table>
  <tr>
    <th width="50%">Panel light only</th>
    <th width="50%">With a shadow map per panel</th>
  </tr>
  <tr>
    <td><img src="Docs/images/shadow_off.jpg" alt="A stage set lit by a panel, without shadows"></td>
    <td><img src="Docs/images/shadow_on.jpg" alt="The same set with soft shadows"></td>
  </tr>
</table>

<table>
  <tr>
    <td width="33%" valign="top">
      <img src="Docs/images/fog_shafts.jpg" alt="Light shafts in the fog"><br>
      <b>Light shafts</b><br>
      Fog reads the same volume and the same shadow maps.
    </td>
    <td width="33%" valign="top">
      <img src="Docs/images/feature_shapes.jpg" alt="A ring, a bent wall, a twisted ribbon and a hexagon as panels"><br>
      <b>Any panel shape</b><br>
      A quad, a flat cut-out or a curved mesh. The shape is read from the mesh.
    </td>
    <td width="33%" valign="top">
      <img src="Docs/images/feature_moving.jpg" alt="Tilted rectangles above the audience"><br>
      <b>Moving panels</b><br>
      Panels follow their renderers: move, turn and scale them while the scene runs.
    </td>
  </tr>
  <tr>
    <td width="33%" valign="top">
      <img src="Docs/images/arena_bars.jpg" alt="An arena with LED bars on the ceiling"><br>
      <b>LED bars</b><br>
      Rows of small light segments, added to the same lighting (experimental).
    </td>
    <td width="33%" valign="top">
      <img src="Docs/images/mode_ratio.jpg" alt="An arena lit by three panels"><br>
      <b>Arena scale</b><br>
      The demo arena is 70 x 22 x 100 m, with an audience of about 5,000.
    </td>
    <td width="33%" valign="top">
      <img src="Docs/images/feature_tiles.jpg" alt="The tile grid of three panels"><br>
      <b>Any video resolution</b><br>
      The image is reduced to a grid of tile colors before it lights anything.
    </td>
  </tr>
</table>

Receivers read the volume instead of the image, so the cost on the receiving side does not depend on the video resolution or on the number of tiles.

- Each panel shows a texture or a render texture of its own, so whatever draws into a render texture (a Video Player, a camera) can drive the light. The image can come from the area or the panel material; without either, the panel shows a built-in test pattern.
- The point and spot lights of the scene light the fog too, and spot lights draw sharp beams with shadows and gobos.
- The surface shaders of the package also receive the regular URP lights, so the LED light can be mixed with point and spot lights. **LedGi/LEDLit** has the texture maps of URP Lit and, from Unity 6.7, the screen space reflections of URP.
- Up to 16 panels per area, more with [panel groups](#panel-groups-many-leds) (many LEDs as one panel), and up to 8 [areas](#several-areas-one-per-room) at once, for example one per room.
- Shadows come from a shadow map per flat panel, from a bake for what never moves, and from [traced shadows](#traced-shadows-leds-of-any-shape) for moving objects in the light of LEDs of any shape: curved panels, panel groups and panels that move.

https://github.com/user-attachments/assets/cb2c8290-630c-4aaf-9001-383b3bb56b7e

https://github.com/user-attachments/assets/8f3e53f4-d8b6-4dc5-a49c-b5209fcb17f6

## Requirements

- Unity 6000.3.27f2
- Universal Render Pipeline 17.3.0, linear color space. Developed with Forward+; Forward, Deferred and Deferred+ were checked against it and give the same picture.
- Optional: Unity 6000.7 with URP 17.7 to use it together with [Surface Cache GI and the screen space reflections of URP](#unity-67-surface-cache-gi-and-screen-space-reflections).
- Optional: a GPU with ray tracing hardware (inline ray tracing, Direct3D 12) for [traced shadows](#traced-shadows-leds-of-any-shape) by rays. Without it they use voxels.

## Install

Open the Package Manager, press **+**, choose **Install package from git URL...** and enter:

```
https://github.com/Yothuba3/unity-led-gi.git?path=/Packages/com.yothuba3.led-gi
```

Or add this line to the `dependencies` of `Packages/manifest.json`:

```json
"com.yothuba3.led-gi": "https://github.com/Yothuba3/unity-led-gi.git?path=/Packages/com.yothuba3.led-gi"
```

To stay on one version, add its tag to the end of the URL, for example `#v0.2.0`. What is newer than the last tag is listed under **Unreleased** in the [changelog](Packages/com.yothuba3.led-gi/CHANGELOG.md): at the moment several areas, panel groups, Bake Static, traced shadows, `LedGi/LEDLit` and the name `LedGiArea` (`LedGiStage` in 0.2.0). Use the URL without a tag for those.

The package holds the components, the shaders, the inspectors and one small sample scene (**Samples** tab of the package in the Package Manager). The larger demo scenes are not part of it; see [Demo scenes](#demo-scenes).

Package Manager downloads the whole repository to get the package: about 250 MB, most of it the baked weights of the demo scenes.

## How to use

### 1. Add an area

Create an empty GameObject where the LEDs are and add the **Led Gi Area** component. An area is a box of space together with the LED panels that light it.

A new area is ready to light the scene: it has the package's compute shader, a volume of 12 x 6 x 8 m that stands on the object's position, and **Panels Follow Renderers** turned on, so nothing has to be baked.

### 2. Add the panels

A panel is a renderer that shows the LED image: a Quad, or any mesh on which the image is mapped with UVs from 0 to 1 (see [Panel shapes](#panel-shapes)).

1. Give the renderer a material that uses the **LedGi/Led** shader.
2. In the **Panels** section of the area, press **Add Panel** and assign the renderer.

The light leaves the front of the mesh. For Unity's Quad that is the side you can see it from. An area holds up to 16 panels.

### 3. Fit the volume

The LED light exists inside the volume only. In **Setup > Volume**, set **Min** and **Size** so that the box holds the panels and everything they should light, and set **Resolution** to the number of voxels along each axis. Voxels of about 0.5 m suit a stage set; the arena demo uses 2 m.

**Gizmos > Bounds** draws the box in the Scene view and **Frame Volume** (at the bottom of the inspector) moves the Scene view to it. The box at the top of the inspector shows the voxel count and what the settings cost.

### 4. Receive the light

An object receives the LED light through its shader.

- Give it a material that uses **LedGi/Surface** (base color, metallic, smoothness; it also receives the regular URP lights), or **LedGi/LEDLit**, which adds the texture maps of URP Lit (see [LedGi/LEDLit](#ledgiledlit)), or
- call the lighting function from a shader of your own, or use the sub graph in a Shader Graph (see [Your own shaders](#your-own-shaders)).

### 5. Choose the image

Each panel has an **Image** field in the **Panels** list. Assign a texture, or a render texture that something else draws into: a Video Player with **Render Mode > Render Texture**, a camera, a blit of your own.

The source is chosen in this order:

1. **Image** on the area, if assigned. If it is not ready, the panel stays black.
2. Otherwise, the main texture of the renderer's shared material, if it has one. If it is not ready, the panel stays black.
3. Otherwise, the test pattern chosen in **Pattern**.

The main texture is the property marked `[MainTexture]`, or, if none is marked, `_BaseMap`, then `_MainTex`. In **LedGi/Led** it is the material's **Image** slot. The material shows that image even without an area.

From a script, set that image with `area.SetPanelImage(index, texture)` (or `area.panels[index].image`). It can change every frame. `area.GetPanelSourceImage(index)` returns the selected texture, or null for the test pattern.

The main texture's **Tiling** and **Offset** on the material apply to both kinds of image, for the display and the light. Outside UV 0 to 1, each axis uses the source texture's wrap mode: Repeat, Clamp, Mirror or Mirror Once. The test pattern ignores tiling and offset.

- The panel shows the image at its own resolution. The light is worked out from a copy reduced to 1920 x 1080, so the size of the image does not change the cost.
- The area only reads the texture. Playing a video file is left to whatever fills it.
- A render texture that does not exist yet leaves the panel black until it does (a Video Player creates its target when it starts), whether it is on the area or on the material. Only 2D textures are read.
- With another shader on the panel, the area overrides its main texture for an image set on the area or the test pattern. The shader must sample that property and its tiling / offset to show the same image. Brightness needs support for `_LedGiVideoDim`. Shaders that read `_LedGiVideo` still receive the shown texture; `_LedGiVideoST` gives its tiling and offset.

### 6. Shadows and fog

- **Shadows** are set per panel, in the **Panels** list. A panel that casts shadows costs one volume and one shadow map.
- **Lighting > Receiver Mode** selects how surfaces read the light and its shadows. With more than three panels that cast shadows, use **Merged Volume + Shadow Ratio**.
- **Fog > Enabled** adds the fog to every camera.
- A shadow map needs a flat panel. For curved panels, panel groups and panels that move, see [Bake Static](#8-bake-the-shadows-of-static-objects-optional) (what never moves) and [Traced shadows](#traced-shadows-leds-of-any-shape) (what moves).

### 7. Bake the weights of a fixed layout (optional)

While the panels follow their renderers, their weights are worked out on the GPU whenever a panel moves. For a layout that stays as it is, the weights can be baked instead:

1. Turn off **Setup > Panels Follow Renderers**.
2. Press **Re-bake Weights** (at the bottom of the inspector).

The weights are saved as an asset next to the scene (`LedGi_<scene name>Weights.asset`) and loaded with it. The bake also fills the voxels that lie inside colliders from their neighbors. After changing the panels, the volume or the tile counts, the inspector shows a warning with the button that bakes again.

### 8. Bake the shadows of static objects (optional)

With baked weights, the shadows of everything that never moves (the walls, the floor, pillars) can be baked too:

**Setup > Panels Follow Renderers** may be on or off here.

1. Mark those objects **Static** (**Contribute GI** is the flag that counts). They need no colliders.
2. Turn on **Panels > Bake Static** for the panels that should get them.
3. Press **Re-bake Weights**.

| Panel | Static objects | Moving objects |
|---|---|---|
| Shadows on, Bake Static off | Shadow map | Shadow map |
| Shadows on, Bake Static on | Baked | Shadow map |
| Shadows off or Curved, Bake Static on | Baked | No shadow |

- Baked shadows cost nothing per frame. A curved panel has no shadow map: its shadows are these, and [traced shadows](#traced-shadows-leds-of-any-shape) for the objects that move. A shadow map leaves out the objects that were baked, so no shadow is counted twice.
- Baked shadows are as fine as the voxels. They are soft, and they come from the whole area of the panel instead of its center. For a sharp shadow of a thin object leave it non-static, or leave Bake Static off.
- A wall keeps the light out of the next room to within about one voxel. Walls at least one voxel thick do this best.
- An object whose **Cast Shadows** is Off is not baked. Only the first level of detail of a LOD Group blocks light. Objects of other scenes are not baked.
- The inspector says when a static object was moved, added or removed since the bake. Switching a baked object off while the scene runs does not remove its shadow.
- With **Panels Follow Renderers** on, a panel with Bake Static stays where it was baked and keeps its baked light, while the other panels follow. If the baked weights no longer fit the area (a panel added, other tile counts), its light goes on without the baked shadows and the inspector asks for a re-bake.

### Inspector

<img src="Docs/images/inspector.png" width="320" alt="Inspector of LedGiArea">

The header shows what the current settings cost: tile count, voxel count, size of the weights and the number of weight reads per update. Warnings appear below it, each with the button that fixes it. Every field has a tooltip.

- **Panels**: one box per panel: its renderer, the shape read from its mesh, whether it casts shadows, the size of its shadow map, whether its light is worked out without weights (**Moving**), whether the shadows of static objects are baked (**Bake Static**), its brightness and its image. An empty **Image** uses the material texture, then the test pattern. The label beside the field shows the image size and says **Mat** when it comes from the material (the tooltip says **Material image**). Panels are added and removed here.
- **Pattern**: the test image of the panels with no image of their own and no material image.
- **Lighting > Receiver Mode**: how surfaces read the LED light and its shadows: per-panel volumes with the shadow mask, or the merged volume with the shadow ratio (step 6 of [How it works](#how-it-works)). The fog is not affected by this setting.
- **Shadows**: the shadow maps and the screen-space pass.
- **Fog**: turn on **Enabled** and it is added to every camera. The fog exists inside the irradiance volume only. The grid size, the regular lights and the spot beams are set here.
- **Several Areas**: which area is the main one, and where the light of each ends (see [Several areas](#several-areas-one-per-room)).
- **Setup**: volume bounds and resolution, voxel layout, tile counts, and whether the panels follow their renderers.
- **Gizmos**: volume bounds, voxels, tiles and shadow frustums in the Scene view.

### Panel shapes

Assign the renderer that shows the image; the area reads the shape from its mesh. The **Shape** column shows what it found:

| Shape | Mesh | Notes |
|---|---|---|
| Rectangle | A quad | |
| Flat Mesh | Any flat mesh, such as a hexagon or a cut-out | Only the part the mesh covers gives light |
| Curved | Any mesh that is not flat: a bent wall, a ring, a dome, a twisted ribbon | Lights from its surface. Has no shadow map ([baked shadows](#8-bake-the-shadows-of-static-objects-optional) and [traced shadows](#traced-shadows-leds-of-any-shape) instead), and shares its volumes with the other panels without shadows |

The image is where the UVs run from 0 to 1, and the light leaves the front faces of the mesh. The panel shader draws the back faces in a plain dark colour (**Back Color** on the material).

The mesh is read in the editor and the result is stored with the area, so a build needs no readable mesh. Call `LedGiArea.FitPanelsToMeshes()` after changing a panel's mesh from a script.

### Moving panels

With **Setup > Panels Follow Renderers** (on for a new area) each panel is wherever its renderer is: move, rotate or scale the renderer, in the editor or from a script or an animation, and the light, the shadows and the fog follow. The weights are worked out on the GPU for the panels that moved in that frame; a panel that stands still costs nothing extra. The baked weights are not used in this mode, so panels can be added without baking. The panels move rigidly: a mesh that changes its shape (a skinned mesh) is not followed.

With the setting off, the weights are baked for a fixed panel layout. After moving, rotating or scaling a panel renderer, the inspector shows a warning with a **Sync Panels And Re-bake** button. **Re-bake Weights** bakes again for the stored layout (needed after changing the volume or the tile counts).

Working out the weights of a panel again touches every voxel and every tile, in every frame the panel moves. For a panel that moves all the time, turn on **Panels > Moving** (it needs Panels Follow Renderers): the panel then has no weights, and the volume update works out its light directly from where the panel is.

- **A rectangle**: for a voxel far from the panel the tiles are merged into fewer, larger patches (2 x 2 tiles at a time, down to a single patch) with their mean color, so that voxel needs a few form factors instead of one per tile. **Setup > Moving Panel Detail** sets how large a patch may look from a voxel. At the default the light differs from the weights' by 1 to 3 % in total.
- **Any other mesh** (a cut-out, a curved panel): the merged patches are the nodes of a tree, built once from the mesh's points. A node stands for its points only where it looks small from the voxel and all its points face the voxel; elsewhere the finer nodes are used, down to the points themselves. The light is the weights' to within their rounding (about 0.1 %). Moving and rotating the mesh costs nothing; scaling it builds the tree again.

Measured in the editor on an RTX 5070 Ti in the show scene with four moving rectangles (whole frame, in the Game view; compare the three with each other, the figures per scene are in [Performance](#performance)): 250 fps with the panels standing still, 200 fps moving them with weights, 240 fps moving them marked Moving. A curved panel marked Moving costs slightly more than its weights while it stands still (about 0.02 ms each), so leave the setting off for panels that do not move.

Unless **Bake Static** is on, the bake of an area holds no occlusion; shadows come from the shadow maps at runtime, so the set can move freely.

### Panel groups (many LEDs)

An area holds 16 panels. For more LEDs than that (a wall of separate modules, a gallery of screens, signs of any shape) add a **Led Gi Panel Group**: all its LEDs together are one panel of the area, and it adds no volume and no shadow map. Every LED keeps its own renderer and its own material.

1. Put the LEDs below one GameObject and add **Led Gi Panel Group** to it. It finds the area and the LEDs (renderers with the **LedGi/Led** shader, an unlit shader, or a material with emission); others are added by hand.
2. Choose **Moves**:
   - **Off**: the group stays where it is, and its light holds the [baked shadows](#8-bake-the-shadows-of-static-objects-optional) of the static objects. Press **Re-bake Weights** when the inspector asks for it.
   - **On**: the group moves as one rigid object and its light follows, without baked shadows. The LEDs must be children of the group, and the area needs **Panels Follow Renderers**.

Each group decides for itself, so one area can hold both kinds.

- **Images** are read from the materials every frame: the emission of a material that glows, otherwise its main texture times its main color (a plain color without a texture). Values set with a `MaterialPropertyBlock` count too. An LED can also have an **Image** and a **Brightness** of its own.
- **A shader that makes its image itself** (an animated pattern) needs a pass named `LedGiImage` that draws the same image for the light. `Shaders/LedGiImagePass.hlsl` shows how, and `Assets/_LedGi/Demo/Shaders/LedGiGroupPattern.shader` is an example.
- **Tiles** are shared out by size: the LEDs of a group divide the tiles of one panel (**Setup > Tiles Per Panel** of the area), at least one for each. The inspector shows how many each LED has; **Tiles** on an LED sets them by hand. More tiles per panel show finer detail and cost memory for every panel of the area.
- **Two-Sided** makes an LED light both ways, for twice the tiles.
- UVs may repeat or cover only a part of the image. Where parts of one mesh overlap in UV space only the first gives light; the inspector warns about it.
- The LEDs of a group block the light of other panels only if they are marked Static (baked) or through the shadow maps of other panels.
- A group has no shadow map. The shadows of moving objects in its light come from [traced shadows](#traced-shadows-leds-of-any-shape). A large flat LED that needs sharp shadows is better off as a panel of its own.

From a script: fill `leds`, set `area` and `moves`, then call `LedGiPanelGroup.Apply()`.

The demo scene `LedGiGroup` has 40 LEDs on the walls and a ring of 20 that turns. One update of its area takes about 1.2 ms in the editor on an RTX 5070 Ti, CPU and GPU together.

### Several areas (one per room)

Up to 8 areas can light a scene at once, for example one per room of an exhibition, each with its own panels, tiles and volume. Nothing has to be switched on: as soon as a second area is active the surfaces add up the light of all of them. With one active area everything works as before.

- **Each area lights what lies inside its volume.** Make the volume reach the walls, the floor and the ceiling of its room (surfaces up to 5 cm outside are still lit). A wall on the border of two volumes belongs to the side it faces, so light does not pass through it.
- **Passages**: let the volumes of two rooms overlap where they join, and set **Several Areas > Fade** of both to the length of the overlap, on the faces that cut through the passage. The light then goes over from one room to the other. Leave the fade at 0 where the volume ends at a wall.
- **Shadows** work in every area, baked ones and shadow maps alike. The shadow maps of an area other than the main one are drawn only while a camera sees its volume, and only with the objects that reach into it.
- **The main area** is the one with the highest **Several Areas > Priority** (with equal priorities the first one in the Hierarchy). The priority can be changed from a script. `LedGiArea.MainArea` and `LedGiArea.LitAreas` tell which areas are lit.
- **Fog** is set per area, with its own density. Where two volumes overlap, the fog goes over from one to the other with the same **Fade** as the light. All areas share one fog grid per camera: its **Grid Size** and **Max Distance** are those of the main area (or of the next one by Priority, if the main one has no fog). Areas outside the view cost nothing here.
- **Receiver Mode** and **Shadows > Screen-Space Mask** are taken from the main area. The light of the others is always read as one merged volume each, times one shadow ratio that all of them share.
- **Switching areas off** (the rooms that are far away): turn on **Several Areas > Always End At Volume** for every area. Without it, the last one left lights the other rooms again, because the light of a single area does not end at its volume.
- **LED bars** belong to the area they are a child of, or else to the one with the same volume. The bars of an area that is not the main one need that area's Min, Size and Resolution.

The inspector of each area says which role it has. Measured in the editor on an RTX 5070 Ti with rooms of one panel and 3,600 voxels: updating 1, 2, 4 and 8 areas takes 0.15, 0.28, 0.67 and 1.2 ms (CPU and GPU together). Drawing a view of one room at 1920 x 1080 takes 1.0 ms with one area and 1.5 ms with 8. With a shadow map of 1024 x 1024 per room and 400 small objects in the scene, updating all areas and drawing one view takes 3.4 ms with one area, 4.9 ms with 8 of which one is in view, and 6.7 ms with all 8 in view.

### Traced shadows (LEDs of any shape)

A shadow map needs a flat panel that stands for one point of view. **Led Gi Traced Shadows** gives the shadows of moving objects without a shadow map per LED, so they also work for curved panels, panel groups and panels that move. One component serves every active area a camera sees.

1. Add **Led Gi Traced Shadows** (**Add Component > LED Panel GI**) to any GameObject, once per scene. It gets the package's shaders by itself.
2. List the objects that cast these shadows under **Movers**: every renderer below them counts, skinned meshes too with the ray tracing hardware.
3. What stands still is baked with [Bake Static](#8-bake-the-shadows-of-static-objects-optional). Where nothing can be baked, turn on **Building**: every `MeshRenderer` that casts shadows then blocks by rays too (ray tracing hardware only, play mode).

The surfaces need nothing: `LedGiSampleLight` multiplies the result in, so the shaders of the package, the sub graphs and shaders of your own that call it receive these shadows in every receiver mode.

- **Technique > Auto** uses the ray tracing hardware of the GPU if it has one (`SystemInfo.supportsInlineRayTracing`), and voxels around the camera if not. **Voxels** forces the second way. With voxels the objects are written into two boxes of 256 x 96 x 256 voxels every frame (**Voxel**: 0.05 m by default, and four times that), so thin objects and objects far from the camera lose detail.
- **Rays** (4 by default) is the number of rays per pixel. It does not grow with the number of LEDs. The shadows are made at the screen resolution divided by **Downscale**, then cleaned with **Blurs** passes and **History** (how much of the earlier frames is kept).
- **Direct Share** is the share of the light on a surface that comes straight from the LEDs (0.9 by default). The rest stands for the light between the walls, which the moving objects do not block.
- An area with more than 2,048 tiles is left out.

Measured in a player build of the Suiro scene (below) on an RTX 5070 Ti at 1920 x 1080, with the ray tracing hardware, 8 areas and 10 walking figures per room: a whole frame takes 2.4 to 2.7 ms without and 2.8 to 3.7 ms with traced shadows.

What it does not do yet:

- Without the ray tracing hardware only the objects in **Movers** cast these shadows, and **Building** has no effect. This path was not tested on such a GPU.
- A caster blocks as a solid mesh: alpha clipping and transparency are not seen.
- The light of [LED bars](#led-bars) is dimmed together with that of the panels.
- The fog does not show these shadows.

### LED bars

`LedGiBars` lights the scene from rows of small light segments. It is experimental.

1. Add the **Led Gi Bars** component and list the bars under **Setup > Bars** (start and end point of each, world space).
2. Set the volume in **Setup > Volume**. With **Add To Area** the bars are added to the light of an area; give them the area's volume (same Min, Size and Resolution) so that the two can be merged.
3. Press **Re-bake Weights**. The weights of the bars are always baked.

The tubes you see are a mesh. `LedGiBaker.FillBarsMesh(bars, mesh)` fills one for the bars of a component, to be drawn with a material that uses the **LedGi/Bar** shader. Put it on a child of the component and give it a name that ends with `BarsMesh`, and **Re-bake Weights** keeps it up to date. `LedGiBuilder.BuildBars` in the demo project builds a complete scene this way.

### LedGi/LEDLit

**LedGi/LEDLit** is a lit surface shader with the maps of URP Lit, lit by the LED light and the regular URP lights. Use it where `LedGi/Surface` is too plain.

| Property | |
|---|---|
| **Base Map**, **Base Color** | Albedo. With **Alpha Clipping**, alpha below **Alpha Cutoff** is cut out |
| **Metallic**, **Smoothness** and their map | The map's R is multiplied by Metallic, its A by Smoothness |
| **Normal Map**, **Normal Scale** | |
| **Occlusion** (G), **Occlusion Strength** | |
| **Emission Map**, **Emission Color** | |
| **Render Face (Cull)** | Which faces are left out: back, front or none |
| **Screen Space Reflections** | Unity 6.7 and later, see below |
| **Ambient** | A constant light, times the base color |

The property names are those of URP Lit (metallic workflow), so a material switched over from URP Lit keeps its textures. It reads screen space ambient occlusion, the URP fog and Surface Cache GI, and supports GPU instancing. It is opaque: there is no transparent surface type. Like the other shaders of the package it is drawn as a forward-only object in the deferred paths.

### Unity 6.7: Surface Cache GI and screen space reflections

From Unity 6.7 (URP 17.7) the package works together with Surface Cache GI. The LED light still comes from LED Panel GI; Surface Cache GI adds the bounced light of the other lights (spot lights, the main light). The LED light is not counted twice.

- **LedGi/Surface** and **LedGi/LEDLit** read the light of Surface Cache GI and have a Meta pass, so nothing has to be set up on the material. Surface Cache GI leaves materials without a Meta pass out of its ray tracing.
- A **Lit** graph with the LED Panel GI Lit sub graph works as it is.
- In a shader of your own, add a Meta pass and the indirect light the way `LedGi/Surface` does (the `_SCREEN_SPACE_IRRADIANCE` keyword and `SampleScreenSpaceGI`).
- Do not give the LED panels to Surface Cache GI as emissive surfaces as well: their light would be there twice. `LedGi/Led` has no Meta pass, so this does not happen by itself.

The light of the LED panels is still not bounced.

**Screen space reflections.** `LedGi/LEDLit` takes part in the screen space reflections of URP 17.7: its DepthNormals pass writes the smoothness the effect needs, and its forward pass reads the result. Where a reflection is found it stands in for the LED light's own broad reflection, so a smooth floor mirrors the LED wall and the objects in front of it; where none is found the LED light's reflection stays. **Screen Space Reflections** on the material turns it off per material. `LedGi/Surface` does not take part.

In older Unity versions the shaders compile as before and nothing changes (`LedGi/LEDLit` then gives the picture of `LedGi/Surface` with maps). This was checked with Unity 6000.7.0f1, URP 17.7.0 and Forward+; the deferred paths together with screen space reflections were not checked.

### Builds

The area finds two of its shaders by name, `Hidden/LedGi/Depth` and `Hidden/LedGi/Fog`, and no scene refers to them, so a player build leaves them out. Add both to **Project Settings > Graphics > Always Included Shaders** before building.

## Your own shaders

Any URP shader can receive the LED light: include one file and add the result of one function to the color of the forward pass. The area sets everything these functions read as global shader properties, so the material needs no extra properties, keywords or passes.

### 1. Add the light to a lit shader

```hlsl
#pragma target 4.5

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.yothuba3.led-gi/Shaders/LedGiLighting.hlsl"

// in the fragment shader: position, normal and view direction in world space
float3 N = normalize(input.normalWS);
float3 V = normalize(GetWorldSpaceViewDir(input.positionWS));
color.rgb += LedGiShade(input.positionWS, N, V, baseColor, metallic, smoothness, (int)_LedGiParams.z);
```

`LedGiShade` returns the diffuse and specular LED light of an opaque surface, with its shadows, using the same BRDF approximation as URP Lit. Add it to the rest of the lighting.

| Argument | |
|---|---|
| `positionWS` | World position of the pixel |
| `N` | World normal, after normal mapping |
| `V` | Direction from the pixel to the camera |
| `baseColor`, `metallic`, `smoothness` | The surface, as in URP Lit |
| `(int)_LedGiParams.z` | The **Receiver Mode** chosen on the area |

### 2. Or use a BRDF of your own

A shader that does its own shading (toon, cloth, hair, ...) can take the light itself and leave the BRDF out:

```hlsl
float3 R = reflect(-V, N);
LedGiLight led = LedGiSampleLight(input.positionWS, N, R, 1.0 - smoothness, (int)_LedGiParams.z);

// led.diffuse:  the light arriving around N (irradiance / pi), with shadows. Multiply it by the albedo
// led.specular: the light arriving around R, blurred by the roughness, with shadows. Multiply it by your specular color
color.rgb += albedo * led.diffuse + specularColor * led.specular;
```

The light comes from a whole panel, so there is no single light direction. A ramp that is normally driven by N.L can be driven by the brightness of `led.diffuse` instead.

### 3. Shader Graph

The package has two sub graphs. In a graph they are under **Create Node > LED Panel GI**.

| Sub graph | Inputs | Outputs |
|---|---|---|
| **LED Panel GI Lit** | Normal (tangent space), Base Color, Metallic, Smoothness | **Color**: the LED light with the BRDF of URP Lit |
| **LED Panel GI Light** | Normal (tangent space), Smoothness | **Diffuse** and **Specular**: the light alone, for a lighting model of your own |

In a **Lit** graph, connect **Color** of LED Panel GI Lit to **Emission** (add it to the emission the graph has already, if any), and give the sub graph the same base color, metallic, smoothness and normal as the master node. With nothing connected to **Normal** the sub graph uses the normal of the mesh.

A Lit graph also receives what URP Lit receives: the ambient light of the scene and its reflection probes. `LedGi/Surface` leaves those out, so the same scene looks brighter with a Lit graph unless the ambient light is black.

The previews in the graph window show no LED light. `LedGiSampleLit.shadergraph` in the sample of the package ([Demo scenes](#demo-scenes)) is a Lit graph set up this way.

For a Custom Function node of your own, the functions are in `Shaders/LedGiShaderGraph.hlsl` (**Type: File**; the inputs and outputs are listed at the top of the file).

### 4. What the shader does not need

- **A pass for the LED shadows.** The area draws the depth of every enabled `MeshRenderer` itself (and of every `SkinnedMeshRenderer` with **Shadows > Skinned Mesh Casters**), with a shader of its own, for the shadow maps and for the screen-space shadows. Whatever shader an object uses, it casts the LED shadows, and it receives them through the two functions above. The other side of this: alpha clipping and vertex animation of your shader are not seen by the LED shadows, and a transparent mesh casts a full shadow.
- **Anything for the traced shadows.** `LedGiSampleLight` (and so `LedGiShade` and the sub graphs) multiplies them in.
- **Anything for the fog.** It is added to the camera after the scene is drawn.

### 5. Checklist

- `#pragma target 4.5` in the pass, and URP's `Core.hlsl` included before `LedGiLighting.hlsl`.
- The call is in the forward pass. Tag the pass `UniversalForwardOnly` rather than `UniversalForward` if the shader has no G-buffer pass: the deferred renderers draw only such passes after their lighting, and skip the object otherwise. The shaders of the package are tagged this way. A Lit Shader Graph has a G-buffer pass, and its emission carries the LED light there.
- The object is inside the volume of the area (step 3 of [How to use](#how-to-use)).

`LedGiSurface.shader` in the package is a complete example, with the regular URP lights added on top. `LedGiLEDLit.shader` is a longer one, with texture maps, alpha clipping and the screen space reflections of Unity 6.7.

## Demo scenes

### The sample in the package

<img src="Docs/images/sample_basic.jpg" width="640" alt="The Basic Stage sample: an LED wall showing a texture, a side panel and a few objects">

In the Package Manager, select **LED Panel GI**, open the **Samples** tab and import **Basic Stage**. It is a small scene that needs no bake: an LED wall with an image set on the area, a side panel with the test pattern, a small panel with a material image tiled 2 x 1, fog, and objects with `LedGi/Surface` and with a Shader Graph material.

### The demo project

The larger demo scenes are in the Unity project of this repository, not in the package. Clone the repository and open its root folder with Unity 6000.3.27f2. The package is part of that project (`Packages/com.yothuba3.led-gi`), so changes to it can be tried there.

| Scene | Contents |
|---|---|
| `Assets/_LedGi/Demo/Sample/BasicStage/LedGiBasicStage.unity` | The sample of the package (above), where it is edited |
| `Assets/_LedGi/Demo/Scenes/LedGi.unity` | Minimal setup: one panel in a small room |
| `Assets/_LedGi/Demo/Scenes/LedGiSet.unity` | Three panels and a stage set, with shadows and fog. Enter play mode to move the set and some props |
| `Assets/_LedGi/Demo/Scenes/LedGiArena.unity` | Arena-sized box (70 x 22 x 100 m) with a stage, stands, an audience of about 5,000 and LED bars on the ceiling and along the stands. In play mode some objects and a point light fly around |
| `Assets/_LedGi/Demo/Scenes/LedGiBars.unity` | A corridor lit by LED bars only |
| `Assets/_LedGi/Demo/Scenes/LedGiGroup.unity` | 60 LEDs in two [panel groups](#panel-groups-many-leds): on the walls of two rooms with baked shadows, and in a ring that turns in play mode |
| `Assets/_LedGi/Demo/Scenes/LedGiShow.unity` | The arena as a show, with LED bars, spot beams and fog: 13 panels that follow their renderers, among them a ring, a hexagon, a bent wall, a twisted ribbon and four rectangles marked **Moving**. To move those four, enable the `LedGiKineticPanels` component on the `KineticPanels` object and enter play mode |
| `Assets/_LedGi/Demo/Scenes/LedGiTracedReel.unity` | [Traced shadows](#traced-shadows-leds-of-any-shape) in five shots: an LED ring that turns, slabs and boards that tilt, balls, performers and an audience. Enter play mode. **N**: next shot, **J**: traced shadows / shadow maps / no shadows, **P**: hold the motion |
| `Assets/_LedGi/Suiro/Generated/SuiroLedGi.unity` | Suiro, a gallery of eight rooms to walk through: one area per room, all the LEDs of a room as one panel group (64 LEDs, most of them curved), baked shadows of the building and traced shadows of walking figures. The scene is generated: see below |

The scenes run in the editor as they are; play mode is only needed for the motion.

The Suiro scene is about 1 GB and is not in the repository. **Tools > LedGi > Build Suiro Gallery (LED GI)** builds it in one or two minutes, and **Tools > LedGi > Build Suiro Player** makes a Windows player that shows the frame rate. The keys and the options are in [`Assets/_LedGi/Suiro/README.md`](Assets/_LedGi/Suiro/README.md) (Japanese).

The weights of the LED bars in the arena and corridor scenes are larger than 100 MB and are not in the repository. In those scenes, select the `LedGiBars` object and press **Re-bake Weights** once to light the bars.

### Rebuilding the scenes

The scenes are generated by editor scripts. In the **Tools > LedGi** menu, **Build Scene And Bake** rebuilds the minimal scene, **Build Panel Group Demo** the group scene and **Build Traced Shadow Reel** the reel. The others are started from an editor script:

```csharp
LedGiBuilder.Schedule("build_set", outDir);    // rebuild the set scene and bake its weights
LedGiBuilder.Schedule("build_arena", outDir);  // rebuild the arena scene and bake its weights
LedGiBuilder.Schedule("build_bars", outDir);   // rebuild the corridor scene and bake its weights
LedGiBuilder.Schedule("build_show", outDir);   // rebuild the show scene and bake its weights
```

The result is written to `outDir/job_NAME.txt`.

The sample of the package is kept in `Assets/_LedGi/Demo/Sample/BasicStage`, because Unity does not import a folder whose name ends in `~`. `Tools > LedGi > Build Package Sample (Basic Stage)` builds its scene again and copies the folder to `Samples~/BasicStage` in the package; `Tools > LedGi > Copy Sample To Package` only copies, after an edit by hand.

## Performance

Time of a whole frame in the editor, with the area (and the LED bars) disabled and enabled. The difference is what the package adds: the update of the volume, the shadow maps, the screen-space pass, the fog and the reads in the surface shader.

| Scene | Panels | Fog | Without | With | Added |
|---|---|---|---|---|---|
| Minimal (`LedGi`) | 1, with shadows | off | 0.85 ms | 1.19 ms | 0.3 ms |
| Set (`LedGiSet`) | 3, with shadows | off | 0.83 ms | 1.74 ms | 0.9 ms |
| Arena (`LedGiArena`) | 3, with shadows, and LED bars | off | 1.07 ms | 3.26 ms | 2.2 ms |
| Arena (`LedGiArena`) | 3, with shadows, and LED bars | on | 1.10 ms | 3.67 ms | 2.6 ms |
| Show (`LedGiShow`) | 13 (6 with shadows, 4 marked Moving), and LED bars | off | 1.30 ms | 5.44 ms | 4.1 ms |
| Show (`LedGiShow`) | 13 (6 with shadows, 4 marked Moving), and LED bars | on | 1.33 ms | 6.16 ms | 4.8 ms |
| Show (`LedGiShow`), 3840 x 2160 | 13 (6 with shadows, 4 marked Moving), and LED bars | on | 2.07 ms | 9.03 ms | 7.0 ms |

Measured on an RTX 5070 Ti with Direct3D 12 and Forward+, at 1920 x 1080 unless noted (HDR, no anti-aliasing): the scene camera is rendered to a texture 100 times, waiting for the GPU after every frame, and the mean is taken. The times include the CPU side of the editor, and vary by a few tenths of a millisecond from run to run.

The Suiro scene in a player build (the same GPU, 1920 x 1080, 8 areas with one panel group each, 10 walking figures per room; lowest and highest of the eight rooms):

| Suiro | Frame |
|---|---|
| Baked shadows only | 2.4 to 2.7 ms |
| With traced shadows of the figures | 2.8 to 3.7 ms |
| With traced shadows and fog | 3.3 to 4.3 ms |

## How it works

<p align="center">
  <img src="Docs/images/pipeline.svg" width="100%" alt="The LED video is reduced to tile colors. Weights x tile colors update an L1 spherical harmonics volume every frame, which surfaces and the fog read. A shadow map per panel feeds the screen-space shadows of the surfaces and the light shafts of the fog.">
</p>

The idea is to split the problem into a part that never changes (where each piece of the panel sends its light) and a part that changes every frame (what color that piece currently shows).

- The video is reduced to the average color of a grid of tiles.
- Baked weights x tile colors update an L1 spherical harmonics volume every frame.
- Per-panel shadow maps add occlusion (soft shadows with a contact-hardening penumbra).
- The shadows are computed once per screen pixel at reduced resolution, either as one visibility per panel or as a single shadow ratio for all panels.
- Optional fog reads the same volume and shadow maps (light shafts).

The steps in detail (click to open):

<details>
<summary><b>1. The video becomes a few hundred colors</b></summary>
<br>

Each panel image is reduced to a coarse grid of tiles by area averages (three 2 x 2 downsampling steps, then one block average per tile). In the set scene a 1920 x 1080 image becomes 16 x 9 colors. A diffuse or rough surface gathers light from a large part of the panel at once, so the fine detail of the image averages out on it; the tile averages carry almost everything that matters for this kind of lighting.

![Tile grid and tile colors drawn by the gizmos](Docs/images/tiles.jpg)

*Scene view with the tile gizmo: each panel is represented by 16 x 9 average colors.*

</details>

<details>
<summary><b>2. Weights are baked once</b></summary>
<br>

For every voxel of the volume and every tile, the bake stores the vector form factor **F** from that tile to that voxel: `xyz` is the direction-weighted amount of light and `w` is its length `|F|`. This never depends on the image, so it is done once in the editor.

The weights texture is `tiles x voxels` texels of half-float RGBA (8 bytes per texel). That is the main memory cost: 432 tiles x 14,400 voxels is about 47 MB of texture data in the set scene.

A tile gives its light from a few points (2 x 2), each with a position, the way it faces and the area it stands for. These points are read from the panel's mesh through its UVs (UV 0 to 1 is the image), so the panel does not have to be a rectangle: where the mesh does not cover a tile the area is zero, and on a curved mesh every point faces its own way. See [Panel shapes](#panel-shapes).

With **Setup > Panels Follow Renderers** the same weights are worked out by a compute shader instead, into a texture of the same layout, and only for the panels that moved. A panel marked **Moving** has no weights at all: its light is worked out in this step every frame. See [Moving panels](#moving-panels).

</details>

<details>
<summary><b>3. The volume is rebuilt every frame</b></summary>
<br>

A compute shader multiplies the weights by the current tile colors and sums them into an L1 spherical harmonics volume (one RGBA 3D texture per color channel: `xyz` is the directional part, `w` is the constant part). Several such volumes are packed side by side in the same textures: one for each panel that casts shadows, and two shared by all the panels that do not (step 5).

```hlsl
// for each voxel, for each tile k
basis = float4(F.xyz * 0.5, |F| * 0.25);   // L1 projection of a small light
shR  += tileColor.r * basis;               // same for g and b
```

The work per frame is `voxels x tiles` weight reads and does not depend on the screen resolution.

![Voxels colored by the light stored in the volume](Docs/images/voxels.jpg)

*One slice of the volume with a red / blue test pattern: every voxel stores how much light arrives and from which direction.*

</details>

<details>
<summary><b>4. Surfaces read the volume</b></summary>
<br>

A receiver reads the three 3D textures (trilinear) and evaluates them twice: along the normal for diffuse and along the reflection vector for specular. The evaluation uses the non-linear L1 reconstruction (the Geomerics form), which never goes negative and follows a directional light more closely than the linear evaluation. The specular term is a broad lobe that only gets a little narrower on smooth surfaces; it is not a reflection of the image, and mirror-like reflections are left to other techniques.

One volume costs three texture reads whatever the image resolution or the number of tiles (with **Lighting > Smooth Volume** the merged volume and the bar volume are read with a cubic filter instead, which takes eight reads for one). How many volumes a receiver reads depends on the receiver mode (step 6): one per volume, or one in total.

</details>

<details>
<summary><b>5. Shadows come from one shadow map per panel</b></summary>
<br>

Baked occlusion would freeze the set, so the demo scenes bake no occlusion at all (an area can bake the shadows of its static objects: see [Bake Static](#8-bake-the-shadows-of-static-objects-optional)). Instead, each panel keeps its own volume and its own shadow map, rendered from the center of the panel with a wide field of view (150 degrees by default). Each panel's light is multiplied by that panel's visibility.

Shadows are a per-panel choice (**Panels > Shadows**), and so is the resolution of each shadow map (**Panels > Map Size**): drawing the maps is the main cost of a panel that casts shadows, so a small panel can use a smaller one. A panel that casts shadows costs one volume and one shadow map. Every panel that does not needs no shadow map and shares its volumes with all the other such panels, so it adds nothing per frame beyond its tiles. There are two shared volumes, so that the light is still cut off behind each of those panels: one holds every panel on both sides and is read in front of all of them; the other leaves each panel out of the voxels behind it and is read behind any of them, at a position moved up to one cell away from the panel's plane so that the read never mixes voxels from both sides. The cut is exactly at the panel, and the light of the other panels is kept behind it. An area holds up to 16 panels.

The voxels can be spread in two ways (**Setup > Volume > Voxel Layout**; re-bake after switching). **Uniform** gives every voxel the same size. **Denser Near Panels** treats *Resolution* as the base grid: far from the panels the voxels keep that size, and near the panels (along the direction each panel faces) they get smaller by *Density Near Panels*, which adds voxels (the status box shows the actual count). The light next to the panels gets more exact for the memory spent, and next to a panel without shadows the read position is moved by one of these small voxels instead of a large one. *Density Near Panels*, *Range* and a *Detail* value per panel set where the voxels go. LED bars that are added to the area and cover the same box with the same resolution are baked for the same voxel positions (re-bake the bars too after switching), so their volume still merges with the area's.

A panel is a large area light, but the shadow map only sees the scene from one point. The soft shadow is therefore an approximation: the shadow is filtered with a blocker search followed by a variable-width filter (PCSS style), which makes it sharp where the occluder touches the receiver and wider with distance. **Light Size** sets how wide the penumbra gets.

| Per-panel volumes, no shadows | Per-panel volumes + shadow maps |
|---|---|
| ![No shadows](Docs/images/shadow_off.jpg) | ![Shadow maps](Docs/images/shadow_on.jpg) |

*Only the centre panel is lit, in white, behind a slatted screen.*

Voxels do not stop at a panel, so the trilinear interpolation would leak a panel's light about one voxel behind it. The receiver therefore cuts each panel's light behind its plane. The bake also gives the voxels just behind a panel the mirrored weights of the front side, so that the interpolation stays correct right up to the panel.

A panel is solid, so it also blocks the light of the other panels. The shadow maps do not show that (the panels are not drawn into them), so it is worked out from the panel rectangles: the line from the centre of the lit panel to the receiver is tested against every other flat panel, with an edge as soft as the penumbra of a light of that size.

</details>

<details>
<summary><b>6. Shadows are computed once per screen pixel</b></summary>
<br>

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

Measured in the editor on an RTX 5070 Ti in the arena scene with fog (whole frame, GPU; taken with an earlier version, before the fog moved to a grid, so it compares the two modes only; the current figures are in [Performance](#performance)):

| | Shadow mask | Shadow ratio |
|---|---|---|
| 3 panels, 3840 x 2160 | 9.0 ms | 8.7 ms |
| 3 panels, 1920 x 1080 | 4.7 ms | 4.5 ms |
| 5 panels, 3840 x 2160 | 12.0 ms (3 panels shadowed) | 12.0 ms (5 panels shadowed) |

</details>

<details>
<summary><b>7. Fog uses the same data</b></summary>
<br>

The fog is computed on a coarse grid aligned with the camera (froxels: 160 x 90 cells across the view and 96 slices in depth by default) instead of per screen pixel. One compute pass works out the light scattered in every cell: the constant SH term of each volume (the mean radiance, since the scattering is isotropic) times that panel's shadow. A second pass adds the cells up from the camera outwards, and the screen then reads the result once per pixel in a URP render pass. The cost depends on the size of the grid, not on the screen resolution. The fog only adds light; it does not dim what is behind it.

The shadows in the fog are what produces the light shafts. They are read from a small copy of each shadow map that stores the mean distance and the mean squared distance (variance shadow maps) with mip levels, so one filtered read gives a soft shadow whose width follows the penumbra of the panel. With **Fog > Dim Light With Distance** the fog also dims the light on its way from a panel, so each part of the fog is lit mostly by the panels near it.

Fog exists inside the volume only: the grid starts where the view enters the volume, so no cells are spent on the empty space between a distant camera and the volume. The fog always reads the per-panel volumes, whatever the receiver mode.

![Light shafts in the fog](Docs/images/fog_shafts.jpg)

The point and spot lights of the scene light the same fog (**Fog > Point And Spot Lights**, at most 128 lights), without shadows. With **Sharp Spot Beams** each spot light is drawn as a cone instead, and its light is computed per screen pixel, so the beam has a clean edge; the cost depends on how much of the screen the beams cover. The beams can show the shadows of the scene (the lit part of each view ray is counted at reduced resolution from the shadow maps URP draws for the light) and the cookie of the light (gobo), which is read from a table that is built once per cookie image.

</details>

<details>
<summary><b>8. Traced shadows</b></summary>
<br>

A shadow map sees the scene from one point of a flat panel. A curved panel or a group of many LEDs has no such point, so `LedGiTracedShadows` asks the question the other way round: from every pixel, which of the tiles that light it are hidden?

- **Choosing the tiles.** A group of 4 x 4 pixels (8 x 8 for an area with more than 256 tiles) builds a distribution over the tiles of its area: the brightness of each tile now, times its weight at the voxels of those pixels. The weights are the ones the volume uses (step 2), so the baked shadows of the building are already in them, and no ray is spent on a tile that a wall hides. A panel without weights (**Moving**) gets its form factors worked out here.
- **Rays.** Each pixel sends a fixed number of rays (4) to tiles drawn from that distribution. With the ray tracing hardware they are `RayQuery` calls against an acceleration structure of the casters, which is rebuilt every frame and follows skinned meshes. Without it the casters are drawn into voxels around the camera (two boxes of 256 x 96 x 256, the second with voxels four times as large) and the rays march through those.
- **Cleaning.** The share of light that got through is noisy at 4 rays. It is blurred three times with a 5 x 5 filter whose reach is limited by the distance to the blocker (a shadow stays sharp where the object touches the ground), mixed with the earlier frames, and brought up to the screen resolution.
- **Receiving.** The result is one screen-sized texture, `_LedGiTraced`. `LedGiSampleLight` multiplies the light by it (`LedGiTracedOpen`), after everything else.

The cost follows the number of pixels and rays, not the number of LEDs or their shape.

</details>

<details>
<summary><b>9. LED bars (experimental)</b></summary>
<br>

An LED bar is a row of segments, and every segment is treated like one tile: a color, and baked weights from that segment to every voxel. `LedGiBars` updates a volume from the segment colors in the same way as the panels. The bars have no shadows.

With **Add To Area** on, the bars write to their own volume, which receivers and the fog add to the light of the panels. When that volume has the same bounds and resolution as the area volume, the shadow ratio mode merges it into the merged volume, so the bars cost no extra reads in the materials. Without **Add To Area** the component lights the scene by itself (the corridor scene).

![Arena with LED bars](Docs/images/arena_bars.jpg)

</details>

<details>
<summary><b>10. Regular lights</b></summary>
<br>

The surface shaders of the package add the URP main light and additional lights (point, spot, with their shadows) on top of the LED light, using the URP Lit BRDF. URP ambient light and reflection probes are not read.

</details>

## Main files

In the package (`Packages/com.yothuba3.led-gi`):

| File | Role |
|---|---|
| `Runtime/LedGiArea.cs` | Tile averages, volume update, shadow maps, screen-space shadows and fog (one or more panels) |
| `Runtime/LedGiPanelSamples.cs` | The points a panel gives light from, read from its mesh |
| `Runtime/LedGiAreas.cs` | Several areas at once: which one is the main area, and the 3D texture the others share |
| `Runtime/LedGiVoxelGrid.cs` | Where the voxels are (uniform, or denser near the panels) |
| `Runtime/LedGiPanelGroup.cs` | Many LEDs as one panel of an area |
| `Runtime/LedGiTracedShadows.cs` | Traced shadows |
| `Runtime/LedGiBars.cs` | LED bars |
| `Runtime/LedGiFogPass.cs` | The pass that adds the fog and the beams to the camera |
| `Runtime/LedGiGizmos.cs` | Gizmos in the Scene view |
| `Shaders/LedGi.compute` | Test pattern, panel images, tile averages, volume update and merge, weights and direct light of moving panels, fog grid |
| `Shaders/LedGiLighting.hlsl` | Shader functions for receivers |
| `Shaders/LedGiShaderGraph.hlsl`, `LED Panel GI Lit.shadersubgraph`, `LED Panel GI Light.shadersubgraph` | The same functions for Shader Graph |
| `Shaders/LedGiSurface.shader` | Sample receiver shader |
| `Shaders/LedGiLEDLit.shader` | Receiver shader with the maps of URP Lit and screen space reflections |
| `Shaders/LedGiImagePass.hlsl` | The `LedGiImage` pass, for LED shaders that make their image themselves |
| `Shaders/LedGiTracedShadows.hlsl`, `LedGiTracedShadows.compute`, `LedGiTracedShadowsHardware.compute`, `LedGiTracedVoxelize.shader` | Traced shadows: the kernels, built for voxels and for the ray tracing hardware, and the shader that writes the voxels |
| `Shaders/LedGiLed.shader`, `LedGiBar.shader` | The panels and the bars themselves |
| `Shaders/LedGiFog.shader` | Shadow mask, shadow ratio, fog composite and spot beams |
| `Editor/LedGiInspectors.cs`, `LedGiBarsInspector.cs`, `LedGiPanelGroupInspector.cs` | Inspectors |
| `Editor/LedGiBaker.cs` | Weight baking |
| `Samples~/BasicStage/` | The sample scene |

In the demo project (`Assets/_LedGi`):

| File | Role |
|---|---|
| `Demo/Scenes/` | The demo scenes |
| `Demo/Sample/` | The sample of the package (copied to `Samples~` by its builder) |
| `Demo/Editor/LedGi*Builder.cs` | Scene generation |
| `Demo/Scripts/` | Play-mode motion for the demo scenes (`LedGiSetMotion`, `LedGiKineticPanels`, `LedGiFlyers`, `LedGiLightMover`, `LedGiTracedReel`, ...) |
| `Suiro/` | What lights the Suiro gallery (`Assets/Suiro`) with the package: the scene builder, the walking figures, the show and the film recorder |
| `Demo/Baked/` | Baked weights and generated meshes |
| `Legacy/` | The minimal single-panel volume (`LedGiVolume.cs`), and earlier receiver modes and the earlier fog kept as memos |

## Notes and limits

- A panel's image is a 2D texture or a render texture. The area does not play video files. The main texture's tiling and offset on the material scale and shift the image for both display and light.
- In the deferred rendering paths the surface shader of the package is drawn after the deferred lighting, as a forward-only object.
- Only the light that arrives straight from the panels is computed. Light bounced off the set or the floor is not. From Unity 6.7, Surface Cache GI can add the bounced light of the other lights, not of the panels.
- The weights are large. The texture data is voxels x tiles x 8 bytes (about 47 MB for the set scene, 37 MB for the arena); the asset files are about twice that on disk.
- Up to 16 panels per area, and up to 8 areas at once (see [Several areas](#several-areas-one-per-room)). The shadow mask mode shadows the first 3 that cast shadows; the shadow ratio mode shadows all of them.
- A panel blocks the light of the other panels only where both are flat; a curved panel neither blocks nor is blocked this way.
- LED bars have no shadows, and their weights grow quickly with the number of segments (over 400 MB on disk for the arena).
- The regular lights cast no shadows in the fog grid. The beams of the spot lights do, from the shadow maps URP draws for them, so the light needs shadows enabled and must lie within the shadow distance of the URP asset.
- The shadow mask and the fog draw their own depth from the `MeshRenderer`s in the scene (and `SkinnedMeshRenderer`s when enabled). Anything rendered another way is not included, and objects flagged `HideFlags.DontSave` are skipped.
- The arena scene uses 2 m voxels, so the light varies smoothly; fine detail comes from the shadows.
- Traced shadows: without the ray tracing hardware only the objects in Movers cast them (not tested on such a GPU); casters block as solid meshes; the light of LED bars is dimmed too; the fog does not show them; areas with more than 2,048 tiles are left out.
- `LedGi/LEDLit` is opaque only, and takes part in screen space reflections from Unity 6.7.
- A curved panel has no shadow map (baked shadows of static objects and traced shadows instead), and there is no plane to cut its light at: about one voxel of light leaks behind its surface.
- The outline and the bend of a panel are only as fine as its tiles. Where triangles overlap in UV space only the first one counts, and every triangle of the mesh with UVs between 0 and 1 is taken as part of the panel.
- With Panels Follow Renderers the weights texture must fit the largest texture size: lower **Setup > Weight Columns** when the inspector says it does not. The baked weights of the show scene are for its first five panels only (all 13 would be about 245 MB on disk), so that scene needs the mode to stay on.

## License

MIT. See [LICENSE](LICENSE).
