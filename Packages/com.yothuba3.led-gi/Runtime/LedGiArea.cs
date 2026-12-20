using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Scripting.APIUpdating;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Multi-panel version of the LED panel GI sample. Each panel image is area-averaged into tile colors, packed into one
/// texture, multiplied by baked weights and written to an L1 spherical harmonics volume. Receivers only read the volume, whatever the panel count.
/// </summary>
[ExecuteAlways]
[MovedFrom(false, null, null, "LedGiStage")] // its name up to 0.2.0: Unity renames it in scripts
public sealed class LedGiArea : MonoBehaviour
{
    public const int VideoWidth = 1920;
    public const int VideoHeight = 1080;

    /// <summary>One LED panel, placed by the corner at UV (0,0) and the edges along U and V.</summary>
    [Serializable]
    public sealed class Panel
    {
        [Tooltip("Corner of the panel at UV (0,0) (world space).")]
        public Vector3 origin;
        [Tooltip("Edge of the panel along U (world space, length = panel width in meters).")]
        public Vector3 axisX;
        [Tooltip("Edge of the panel along V (world space, length = panel height in meters).")]
        public Vector3 axisY;
        [Tooltip("Emitting direction of the panel.")]
        public Vector3 normal;
        [Tooltip("Renderer that shows the panel image. Also used to detect that the panel has been moved since the bake.")]
        public Renderer renderer;
        [Tooltip("Many LEDs that stand for this panel together, instead of one renderer.")]
        [HideInInspector] public LedGiPanelGroup group;
        // Set for the panel of a group, so that it gives no light once the group is gone.
        [HideInInspector] public bool grouped;
        [Tooltip("Image shown on this panel: a texture, or a render texture that something else draws into (a Video Player, a camera). None: the main texture of the panel's material, or the test pattern if there is none.")]
        [HideInInspector] public Texture image;
        [Tooltip("Brightness of this panel's image (0 to 1, for checking one panel at a time).")]
        [HideInInspector, Range(0f, 1f)] public float brightness = 1f;
        [Tooltip("Objects block this panel's light (on surfaces and in the fog). Costs one volume and one shadow map. Off: no shadow map, and the panel shares its volumes (two in all) with every other panel without shadows, so it adds no cost per frame beyond its tiles. Its light is still cut off behind it.")]
        [HideInInspector] public bool castShadows = true;
        [Tooltip("For a panel that moves (needs Setup > Panels Follow Renderers): its light is worked out every frame from where the panel is, instead of from weights. For the voxels far from the panel its tiles are merged into fewer patches.")]
        [HideInInspector] public bool direct;
        [Tooltip("Resolution of this panel's shadow map. 0: the area's Shadows > Resolution. A small panel, or one whose shadows may be soft, can use a smaller map: drawing the maps is the main cost of a panel that casts shadows.")]
        [HideInInspector] public int shadowResolution;
        [Tooltip("The shadows of the static objects (Static > Contribute GI) are baked into this panel's weights. They cost nothing per frame, and a panel without a shadow map (a curved one too) gets shadows this way. If the panel has a shadow map, the baked objects are left out of it. The panel then stays where it was baked, also with Setup > Panels Follow Renderers on. Needs a re-bake after changing it or a static object.")]
        [HideInInspector] public bool bakeStatic;
        // The weights were baked with the shadows of the static objects: which panel it was then, plus one (0: they were not).
        [HideInInspector] public int bakedPanel;
        [Tooltip("Voxel Layout = Denser Near Panels only: how much the voxels shrink near this panel (0: not at all, 1: by the full Density Near Panels). Changing it requires re-baking the weights.")]
        [HideInInspector, Range(0f, 1f)] public float voxelDetail = 1f;
        [Tooltip("Third edge of the box around a curved panel (world space). Zero: the panel is flat.")]
        [HideInInspector] public Vector3 axisZ;
        // Where the image lies on the renderer's mesh, read by FitPanelsToMeshes from the mesh's UVs (local space).
        // Flat: the corner at UV (0,0), the edges along U and V, and which side of them the mesh faces. Curved: the box
        // around the mesh instead (origin on its middle plane, meshAxisZ its depth). Not set: the mesh is a unit quad.
        [HideInInspector] public bool meshFit;
        [HideInInspector] public Vector3 meshOrigin;
        [HideInInspector] public Vector3 meshAxisX;
        [HideInInspector] public Vector3 meshAxisY;
        [HideInInspector] public Vector3 meshAxisZ;
        [HideInInspector] public float meshFacing = 1f;
        // The mesh is not flat (read by FitPanelsToMeshes): it lights from its surface, has no plane to cut the light at
        // and casts no shadows.
        [HideInInspector] public bool curved;
        // The points the panel gives light from (LedGiPanelSamples, local space of the renderer), read by
        // FitPanelsToMeshes. Empty: a plain rectangle, whose points follow from its corner and edges.
        [HideInInspector] public Vector3[] samplePositions;
        [HideInInspector] public Vector3[] sampleAreas;

        /// <summary>True when the panel has a volume and a shadow map of its own. A curved panel never does.</summary>
        public bool CastsShadows => castShadows && !curved;

        /// <summary>The object the panel moves with: its renderer, or its group (null: none, or it is gone).</summary>
        public Transform Anchor => grouped ? (group != null ? group.transform : null) : renderer != null ? renderer.transform : null;
    }

    /// <summary>How the voxels are spread through the volume.</summary>
    public enum VoxelLayout
    {
        /// <summary>Every voxel has the same size.</summary>
        Uniform,
        /// <summary>The voxels keep their size far from the panels and get smaller near them (voxels are added).</summary>
        DenserNearPanels,
    }

    [Tooltip("Compute shader that generates the test pattern, the tile averages and the irradiance volume.")]
    public ComputeShader compute;
    [Tooltip("Baked transfer weights (x: tile index, y: voxel index). Must match the volume resolution and the tile counts.")]
    public Texture2D weights;
    [Tooltip("Number of voxels packed into one row of the weights texture.")]
    [Min(1)] public int weightColumns = 16;
    [Tooltip("The panels follow the transforms of their renderers while the scene runs: move, rotate or scale a panel and its light, its shadows and the fog follow. The weights are worked out on the GPU, again for each panel that moved, so the baked Weights texture is not used (except for panels with Bake Static, which stay where they were baked) and panels can be added without baking. A panel that stands still costs nothing extra. With Voxel Layout = Denser Near Panels the voxels stay where they were when the area was built.")]
    public bool panelsFollowRenderers;
    [Tooltip("Rectangles marked Moving: how large a merged patch of tiles may look from a voxel (its diagonal / its distance). Smaller: closer to the light of every single tile, and more work. Other meshes always use a fine value: with them it makes no difference to the cost.")]
    [Range(0.1f, 1f)] public float movingPanelDetail = 0.35f;

    [Tooltip("Minimum corner of the irradiance volume (world space).")]
    public Vector3 volumeMin;
    [Tooltip("Size of the irradiance volume (world space, meters).")]
    public Vector3 volumeSize;
    [Tooltip("Number of voxels along each axis. With Voxel Layout = Denser Near Panels this is the base grid: it sets the voxel size far from the panels, and the smaller voxels near the panels are added on top. Changing it requires re-baking the weights.")]
    public Vector3Int volumeResolution;
    [Tooltip("How the voxels are spread through the volume. Changing it requires re-baking the weights.\n\nUniform: every voxel has the same size.\n\nDenser Near Panels: Resolution sets the voxel size far from the panels, and the voxels get smaller near the panels (along the direction each panel faces), which adds voxels. The light next to a panel is more exact, and next to a panel without shadows it is read up to one of these small voxels away from the panel instead of one large voxel.")]
    public VoxelLayout voxelLayout = VoxelLayout.Uniform;
    [Tooltip("Denser Near Panels: how many times smaller the voxels next to a panel are than the voxels of the base grid (Resolution). More voxels are added the higher it is. Changing it requires re-baking the weights.")]
    [Range(1f, 16f)] public float panelVoxelDensity = 3f;
    [Tooltip("Denser Near Panels: distance from a panel over which the voxels grow back to the size of the base grid (meters). More voxels are added the larger it is. Changing it requires re-baking the weights.")]
    [Min(0.1f)] public float panelVoxelRange = 2f;
    // Voxel positions the weights were baked for (LedGiVoxelGrid.Hash; 0: uniform).
    [SerializeField, HideInInspector] private int bakedGridHash;
    // The static objects whose shadows are in the weights (Panel.bakeStatic), and what they looked like (0: none baked).
    [SerializeField, HideInInspector] private List<Renderer> bakedOccluders = new List<Renderer>();
    [SerializeField, HideInInspector] private int bakedOccluderHash;
    private HashSet<Renderer> bakedOccluderSet;

    [Tooltip("LED panels. Each is placed by the corner at UV (0,0) and the edges along U and V.")]
    public List<Panel> panels = new List<Panel>();
    [Tooltip("Tiles per panel along U. Changing it requires re-baking the weights.")]
    [Min(1)] public int tilesX = 16;
    [Tooltip("Tiles per panel along V. Changing it requires re-baking the weights.")]
    [Min(1)] public int tilesY = 9;

    [Tooltip("Test pattern shown on the panels (one image split across all panels).")]
    public int patternMode = 5;
    [Tooltip("Time fed to the test pattern. Driven by the game time in play mode when Animate is on.")]
    public float patternTime;
    [Tooltip("Advance Pattern Time automatically in play mode.")]
    public bool animate = true;

    [Tooltip("Brightness of the LED light on receivers.")]
    [Min(0f)] public float intensity = 3f;
    [Tooltip("Offset along the surface normal when sampling the volume (in voxels). Reduces light leaking through thin walls.")]
    [Min(0f)] public float normalBias = 0.3f;
    [Tooltip("Read the light volume with a smooth (cubic) filter instead of a linear one. Hides the cell-shaped creases next to LED bars. Costs 8 reads instead of 1 per volume.")]
    public bool smoothVolume = true;
    [Tooltip("How surfaces evaluate the LED light (the fog is not affected).\n\n7: Per-Panel Volumes + Shadow Mask. Each volume is read and multiplied by that panel's visible fraction from a low-resolution mask (only the first three panels that cast shadows are shadowed).\n8: Merged Volume + Shadow Ratio. One merged volume (LED bars included) is read and multiplied by a low-resolution ratio of shadowed to unshadowed light (every panel that casts shadows is shadowed).")]
    public int debugMode = 7;

    [Tooltip("Always on (kept for old scenes). Whether a panel has its own volume and shadow map is set per panel: see Panel.castShadows.")]
    [HideInInspector] public bool shadowed = true;
    [Tooltip("Render the shadow maps every update. Turn off for static scenes after the first update, or to measure the cost without shadows.")]
    public bool renderShadowMaps = true;
    [Tooltip("Also draw skinned meshes into the shadow maps.")]
    public bool skinnedCasters;
    [Tooltip("Resolution of each panel's shadow map. A panel can use its own in Panels > Shadow Map.")]
    public int shadowResolution = 2048;
    [Tooltip("Field of view of each panel's shadow map (degrees).")]
    [Range(60f, 175f)] public float shadowFov = 150f;
    [Tooltip("How far behind the panel its shadow map is drawn from (meters).\n\n0: from the center of the panel. The shadow of an object close to the panel spreads out sharply.\nLarger: the shadows spread less, towards parallel light. Whatever is behind the panel is still left out.")]
    [Min(0f)] public float shadowPullBack;
    [Tooltip("Size of the light used for the penumbra width (meters).")]
    [Min(0f)] public float lightSize = 3.5f;
    [Tooltip("Depth bias of the shadow test (meters).")]
    [Min(0f)] public float shadowBias = 0.03f;
    [Tooltip("Offset along the receiver normal before the shadow test (meters).")]
    [Min(0f)] public float shadowNormalOffset = 0.04f;
    [Tooltip("Flip the shadow map vertically (platform dependent; set by the sample scripts).")]
    public bool shadowFlipY;
    [Tooltip("Samples used to find the average blocker distance.")]
    [Range(1, 32)] public int searchTaps = 12;
    [Tooltip("Samples used to filter the shadow.")]
    [Range(1, 64)] public int filterTaps = 16;
    [Tooltip("Panels darker than this at the receiver skip the shadow test.")]
    [Min(0f)] public float shadowSkipThreshold;
    [Tooltip("Render the screen-space shadow mask automatically for every camera while Receiver Mode is the shadow mask mode.")]
    public bool autoShadowMask = true;
    [Tooltip("Resolution divisor of the screen-space shadow mask.")]
    [Range(1, 4)] public int shadowMaskDownscale = 2;
    [Tooltip("Blur rounds applied to the screen-space shadow mask. Each round doubles the reach, so the grain of the shadow sampling is smoothed out; shadow edges get a little softer.")]
    [Range(1, 3)] public int shadowMaskBlurRounds = 2;
    [Tooltip("Flip the automatically rendered screen-space passes (shadow mask and fog) vertically (platform dependent).")]
    public bool shadowMaskFlipY;

    [Tooltip("Add the LED light fog automatically to every camera. Needs Per-Panel Volumes. Every active area has its own fog: where two volumes overlap it goes over from one to the other with Several Areas > Fade.")]
    public bool fog;
    [Tooltip("Size of the camera-aligned grid (froxels) the fog is computed on: cells across, cells down, slices in depth. The cost of the fog depends on this, not on the screen resolution.\n\nSeveral areas with fog share one grid: the main area's size counts (or that of the next area by Priority, if it has no fog).")]
    public Vector3Int fogFroxelResolution = new Vector3Int(160, 90, 96);
    [Tooltip("Fog density (per meter).")]
    [Min(0f)] public float fogDensity = 0.04f;
    [Tooltip("The fog also dims the light on its way from a panel to the fog (by the distance to the panel), so each part of the fog is lit mostly by the panels near it. Off: a panel lights the fog at any distance as if the air were clear. Surfaces and the LED bars are not affected.")]
    public bool fogAttenuatesLight = true;
    [Tooltip("Maximum distance covered inside the volume, measured from where the view enters it (meters). The distance from the camera to the volume does not count.\n\nSeveral areas with fog: the main area's value counts for all of them (or that of the next area by Priority, if it has no fog), from where the view enters the first volume.")]
    [Min(0.1f)] public float fogMaxDistance = 40f;
    [Tooltip("The point and spot lights of the scene light the fog too (at most 128 of them). They cast no shadows in the fog: their light passes through objects. Directional lights are not included.")]
    public bool fogRegularLights = true;
    [Tooltip("Brightness of the point and spot lights in the fog. 1 matches the light they give to surfaces.")]
    [Min(0f)] public float fogRegularLightIntensity = 1f;
    [Tooltip("Draw the beam of each spot light as a cone and compute its light per screen pixel, so the beam has a clean edge. The cost depends on how much of the screen the beams cover, not on the number of lights. Off: the spot lights go through the fog grid like the point lights (soft, stepped edges).")]
    public bool fogSharpSpotBeams = true;
    [Tooltip("The beams show the shadows of the scene: objects cut dark shafts into them. Only how much of each view ray is lit is counted, at reduced resolution, and multiplied onto the beam. Uses the shadow maps URP draws for the lights, so the light needs shadows enabled and must lie within the shadow distance of the URP asset.")]
    public bool fogBeamShadows = true;
    [Tooltip("Resolution divisor of the pass that counts the lit part of each view ray. 2 is a good default; 4 is cheaper but thin shadows get blocky; 1 is as sharp as the screen.")]
    [Range(1, 4)] public int fogBeamShadowDownscale = 2;
    [Tooltip("The beams show the cookie (gobo) of their light. The cookie is added up along every line of the image once, into a table; a pixel then reads the table 7 times, whatever the light or the camera do. The cookie counts as a grayscale image here. At most 8 different cookies.")]
    public bool fogBeamCookies = true;
    [Tooltip("For comparisons only: draw the beams with a plain ray march of this many steps (shadow map and cookie read at every step) instead. 0: off.")]
    [Range(0, 128)] public int fogBeamReferenceSteps;

    [Tooltip("Matters while several areas are active. The area with the highest priority is the main area: its Receiver Mode and Screen-Space Mask settings count for all of them. With equal priorities the first one in the Hierarchy wins.")]
    public int priority;
    [Tooltip("Matters while several areas are active: the light of each then ends at the faces of its volume. Distance over which the light fades out towards the lower faces (-X, -Y, -Z) of the volume (meters). Let the volumes of two rooms overlap in the passage between them and fade both over the overlap. 0: the light ends at the face, as it should at a wall.")]
    public Vector3 fadeMin;
    [Tooltip("The same for the upper faces (+X, +Y, +Z) of the volume (meters).")]
    public Vector3 fadeMax;
    [Tooltip("The light ends at the faces of the volume while this is the only active area too. Turn it on for every area when areas are switched on and off (one per room): the last one left then does not light the other rooms. Off: a single area also lights what lies outside its volume, with the light at the nearest point of the volume.")]
    public bool alwaysEndAtVolume;

    [Tooltip("Scene view gizmos for the volume, the panels and the shadow maps.")]
    public LedGiGizmoSettings gizmos = new LedGiGizmoSettings();

    private sealed class PanelTargets
    {
        public RenderTexture video;
        public RenderTexture down1;
        public RenderTexture down2;
        public RenderTexture down3;
    }

    private readonly List<PanelTargets> targets = new List<PanelTargets>();
    private RenderTexture tiles;
    private RenderTexture shR;
    private RenderTexture shG;
    private RenderTexture shB;
    private RenderTexture mergedR;  // experiment (receiver mode 8): all panels and the bars in one volume
    private RenderTexture mergedG;
    private RenderTexture mergedB;
    private bool mergedHasBars;
    private CommandBuffer cmd;
    private MaterialPropertyBlock block;

    internal struct MainTextureProperty
    {
        public bool exists;
        public int texture;
        public int st;
        public int color; // the main color (0: the shader has none)
    }

    private enum PanelSourceKind { Pattern, Panel, Material }

    private struct PanelSource
    {
        public Texture image;
        public Vector4 st;
        public MainTextureProperty property;
        public PanelSourceKind kind;
    }

    private static readonly Vector4 IdentityST = new Vector4(1f, 1f, 0f, 0f);
    private readonly Dictionary<Shader, MainTextureProperty> mainTextureProperties = new Dictionary<Shader, MainTextureProperty>();
    private readonly List<Renderer> panelRenderers = new List<Renderer>(MaxPanels);

    // panelsFollowRenderers: a copy of the weights that the GPU can write (WeightBake rewrites the entries of a panel that moved)
    private RenderTexture liveWeights;
    // panelsFollowRenderers: the points every panel gives light from (world space; a position and an area vector each),
    // refreshed for the panels that moved
    private GraphicsBuffer sampleBuffer;
    private Vector3[] samplePositions, sampleAreas;
    private Vector4[] samplePacked;
    private readonly bool[] panelMoved = new bool[MaxPanels];
    private int bakedPanels;          // the panels whose part of liveWeights comes from the baked weights
    private bool bakedPanelsCopied;   // and is there already
    // Panels lit directly (Panel.direct): the tile colors merged level by level, and where those panels are
    private RenderTexture tileLevels;
    private int kTileMerge;
    private int directLevelCount;
    private readonly Vector4[] directLevels = new Vector4[8];
    private readonly Vector4[] directOrigin = new Vector4[MaxPanels];
    private readonly Vector4[] directAxisX = new Vector4[MaxPanels];
    private readonly Vector4[] directAxisY = new Vector4[MaxPanels];
    private readonly Vector4[] directNormal = new Vector4[MaxPanels];
    private readonly bool[] panelDirect = new bool[MaxPanels];
    private bool anyDirect;
    private int kVolumeUpdateDirect;
    // A mesh panel lit directly: the tree of its merged tiles (DirectMesh in the compute shader), in the mesh's own space
    // (its position and rotation taken off, its scale kept). Worked out once: the panel may then be moved and turned
    // with nothing to redo. Only a change of its scale works it out again.
    private GraphicsBuffer nodeBuffer;
    private int nodeRoom, nodeCount;
    private Vector4[] nodePacked;
    private readonly int[] directNodes = new int[MaxPanels];
    private readonly Vector3[][] directSource = new Vector3[MaxPanels][];
    // How large a node of a mesh's tree may look from a voxel. Fine enough that the light is the weights' to within
    // their own rounding (about 0.1 %); the time does not depend on it, as most nodes are held back by their facing.
    private const float MeshDetail = 0.1f;
    private readonly Matrix4x4[] directShape = new Matrix4x4[MaxPanels];
    private readonly Matrix4x4[] directToLocal = new Matrix4x4[MaxPanels];
    private readonly Matrix4x4[] directToWorld = new Matrix4x4[MaxPanels];

    /// <summary>True when the panel's light is worked out every frame from where the panel is, without weights.</summary>
    public bool IsDirect(Panel panel)
    {
        return panelsFollowRenderers && panel.direct && !UsesBakedStatic(panel);
    }

    // What is left of a mesh's transform without its position and its rotation (its scale, and any shear): the tree is
    // worked out again only when this changes.
    private static bool SameShape(Matrix4x4 a, Matrix4x4 b)
    {
        float limit = 1e-4f * Mathf.Max(a.GetColumn(0).magnitude, 1e-6f);
        for (int k = 0; k < 16; k++)
        {
            if (Mathf.Abs(a[k] - b[k]) > limit)
                return false;
        }
        return true;
    }

    // The nodes of one mesh panel, parents before children, from its points. Left out: what the mesh does not cover,
    // and the nodes above the tiles whose points face too far apart to ever stand for them.
    private void AddNode(int level, int x, int y, Vector3[] positions, Vector3[] areas)
    {
        const int perTile = LedGiPanelSamples.PerTile;
        int span = 1 << level;
        int x0 = x * span, y0 = y * span;
        int x1 = Mathf.Min(x0 + span, tilesX), y1 = Mathf.Min(y0 + span, tilesY);
        Vector3 vector = Vector3.zero, middle = Vector3.zero;
        float area = 0f;
        for (int ty = y0; ty < y1; ty++)
        {
            for (int k = (ty * tilesX + x0) * perTile, end = (ty * tilesX + x1) * perTile; k < end; k++)
            {
                float a = areas[k].magnitude;
                vector += areas[k];
                middle += positions[k] * a;
                area += a;
            }
        }
        if (area <= 0f)
            return;
        middle /= area;
        float length = vector.magnitude;
        Vector3 facing = length > 1e-6f * area ? vector / length : Vector3.zero;
        float radius = 0f, cosine = 1f;
        for (int ty = y0; ty < y1; ty++)
        {
            for (int k = (ty * tilesX + x0) * perTile, end = (ty * tilesX + x1) * perTile; k < end; k++)
            {
                float a = areas[k].magnitude;
                if (a <= 0f)
                    continue;
                // the point stands for a piece of the mesh about as wide as the square root of its area
                radius = Mathf.Max(radius, (positions[k] - middle).magnitude + 0.71f * Mathf.Sqrt(a));
                cosine = Mathf.Min(cosine, Vector3.Dot(areas[k], facing) / a);
            }
        }
        // facing a quarter turn apart or more: never merged
        float sine = cosine > 1e-3f ? Mathf.Sqrt(Mathf.Max(1f - cosine * cosine, 0f)) : 2f;
        int at = -1;
        if (level == 0 || sine <= 1f)
        {
            at = nodeCount++;
            nodePacked[at * 3] = new Vector4(middle.x, middle.y, middle.z, radius);
            nodePacked[at * 3 + 1] = new Vector4(vector.x, vector.y, vector.z, area);
        }
        if (level > 0)
        {
            int across = (int)directLevels[level - 1].x, down = (int)directLevels[level - 1].y;
            for (int k = 0; k < 4; k++)
            {
                int cx = x * 2 + (k & 1), cy = y * 2 + (k >> 1);
                if (cx < across && cy < down)
                    AddNode(level - 1, cx, cy, positions, areas);
            }
        }
        if (at >= 0)
            nodePacked[at * 3 + 2] = new Vector4(sine, nodeCount, x, level == 0 ? -(y + 1) : directLevels[level].z + y);
    }

    // The panels lit directly: which they are, and where they are now. Switched either way, a panel is worked out again
    // (its weights, or its tree).
    private void PrepareDirect(CommandBuffer c)
    {
        anyDirect = false;
        for (int i = 0; i < MaxPanels; i++)
        {
            bool direct = i < panels.Count && IsDirect(panels[i]) && liveWeights != null;
            if (direct != panelDirect[i])
            {
                panelDirect[i] = direct;
                panelMoved[i] |= i < panels.Count;
                directSource[i] = null;
            }
            directNormal[i] = Vector4.zero;
            if (!direct)
                continue;
            anyDirect = true;
            Panel p = panels[i];
            bool mesh = HasMeshSamples(p);
            // a curved mesh has no plane to mirror at
            Vector3 n = p.curved && mesh ? Vector3.zero : p.normal.normalized;
            directOrigin[i] = p.origin;
            if (mesh)
            {
                Transform t = p.Anchor;
                Matrix4x4 m = t.localToWorldMatrix;
                Matrix4x4 toLocal = Matrix4x4.TRS(m.GetColumn(3), t.rotation, Vector3.one).inverse;
                Matrix4x4 shape = toLocal * m;
                if (directSource[i] != p.samplePositions || !SameShape(shape, directShape[i]))
                {
                    // its points and its tree, in its own space: once, or when the mesh was read again or scaled
                    directSource[i] = p.samplePositions;
                    directShape[i] = shape;
                    int perPanel = tilesX * tilesY * LedGiPanelSamples.PerTile;
                    LedGiPanelSamples.ToWorld(shape, p.samplePositions, p.sampleAreas, samplePositions, sampleAreas, 0);
                    for (int k = 0; k < perPanel; k++)
                    {
                        samplePacked[k * 2] = samplePositions[k];
                        samplePacked[k * 2 + 1] = sampleAreas[k];
                    }
                    sampleBuffer.SetData(samplePacked, 0, i * perPanel * 2, perPanel * 2);
                    nodeCount = 0;
                    AddNode(directLevelCount - 1, 0, 0, samplePositions, sampleAreas);
                    directNodes[i] = nodeCount;
                    nodeBuffer.SetData(nodePacked, 0, i * nodeRoom * 3, nodeCount * 3);
                }
                directToLocal[i] = toLocal;
                directToWorld[i] = Matrix4x4.Rotate(t.rotation);
                directOrigin[i].w = directNodes[i];
            }
            directAxisX[i] = new Vector4(p.axisX.x, p.axisX.y, p.axisX.z, p.axisX.magnitude);
            directAxisY[i] = new Vector4(p.axisY.x, p.axisY.y, p.axisY.z, p.axisY.magnitude);
            directNormal[i] = new Vector4(n.x, n.y, n.z, mesh ? 2f : 1f);
        }
        c.SetComputeVectorArrayParam(compute, "_DirectOrigin", directOrigin);
        c.SetComputeVectorArrayParam(compute, "_DirectAxisX", directAxisX);
        c.SetComputeVectorArrayParam(compute, "_DirectAxisY", directAxisY);
        c.SetComputeVectorArrayParam(compute, "_DirectNormal", directNormal);
        c.SetComputeVectorArrayParam(compute, "_DirectLevels", directLevels);
        c.SetComputeIntParam(compute, "_DirectLevelCount", directLevelCount);
        c.SetComputeIntParam(compute, "_DirectNodeCount", nodeRoom);
        c.SetComputeMatrixArrayParam(compute, "_DirectToLocal", directToLocal);
        c.SetComputeMatrixArrayParam(compute, "_DirectToWorld", directToWorld);
        c.SetComputeFloatParam(compute, "_DirectDetail", movingPanelDetail);
        c.SetComputeFloatParam(compute, "_DirectMeshDetail", MeshDetail);
    }
    [System.NonSerialized] private bool gridFrozen;
    private RenderTexture shadowMaps;
    // For the fog: the shadow maps made smaller, as the mean distance and the mean squared distance, with mip levels.
    // One filtered read of it gives a soft shadow of any width (see FogPanelVisibility in LedGi.compute).
    private RenderTexture shadowMoments;
    private const int ShadowMomentSize = 512;
    // The fog's shadows are filtered for a light this much smaller than lightSize: soft enough that the shadows of thin
    // objects do not break up into cells, sharp enough that the shafts of light between larger objects stay visible.
    private const float FogShadowLightScale = 0.2f;
    private RenderTexture fogDepth;
    private RenderTexture froxelScatter;    // froxel fog: scattered light and extinction per cell
    private RenderTexture froxelAdd;        // the same, while several areas add to the grid one after another
    private RenderTexture froxelIntegrated; // froxel fog: accumulated along the view direction
    private Vector4 froxelParams;
    private const float FroxelExponent = 1.5f; // slice distribution: thinner slices near the camera
    // pass indices of Hidden/LedGi/Fog
    private const int BlurPass = 0;
    private const int MaskPass = 1;
    private const int RatioPass = 2;
    public const int FroxelCompositePass = 3;
    public const int SpotBeamPass = 4;
    public const int BeamRatioPass = 5;
    public const int BeamRatioResolvePass = 6;
    private const int OthersLightPass = 7;
    private const int OthersRatioPass = 8;
    private RenderTexture maskDepth;
    private RenderTexture maskA;
    private RenderTexture maskB;
    // Several areas: the light of all the others with and without shadows, and the ratio of the two
    private RenderTexture othersLit;
    private RenderTexture othersFull;
    private RenderTexture othersMask;
    private Material depthMaterial;
    private Material fogMaterial;
    private readonly Matrix4x4[] shadowVP = new Matrix4x4[MaxPanels];
    // Part of its slice each slot's shadow map fills (xy: scale of the uv, zw: largest uv inside it). A panel with a smaller map draws into a corner.
    private readonly Vector4[] shadowRects = new Vector4[MaxPanels];
    // The same for the copy the fog reads (x: source pixels per pixel along one side)
    private readonly Vector4[] momentRects = new Vector4[MaxPanels];
    private readonly Vector4[] panelPlanes = new Vector4[MaxPanels];
    private readonly Vector4[] fogPanelOrigins = new Vector4[MaxPanels];
    private readonly Vector4[] fogPanelAxesX = new Vector4[MaxPanels];
    private readonly Vector4[] fogPanelAxesY = new Vector4[MaxPanels];
    public const int MaxFogLights = 128; // FOG_MAX_LIGHTS in LedGi.compute
    private readonly Vector4[] fogLightPositions = new Vector4[MaxFogLights];
    private readonly Vector4[] fogLightColors = new Vector4[MaxFogLights];
    private readonly Vector4[] fogLightDirections = new Vector4[MaxFogLights];
    private readonly LedGiBeams beams = new LedGiBeams(); // spot lights drawn as cones
    private readonly Texture[] beamCookies = new Texture[MaxFogLights];
    private readonly Dictionary<Texture, RenderTexture> beamTables = new Dictionary<Texture, RenderTexture>(); // per cookie image
    private readonly List<Texture> deadCookies = new List<Texture>();
    private const int MaxBeamTables = 8;
    // size of a cookie table: places along a line, offsets of a line from the center, directions of a line (0 .. pi, both ends)
    private const int BeamTablePlaces = 128, BeamTableOffsets = 128, BeamTableDirections = 257;
    private static Light[] sceneLights = Array.Empty<Light>(); // the same for every area
    private static float sceneLightsTime = float.MinValue;
    public const int MaxPanels = 16; // LEDGI_MAX_PANELS in LedGiLighting.hlsl, FOG_MAX_PANELS in LedGi.compute
    // Volume slots. Each panel that casts shadows has a slot of its own (a volume and a shadow map). Every other panel
    // is summed into the shared slot after them, without a shadow map. slotOrder lists the panels slot by slot (the entries).
    // The shared slot has two volumes, so that the light of its panels can still be cut off behind each of them:
    // one with every panel on both sides (read in front of all of them), one with each panel left out of the voxels
    // behind it (read behind any of them). See LedGiFlatBehind in LedGiLighting.hlsl.
    private readonly int[] slotOrder = new int[MaxPanels];
    private readonly Vector4[] panelSlots = new Vector4[MaxPanels]; // x: slot of each panel
    private readonly Vector4[] slotRanges = new Vector4[MaxPanels]; // x: first entry of each slot, y: one past its last
    private int shadowSlots;
    private int volumeSlots = 1;
    private int slotSignature = -1;
    private readonly LedGiVoxelGrid grid = new LedGiVoxelGrid();
    // Not kept across a script reload: the grid itself is not, so it has to be built again.
    [System.NonSerialized] private int gridSignature;
    [System.NonSerialized] private bool gridBuilt;
    private static readonly int[] scratchOrder = new int[MaxPanels];
    private static readonly Vector4[] scratchSlots = new Vector4[MaxPanels];
    private static readonly Vector4[] scratchRanges = new Vector4[MaxPanels];
    private readonly Vector4[] updatePlanes = new Vector4[MaxPanels];  // per panel: plane (volume update)
    private readonly Vector4[] flatPlanes = new Vector4[MaxPanels];    // per shared panel: plane
    private readonly Vector4[] flatOrigins = new Vector4[MaxPanels];   // xyz: corner at UV (0,0), w: how close to the plane the read position is moved (m)
    private readonly Vector4[] flatAxesX = new Vector4[MaxPanels];     // xyz: direction of the edge along U, w: its length
    private readonly Vector4[] flatAxesY = new Vector4[MaxPanels];
    private readonly Vector4[] flatMargins = new Vector4[MaxPanels];   // x: how far around the rectangle the read position is moved (m)
    private const float FlatMarginFraction = 0.3f;                     // of the panel's shorter side
    private int flatCount;
    private float flatMargin;
    private readonly List<Renderer> casters = new List<Renderer>();
    private readonly Vector3[] frustumCorners = new Vector3[4];

    /// <summary>
    /// Set to false while a script renders the shadow mask and the fog by itself
    /// (RenderShadowMask / RenderFog), so the automatic per-camera passes do not run twice.
    /// </summary>
    public static bool AutoCameraPasses = true;

    // Screen-space targets rendered automatically, one set per camera (the game view and the scene view differ in size).
    private sealed class CameraTargets
    {
        public RenderTexture maskDepth;
        public RenderTexture maskA;
        public RenderTexture maskB;
        public RenderTexture othersLit;
        public RenderTexture othersFull;
        public RenderTexture othersMask;
        public RenderTexture fogDepth;
        public RenderTexture froxelScatter;
        public RenderTexture froxelAdd;
        public RenderTexture froxelIntegrated;
    }

    // Not the main area: its shadow maps are drawn when a camera sees its volume, not at every update.
    private bool shadowMapsStale;
    private bool shadowMapsDrawn;
    private bool shadowMomentsStale; // the copy for the fog is made when a camera sees this area's fog
    private LedGiBars sharedBars;    // the bars that are part of the light this area shares
    private readonly Plane[] cameraPlanes = new Plane[6];

    /// <summary>Number of areas that can light the scene together.</summary>
    public const int MaxAreas = LedGiAreas.MaxAreas;

    /// <summary>The area whose Receiver Mode and Screen-Space Mask settings count for all of them (see priority). Null: no area is active and ready.</summary>
    public static LedGiArea MainArea => LedGiAreas.Main;

    /// <summary>The areas that light the scene together, the main area first (at most MaxAreas).</summary>
    public static IReadOnlyList<LedGiArea> LitAreas => LedGiAreas.Lit;

    /// <summary>The area an object belongs to: a parent, else the one whose volume it lies in, else the first one of the scene.</summary>
    public static LedGiArea AreaOf(Component component)
    {
        return LedGiAreas.Nearest(component);
    }

    private readonly Dictionary<Camera, CameraTargets> cameraTargets = new Dictionary<Camera, CameraTargets>();
    private readonly List<Camera> deadCameras = new List<Camera>();
    private LedGiFogCompositePass fogPass;

    private int PanelSlots => volumeSlots;
    private bool Adaptive => voxelLayout == VoxelLayout.DenserNearPanels;

    /// <summary>
    /// Number of voxels along each axis. With uniform voxels this is volumeResolution. With voxels denser near the
    /// panels, volumeResolution is the base grid and the smaller voxels near the panels come on top.
    /// </summary>
    public Vector3Int VoxelResolution => Adaptive ? Grid.Resolution : volumeResolution;

    /// <summary>Where the voxels lie (rebuilt when the layout, the volume or a panel changes).</summary>
    public LedGiVoxelGrid Grid
    {
        get
        {
            int signature = GridSignature();
            // While the panels follow their renderers the voxels stay put: a grid that moved with a panel would need
            // every panel's weights again, and its voxel count could change.
            if (!gridBuilt || (signature != gridSignature && !gridFrozen))
            {
                grid.Build(volumeMin, volumeSize, volumeResolution, Adaptive, panels, panelVoxelDensity, panelVoxelRange);
                gridSignature = signature;
                gridBuilt = true;
            }
            return grid;
        }
    }

    /// <summary>False when the voxels have moved since the weights were baked (the light is then computed for the old positions).</summary>
    public bool GridMatchesBake => Grid.Hash == bakedGridHash;

    /// <summary>
    /// Records that the weights now match the current voxel positions, and that they hold no shadows of static objects
    /// (see MarkStaticBaked). Called by the bake.
    /// </summary>
    public void MarkGridBaked()
    {
        bakedGridHash = Grid.Hash;
        foreach (Panel panel in panels)
            panel.bakedPanel = 0;
        bakedOccluders.Clear();
        bakedOccluderHash = 0;
        bakedOccluderSet = null;
    }

    /// <summary>
    /// Records that the weights of the panels with bakeStatic hold the shadows of these objects. Their shadow maps leave
    /// the objects out from now on. Called by the bake, after MarkGridBaked.
    /// </summary>
    public void MarkStaticBaked(List<Renderer> occluders, int hash)
    {
        for (int i = 0; i < panels.Count; i++)
            panels[i].bakedPanel = panels[i].bakeStatic ? i + 1 : 0;
        bakedOccluders = new List<Renderer>(occluders);
        bakedOccluderHash = hash;
        bakedOccluderSet = null;
    }

    /// <summary>State of the static objects when their shadows were baked (0: no shadows baked).</summary>
    public int BakedOccluderHash => bakedOccluderHash;

    /// <summary>
    /// True when the light of the panel comes with the baked shadows of the static objects. While the panels follow their
    /// renderers this panel keeps its baked weights, unless they no longer fit the area.
    /// </summary>
    public bool UsesBakedStatic(Panel panel)
    {
        return panel.bakedPanel > 0 && panel.bakedPanel <= panels.Count && panels[panel.bakedPanel - 1] == panel
            && (!panelsFollowRenderers || BakedWeightsFit);
    }

    /// <summary>The weights texture was baked for this number of panels, tiles and voxels.</summary>
    public bool BakedWeightsFit
    {
        get
        {
            if (weights == null || weights.format != TextureFormat.RGBAHalf)
                return false;
            int columns = Mathf.Max(weightColumns, 1);
            Vector3Int n = VoxelResolution;
            return weights.width == TileCount * columns && weights.height == (n.x * n.y * n.z + columns - 1) / columns && GridMatchesBake;
        }
    }

    // Which panels use their baked weights while the others follow their renderers, as one number.
    private int BakedPanels()
    {
        int mask = 0;
        for (int i = 0; i < panels.Count && i < MaxPanels && panelsFollowRenderers; i++)
            mask |= UsesBakedStatic(panels[i]) ? 1 << i : 0;
        return mask;
    }

    private int GridSignature()
    {
        int hash = Adaptive ? 1 : 0;
        hash = unchecked(hash * 31 + volumeMin.GetHashCode());
        hash = unchecked(hash * 31 + volumeSize.GetHashCode());
        hash = unchecked(hash * 31 + volumeResolution.GetHashCode());
        if (!Adaptive)
            return hash;
        hash = unchecked(hash * 31 + panelVoxelDensity.GetHashCode());
        hash = unchecked(hash * 31 + panelVoxelRange.GetHashCode());
        for (int i = 0; i < panels.Count && i < MaxPanels; i++)
        {
            Panel p = panels[i];
            hash = unchecked(hash * 31 + p.origin.GetHashCode());
            hash = unchecked(hash * 31 + p.axisX.GetHashCode());
            hash = unchecked(hash * 31 + p.axisY.GetHashCode());
            hash = unchecked(hash * 31 + p.normal.GetHashCode());
            hash = unchecked(hash * 31 + p.voxelDetail.GetHashCode());
        }
        return hash;
    }

    // The voxel positions, for the compute shader (the volume update and the fog).
    private void SetGridParams(CommandBuffer c)
    {
        LedGiVoxelGrid g = Grid;
        c.SetComputeVectorArrayParam(compute, "_VoxelCenters", g.centers);
        c.SetComputeVectorArrayParam(compute, "_Warp", g.warp);
        c.SetComputeVectorParam(compute, "_WarpParams", new Vector4(g.Adaptive ? 1f : 0f, 0f, 0f, 0f));
    }
    /// <summary>Number of panels that cast shadows (each has a volume and a shadow map of its own).</summary>
    public int ShadowSlots => shadowSlots;

    /// <summary>Number of volumes the current panels need: one per panel that casts shadows, plus two shared by all the others.</summary>
    public int CountVolumeSlots()
    {
        return BuildSlots(scratchOrder, scratchSlots, scratchRanges, out _);
    }

    // Changes whenever the slots have to be assigned again: a panel added, removed, moved or switched between casting and not.
    private int SlotSignature()
    {
        int hash = panels.Count;
        for (int i = 0; i < panels.Count && i < MaxPanels; i++)
        {
            Panel p = panels[i];
            hash = unchecked(hash * 31 + (p.CastsShadows ? 1 : 0));
            hash = unchecked(hash * 31 + p.shadowResolution);
            hash = unchecked(hash * 31 + (p.curved ? 1 : 0));
            hash = unchecked(hash * 31 + p.origin.GetHashCode());
            hash = unchecked(hash * 31 + p.normal.GetHashCode());
        }
        return hash;
    }

    private int BuildSlots(int[] order, Vector4[] slotOf, Vector4[] ranges, out int shadowCount)
    {
        int count = Mathf.Min(panels.Count, MaxPanels);
        int slots = 0, entries = 0;
        for (int i = 0; i < count; i++)
        {
            if (!panels[i].CastsShadows)
                continue;
            slotOf[i] = new Vector4(slots, 0f, 0f, 0f);
            ranges[slots++] = new Vector4(entries, entries + 1, 0f, 0f);
            order[entries++] = i;
        }
        shadowCount = slots;
        int firstShared = entries;
        for (int i = 0; i < count; i++)
        {
            if (panels[i].CastsShadows)
                continue;
            slotOf[i] = new Vector4(slots, 0f, 0f, 0f);
            order[entries++] = i;
        }
        int volumes = slots;
        if (entries > firstShared)
        {
            ranges[slots++] = new Vector4(firstShared, entries, 0f, 0f);
            volumes = slots + 1; // the shared slot has two volumes
        }
        for (int i = slots; i < MaxPanels; i++)
            ranges[i] = Vector4.zero;
        return Mathf.Max(volumes, 1);
    }

    /// <summary>Resolution of a panel's shadow map: its own, or the area's when it has none.</summary>
    public int ShadowResolutionOf(Panel panel)
    {
        return panel.shadowResolution > 0 ? panel.shadowResolution : shadowResolution;
    }

    /// <summary>Side of the shadow map array: the largest map of the panels that cast shadows (0 when none does).</summary>
    public int ShadowArraySize()
    {
        int size = 0;
        for (int i = 0; i < panels.Count && i < MaxPanels; i++)
        {
            if (panels[i].CastsShadows)
                size = Mathf.Max(size, ShadowResolutionOf(panels[i]));
        }
        return size;
    }

    // True when some panel has no shadow map (flat or curved): those share one slot.
    private bool HasSharedSlot
    {
        get
        {
            for (int i = 0; i < panels.Count && i < MaxPanels; i++)
            {
                if (!panels[i].CastsShadows)
                    return true;
            }
            return false;
        }
    }

    private void AssignSlots()
    {
        volumeSlots = BuildSlots(slotOrder, panelSlots, slotRanges, out shadowSlots);
        slotSignature = SlotSignature();
    }

    // Size of one voxel at a panel, measured along the panel's normal (m). With voxels denser near the panels this is
    // the largest of the voxels the panel touches.
    private float CellExtent(Panel p, Vector3 n)
    {
        Vector3 cell = new Vector3(volumeSize.x / volumeResolution.x, volumeSize.y / volumeResolution.y, volumeSize.z / volumeResolution.z);
        if (Adaptive)
        {
            LedGiVoxelGrid g = Grid;
            for (int axis = 0; axis < 3; axis++)
            {
                LedGiVoxelGrid.PanelSpan(p, axis, out float lo, out float hi);
                cell[axis] = g.MaxCellIn(axis, lo, hi);
            }
        }
        return Mathf.Abs(n.x) * cell.x + Mathf.Abs(n.y) * cell.y + Mathf.Abs(n.z) * cell.z;
    }

    // The planes and the rectangles used to cut the light of the shared panels off behind them.
    private void UpdateFlatPanels()
    {
        int count = Mathf.Min(panels.Count, MaxPanels);
        flatCount = 0;
        flatMargin = 0f;
        for (int i = 0; i < MaxPanels; i++)
        {
            updatePlanes[i] = Vector4.zero;
            flatMargins[i] = Vector4.zero;
        }
        for (int i = 0; i < count; i++)
        {
            Panel p = panels[i];
            if (p.CastsShadows)
                continue;
            if (p.curved)
            {
                // No plane to cut the light at: each point of the panel only lights what is in front of it (see WeightBake).
                updatePlanes[i] = new Vector4(0f, 0f, 0f, 1f);
                continue;
            }
            FlatPanel(p, out flatPlanes[flatCount], out flatOrigins[flatCount], out flatAxesX[flatCount], out flatAxesY[flatCount], out float margin);
            flatMargins[flatCount] = new Vector4(margin, 0f, 0f, 0f);
            flatMargin = Mathf.Max(flatMargin, margin);
            updatePlanes[i] = flatPlanes[flatCount];
            flatCount++;
        }
    }

    private void FlatPanel(Panel p, out Vector4 plane, out Vector4 origin, out Vector4 axisX, out Vector4 axisY, out float margin)
    {
        Vector3 n = p.normal.normalized;
        float extent = CellExtent(p, n);
        // The second shared volume changes across the whole plane of a panel, not only inside its rectangle, and the
        // panel's light reaches along the plane about as far as the panel is large. So the read position is moved
        // within a distance of the rectangle that follows the panel's size (and is never less than one voxel), not
        // the voxel size alone: with small voxels the light would otherwise leak behind the plane beside the panel.
        margin = Mathf.Max(extent, FlatMarginFraction * Mathf.Min(p.axisX.magnitude, p.axisY.magnitude));
        plane = new Vector4(n.x, n.y, n.z, -Vector3.Dot(n, p.origin));
        Vector3 dirX = p.axisX.normalized, dirY = p.axisY.normalized;
        // one cell is enough for every voxel of a linear read to lie on one side of the plane
        origin = new Vector4(p.origin.x, p.origin.y, p.origin.z, extent);
        axisX = new Vector4(dirX.x, dirX.y, dirX.z, p.axisX.magnitude);
        axisY = new Vector4(dirY.x, dirY.y, dirY.z, p.axisY.magnitude);
    }
    private int kPattern;
    private int kImage;
    private int kDownsample;
    private int kTileAverage;
    private int kVolumeUpdate;
    private int kVolumeMerge;
    private int kVolumeShare;
    private int kFogInject;
    private int kWeightBake;
    private int kShadowMoments;
    private int kFogIntegrate;
    private int kBeamLineTable;

    public RenderTexture Tiles => tiles;
    public RenderTexture ShadowMaps => shadowMaps;
    public int VolumeSlots => PanelSlots;

    /// <summary>Releases and re-creates all GPU resources. Call after changing the resolution, the tile counts, the panels or the shadow settings.</summary>
    public void Rebuild()
    {
        Release();
        Allocate();
        UpdateNow();
    }

#if UNITY_EDITOR
    private readonly LedGiGizmoReadback gizmoReadback = new LedGiGizmoReadback();
    private Vector3[] gizmoPositions, gizmoAreas;

    private void OnDrawGizmos()
    {
        if (!gizmos.onlyWhenSelected)
            DrawGizmos();
    }

    private void OnDrawGizmosSelected()
    {
        if (gizmos.onlyWhenSelected)
            DrawGizmos();
    }

    private void DrawGizmos()
    {
        bool wantVoxels = gizmos.voxels != LedGiGizmoSettings.VoxelMode.Off && gizmos.voxelIrradiance;
        if (Ready && (gizmos.tileColors || wantVoxels))
            gizmoReadback.Request(tiles, shR, shG, shB, VoxelResolution, PanelSlots, wantVoxels);
        LedGiGizmos.DrawVolume(volumeMin, volumeSize, VoxelResolution, gizmos, Ready ? gizmoReadback.Voxels : null, intensity, Grid);
        for (int i = 0; i < panels.Count; i++)
        {
            Panel p = panels[i];
            if (HasMeshSamples(p))
            {
                // a mesh that is not a plain rectangle: drawn on its surface
                int perPanel = tilesX * tilesY * LedGiPanelSamples.PerTile;
                if (gizmoPositions == null || gizmoPositions.Length != perPanel)
                {
                    gizmoPositions = new Vector3[perPanel];
                    gizmoAreas = new Vector3[perPanel];
                }
                PanelSamples(p, gizmoPositions, gizmoAreas, 0);
                LedGiGizmos.DrawMeshPanel(gizmoPositions, gizmoAreas, tilesX, tilesY, gizmos,
                    Ready ? gizmoReadback.Tiles : null, gizmoReadback.TilesWidth, i * tilesX, "Panel " + i);
            }
            else if (!p.curved)
            {
                LedGiGizmos.DrawPanel(p.origin, p.axisX, p.axisY, p.normal, tilesX, tilesY, gizmos,
                    Ready ? gizmoReadback.Tiles : null, gizmoReadback.TilesWidth, i * tilesX, "Panel " + i);
            }
            if (gizmos.shadowFrustum && p.CastsShadows)
                LedGiGizmos.DrawShadowFrustum(p.origin, p.axisX, p.axisY, p.normal, shadowFov, 3f, Mathf.Max(shadowPullBack, 0f));
        }
        if (gizmos.volumeBounds && LedGiAreas.Lit.Count > 1 && (fadeMin != Vector3.zero || fadeMax != Vector3.zero))
            LedGiGizmos.DrawFade(volumeMin, volumeSize, fadeMin, fadeMax);
    }
#endif

    /// <summary>The weights in use: the baked ones, or those worked out on the GPU (panelsFollowRenderers). Null before the first update.</summary>
    public Texture CurrentWeights => liveWeights != null ? liveWeights : weights;

    public bool Ready => compute != null && (weights != null || panelsFollowRenderers) && tiles != null && targets.Count == panels.Count && panels.Count <= MaxPanels && WeightsMatch;
    public int TileCount => tilesX * tilesY * panels.Count;
    /// <summary>False when the panels, the tile counts or the volume resolution changed since the bake.</summary>
    public bool WeightsMatch
    {
        get
        {
            int columns = Mathf.Max(weightColumns, 1);
            int voxels = VoxelResolution.x * VoxelResolution.y * VoxelResolution.z;
            // Following the renderers, the weights are worked out on the GPU: no baked texture is needed, only a size that fits.
            if (panelsFollowRenderers)
                return TileCount > 0 && TileCount * columns <= SystemInfo.maxTextureSize && (voxels + columns - 1) / columns <= SystemInfo.maxTextureSize;
            return weights != null && weights.width == TileCount * columns && weights.height == (voxels + columns - 1) / columns;
        }
    }

    /// <summary>
    /// Lowers weightColumns when one row of the weights would be wider than a texture can be (many tiles). Returns false
    /// when the weights do not fit into one texture at all. The weights have to be baked again after a change.
    /// </summary>
    public bool FitWeightColumns()
    {
        int limit = Mathf.Min(SystemInfo.maxTextureSize, 16384); // also the limit on other devices the bake may run on
        if (TileCount == 0)
            return true;
        if (TileCount * Mathf.Max(weightColumns, 1) > limit)
            weightColumns = Mathf.Max(limit / TileCount, 1);
        Vector3Int n = VoxelResolution;
        return TileCount <= limit && (n.x * n.y * n.z + weightColumns - 1) / weightColumns <= limit;
    }

    private void OnEnable()
    {
        Normalize();
        LedGiAreas.Add(this);
        Allocate();
        UpdateNow();
        RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
    }

    private void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
        LedGiAreas.Remove(this);
        Release();
#if UNITY_EDITOR
        gizmoReadback.Clear();
#endif
    }

    private void Update()
    {
        if (animate && Application.isPlaying)
            patternTime = Time.time;
        UpdateNow();
    }

    // Only receiver modes 7 and 8 are left, and both need per-panel volumes.
    // Also keeps every value in its valid range, whichever way it was set (inspector, debug inspector, script, hand-edited scene).
    private void Normalize()
    {
        shadowed = true;
        if (debugMode != 8)
            debugMode = 7;

        weightColumns = Mathf.Max(weightColumns, 1);
        movingPanelDetail = Mathf.Clamp(LedGiLimits.Finite(movingPanelDetail, 0.35f), 0.1f, 1f);
        volumeMin = LedGiLimits.Finite(volumeMin);
        volumeSize = LedGiLimits.Size(volumeSize);
        volumeResolution = LedGiLimits.Resolution(volumeResolution);
        if (voxelLayout != VoxelLayout.DenserNearPanels)
            voxelLayout = VoxelLayout.Uniform;
        panelVoxelDensity = Mathf.Clamp(LedGiLimits.Finite(panelVoxelDensity, 3f), 1f, 16f);
        panelVoxelRange = LedGiLimits.AtLeast(panelVoxelRange, 0.1f, 2f);
        tilesX = Mathf.Clamp(tilesX, 1, LedGiLimits.MaxTiles);
        tilesY = Mathf.Clamp(tilesY, 1, LedGiLimits.MaxTiles);

        patternMode = Mathf.Clamp(patternMode, 0, 6);
        patternTime = LedGiLimits.Finite(patternTime, 0f);
        foreach (Panel panel in panels)
        {
            if (panel == null)
                continue;
            panel.brightness = Mathf.Clamp01(LedGiLimits.Finite(panel.brightness, 1f));
            panel.voxelDetail = Mathf.Clamp01(LedGiLimits.Finite(panel.voxelDetail, 1f));
            panel.shadowResolution = panel.shadowResolution <= 0 ? 0 : Mathf.Clamp(Mathf.ClosestPowerOfTwo(panel.shadowResolution), 512, 4096);
        }
        intensity = LedGiLimits.AtLeast(intensity, 0f, 0f);
        normalBias = LedGiLimits.AtLeast(normalBias, 0f, 0f);

        shadowResolution = Mathf.Clamp(Mathf.ClosestPowerOfTwo(Mathf.Max(shadowResolution, 1)), 512, 4096);
        shadowFov = Mathf.Clamp(LedGiLimits.Finite(shadowFov, 150f), 60f, 175f);
        shadowPullBack = LedGiLimits.AtLeast(shadowPullBack, 0f, 0f);
        lightSize = LedGiLimits.AtLeast(lightSize, 0f, 0f);
        shadowBias = LedGiLimits.AtLeast(shadowBias, 0f, 0f);
        shadowNormalOffset = LedGiLimits.AtLeast(shadowNormalOffset, 0f, 0f);
        searchTaps = Mathf.Clamp(searchTaps, 1, 32);
        filterTaps = Mathf.Clamp(filterTaps, 1, 64);
        shadowSkipThreshold = LedGiLimits.AtLeast(shadowSkipThreshold, 0f, 0f);
        shadowMaskDownscale = Mathf.Clamp(shadowMaskDownscale, 1, 4);
        shadowMaskBlurRounds = Mathf.Clamp(shadowMaskBlurRounds, 1, 3);

        fadeMin = Vector3.Max(Vector3.Min(LedGiLimits.Finite(fadeMin), volumeSize), Vector3.zero);
        fadeMax = Vector3.Max(Vector3.Min(LedGiLimits.Finite(fadeMax), volumeSize), Vector3.zero);

        fogFroxelResolution = LedGiLimits.Clamp(fogFroxelResolution, 8, 512);
        fogDensity = LedGiLimits.AtLeast(fogDensity, 0f, 0f);
        fogMaxDistance = LedGiLimits.AtLeast(fogMaxDistance, 0.1f, 40f);
        fogRegularLightIntensity = LedGiLimits.AtLeast(fogRegularLightIntensity, 0f, 1f);
        fogBeamShadowDownscale = Mathf.Clamp(fogBeamShadowDownscale, 1, 4);
        fogBeamReferenceSteps = Mathf.Clamp(fogBeamReferenceSteps, 0, 128);
    }

    private void OnValidate()
    {
        bakedOccluderSet = null; // an undo may have brought back another bake
        Normalize();
    }

#if UNITY_EDITOR
    // Add Component, and Reset in the component's menu: the package's compute shader, a volume of 12 x 6 x 8 m around
    // the object and panels that follow their renderers, so that the first panel lights the scene without a bake.
    private void Reset()
    {
        compute = LedGiPackage.LoadCompute();
        panelsFollowRenderers = true;
        volumeSize = new Vector3(12f, 6f, 8f);
        volumeMin = transform.position - new Vector3(volumeSize.x * 0.5f, 0f, volumeSize.z * 0.5f);
        volumeResolution = new Vector3Int(24, 12, 16);
        if (isActiveAndEnabled)
            Rebuild();
    }
#endif

    private static readonly int ShadowMaskId = Shader.PropertyToID("_LedGiShadowMask");

    /// <summary>
    /// Renders the screen-space shadow mask (Receiver Mode 7) and marches the fog for the camera that is about to render.
    /// Both only need the scene depth, so they run before the camera; the fog is added to the camera color by a render pass.
    /// </summary>
    private void OnBeginCameraRendering(ScriptableRenderContext context, Camera cam)
    {
        if (!Ready || !LedGiAreas.DrivesGlobals(this))
            return;
        // A texture nobody has set reads as gray, which would halve the light: no mask means no shadows.
        if (Shader.GetGlobalTexture(ShadowMaskId) == null)
            Shader.SetGlobalTexture(ShadowMaskId, Texture2D.whiteTexture);
        if (!AutoCameraPasses || shadowMaps == null)
            return;
        bool handled = cam.cameraType == CameraType.Game || cam.cameraType == CameraType.SceneView;
        if (LedGiAreas.Lit.Count > 1 && (autoShadowMask || !handled))
            Shader.SetGlobalVector("_LedGiAreasMaskParams", Vector4.zero); // the mask of another camera
        if (!handled)
            return;
        // Needed without shadows too: in mode 8 the mask is also what cuts each panel's light behind the panel.
        bool wantMask = autoShadowMask && (debugMode == 7 || debugMode == 8);
        bool wantFog = AnyFog();
        int width = cam.pixelWidth, height = cam.pixelHeight;
        if ((!wantMask && !wantFog) || width < 8 || height < 8)
            return;

        if (!cameraTargets.TryGetValue(cam, out CameraTargets own))
        {
            PurgeCameraTargets(false);
            own = new CameraTargets();
            cameraTargets.Add(cam, own);
        }
        // AppendShadowMask / AppendFogFroxels work on the mask* / fog* / froxel* fields, so swap this camera's set in and out.
        RenderTexture keepMaskDepth = maskDepth, keepMaskA = maskA, keepMaskB = maskB;
        RenderTexture keepFogDepth = fogDepth;
        maskDepth = own.maskDepth;
        maskA = own.maskA;
        maskB = own.maskB;
        RenderTexture keepLit = othersLit, keepFull = othersFull, keepOthers = othersMask;
        othersLit = own.othersLit;
        othersFull = own.othersFull;
        othersMask = own.othersMask;
        fogDepth = own.fogDepth;
        RenderTexture keepFroxelScatter = froxelScatter, keepFroxelAdd = froxelAdd, keepFroxelIntegrated = froxelIntegrated;
        froxelScatter = own.froxelScatter;
        froxelAdd = own.froxelAdd;
        froxelIntegrated = own.froxelIntegrated;

        cmd.Clear();
        if (wantMask)
            AppendShadowMask(cmd, cam, width, height, Mathf.Max(shadowMaskDownscale, 1), true, shadowMaskFlipY);
        RenderTexture compositeDepth = null;
        if (wantFog)
        {
            // The shadow mask has just drawn the same depth, so the fog does not draw it again.
            compositeDepth = wantMask ? maskDepth : null;
            wantFog = AppendFogFroxels(cmd, cam, width, height, ref compositeDepth, shadowMaskFlipY, true);
        }
        Graphics.ExecuteCommandBuffer(cmd);

        if (wantFog)
        {
            if (fogPass == null)
                fogPass = new LedGiFogCompositePass();
            fogPass.Setup(fogMaterial, froxelIntegrated, froxelParams, compositeDepth);
            fogPass.SetupBeams(fogBeams);
            cam.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(fogPass);
        }
        own.froxelScatter = froxelScatter;
        own.froxelAdd = froxelAdd;
        own.froxelIntegrated = froxelIntegrated;
        froxelScatter = keepFroxelScatter;
        froxelAdd = keepFroxelAdd;
        froxelIntegrated = keepFroxelIntegrated;

        own.maskDepth = maskDepth;
        own.maskA = maskA;
        own.maskB = maskB;
        own.othersLit = othersLit;
        own.othersFull = othersFull;
        own.othersMask = othersMask;
        othersLit = keepLit;
        othersFull = keepFull;
        othersMask = keepOthers;
        own.fogDepth = fogDepth;
        maskDepth = keepMaskDepth;
        maskA = keepMaskA;
        maskB = keepMaskB;
        fogDepth = keepFogDepth;
    }

    /// <summary>Another area is the main one now: the targets of the passes per camera are not needed any more.</summary>
    internal void StopDrivingGlobals()
    {
        PurgeCameraTargets(true);
    }

    private void PurgeCameraTargets(bool all)
    {
        deadCameras.Clear();
        foreach (KeyValuePair<Camera, CameraTargets> pair in cameraTargets)
        {
            if (!all && pair.Key != null)
                continue;
            CameraTargets t = pair.Value;
            Destroy(ref t.maskDepth);
            Destroy(ref t.maskA);
            Destroy(ref t.maskB);
            Destroy(ref t.othersLit);
            Destroy(ref t.othersFull);
            Destroy(ref t.othersMask);
            Destroy(ref t.fogDepth);
            Destroy(ref t.froxelScatter);
            Destroy(ref t.froxelAdd);
            Destroy(ref t.froxelIntegrated);
            deadCameras.Add(pair.Key);
        }
        if (all)
            cameraTargets.Clear();
        else
            foreach (Camera c in deadCameras)
                cameraTargets.Remove(c);
    }

    /// <summary>True when every panel's stored layout matches the transform of its renderer (a unit quad).</summary>
    public bool PanelsMatchRenderers()
    {
        foreach (Panel panel in panels)
        {
            if (panel.Anchor == null)
                continue;
            PanelFromRenderer(panel, out Vector3 origin, out Vector3 axisX, out Vector3 axisY, out Vector3 axisZ, out Vector3 normal);
            if ((origin - panel.origin).sqrMagnitude > 1e-6f || (axisX - panel.axisX).sqrMagnitude > 1e-6f
                || (axisY - panel.axisY).sqrMagnitude > 1e-6f || (axisZ - panel.axisZ).sqrMagnitude > 1e-6f
                || (normal - panel.normal.normalized).sqrMagnitude > 1e-6f)
                return false;
        }
        return true;
    }

    /// <summary>
    /// panelsFollowRenderers: takes each panel's layout from its renderer and marks the panels that moved.
    /// Returns true when any did.
    /// </summary>
    private bool FollowRenderers()
    {
        bool any = false;
        for (int i = 0; i < panels.Count && i < MaxPanels; i++)
        {
            Panel panel = panels[i];
            if (panel.Anchor == null || (bakedPanels >> i & 1) != 0) // a panel with baked shadows stays where it was baked
                continue;
            PanelFromRenderer(panel, out Vector3 origin, out Vector3 axisX, out Vector3 axisY, out Vector3 axisZ, out Vector3 normal);
            if ((origin - panel.origin).sqrMagnitude <= 1e-10f && (axisX - panel.axisX).sqrMagnitude <= 1e-10f
                && (axisY - panel.axisY).sqrMagnitude <= 1e-10f && (axisZ - panel.axisZ).sqrMagnitude <= 1e-10f
                && (normal - panel.normal).sqrMagnitude <= 1e-10f)
                continue;
            panel.axisZ = axisZ;
            panel.origin = origin;
            panel.axisX = axisX;
            panel.axisY = axisY;
            panel.normal = normal;
            panelMoved[i] = true;
            any = true;
        }
        return any;
    }

    /// <summary>Copies each panel's layout from the transform of its renderer. The weights must be re-baked afterwards.</summary>
    public void SyncPanelsFromRenderers()
    {
        foreach (Panel panel in panels)
        {
            if (panel.Anchor != null)
                PanelFromRenderer(panel, out panel.origin, out panel.axisX, out panel.axisY, out panel.axisZ, out panel.normal);
        }
    }

    private static void PanelFromRenderer(Panel panel, out Vector3 origin, out Vector3 axisX, out Vector3 axisY, out Vector3 axisZ, out Vector3 normal)
    {
        Transform t = panel.Anchor;
        axisZ = Vector3.zero;
        if (!panel.meshFit)
        {
            PanelFromQuad(t, out origin, out axisX, out axisY, out normal);
            return;
        }
        origin = t.TransformPoint(panel.meshOrigin);
        axisX = t.TransformVector(panel.meshAxisX);
        axisY = t.TransformVector(panel.meshAxisY);
        if (panel.curved)
        {
            // the box around the mesh: it stands for the panel where a rough place is enough (how far the fog is from it)
            axisZ = t.TransformVector(panel.meshAxisZ);
            normal = axisZ.sqrMagnitude > 1e-12f ? axisZ.normalized : -t.forward;
            return;
        }
        // a flat mesh: the rectangle its UVs span
        normal = Vector3.Cross(axisX, axisY).normalized * (panel.meshFacing < 0f ? -1f : 1f);
    }

    /// <summary>
    /// Reads from each panel's mesh where its image lies, so the light comes from where the image is shown. Any mesh the
    /// image is mapped on will do: a quad, a flat cut-out shape (only the part the mesh covers gives light), or a curved
    /// surface (a bent wall, a ring, a dome). UVs 0 to 1 are the image. A mesh that is not flat is marked curved: it casts
    /// no shadows. Call it when a renderer, its mesh or the tile counts change. Needs a mesh whose vertices can be read
    /// (always in the editor); otherwise the stored values are kept.
    /// </summary>
    public void FitPanelsToMeshes()
    {
        int block = TileBlock;
        foreach (Panel panel in panels)
        {
            if (panel.grouped)
            {
                if (panel.group != null)
                    panel.group.Fit(panel, tilesX, tilesY, Mathf.Clamp(VideoHeight / 8 / block, 1, tilesY));
                continue;
            }
            if (panel.renderer == null)
                continue;
            var filter = panel.renderer.GetComponent<MeshFilter>();
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null || (!mesh.isReadable && !Application.isEditor))
                continue;
            Vector3[] vertices = mesh.vertices;
            Vector2[] uvs = mesh.uv;
            if (vertices.Length == 0 || uvs.Length != vertices.Length)
                continue;
            if (!LedGiPanelSamples.FromMesh(vertices, uvs, mesh.triangles, tilesX, tilesY, out Vector3[] positions, out Vector3[] areas))
                continue;

            // Flat: every point faces the same way and lies in one plane.
            Vector3 total = Vector3.zero, middle = Vector3.zero;
            float area = 0f;
            for (int i = 0; i < areas.Length; i++)
            {
                float a = areas[i].magnitude;
                total += areas[i];
                middle += positions[i] * a;
                area += a;
            }
            middle /= Mathf.Max(area, 1e-12f);
            Vector3 facing = total.normalized;
            bool curved = total.magnitude < 0.5f * area; // the points face all around
            float thickness = 0.01f * Mathf.Sqrt(area);
            for (int i = 0; i < areas.Length && !curved; i++)
            {
                float a = areas[i].magnitude;
                if (a <= 0f)
                    continue;
                curved = Vector3.Dot(areas[i], facing) < FlatCosine * a || Mathf.Abs(Vector3.Dot(positions[i] - middle, facing)) > thickness;
            }

            panel.curved = curved;
            panel.samplePositions = positions;
            panel.sampleAreas = areas;
            panel.meshAxisZ = Vector3.zero;
            if (curved)
            {
                Bounds b = mesh.bounds;
                panel.meshFit = true;
                panel.meshFacing = 1f;
                panel.meshOrigin = b.min + new Vector3(0f, 0f, b.extents.z);
                panel.meshAxisX = new Vector3(b.size.x, 0f, 0f);
                panel.meshAxisY = new Vector3(0f, b.size.y, 0f);
                panel.meshAxisZ = new Vector3(0f, 0f, Mathf.Max(b.size.z, 1e-3f));
                continue;
            }
            FitFlatPanel(panel, mesh, vertices, uvs);
            if (!panel.meshFit)
                continue;
            // A plain rectangle needs no stored points: they follow from its corner and edges.
            var plainPositions = new Vector3[positions.Length];
            var plainAreas = new Vector3[areas.Length];
            Vector3 normal = Vector3.Cross(panel.meshAxisX, panel.meshAxisY).normalized * (panel.meshFacing < 0f ? -1f : 1f);
            LedGiPanelSamples.FromRectangle(panel.meshOrigin, panel.meshAxisX, panel.meshAxisY, normal, tilesX, tilesY, plainPositions, plainAreas, 0);
            float nearby = 0.005f * Mathf.Max(panel.meshAxisX.magnitude, panel.meshAxisY.magnitude);
            bool plain = true;
            for (int i = 0; i < areas.Length && plain; i++)
                plain = (positions[i] - plainPositions[i]).magnitude <= nearby && (areas[i] - plainAreas[i]).magnitude <= 0.02f * plainAreas[i].magnitude;
            if (plain)
            {
                panel.samplePositions = null;
                panel.sampleAreas = null;
            }
        }
    }

    // A mesh is flat when all of it faces within this angle (as a cosine: 3 degrees) of where it faces on the whole.
    private const float FlatCosine = 0.99863f;

    /// <summary>
    /// The points every panel gives light from, in world space: panel after panel, each in the order of LedGiPanelSamples.
    /// A panel with points read from its mesh is taken where its renderer is; a plain rectangle from its stored layout.
    /// </summary>
    public void GetPanelSamples(out Vector3[] positions, out Vector3[] areas)
    {
        int perPanel = tilesX * tilesY * LedGiPanelSamples.PerTile;
        positions = new Vector3[perPanel * panels.Count];
        areas = new Vector3[perPanel * panels.Count];
        for (int i = 0; i < panels.Count; i++)
            PanelSamples(panels[i], positions, areas, i * perPanel);
    }

    private bool HasMeshSamples(Panel panel)
    {
        int count = tilesX * tilesY * LedGiPanelSamples.PerTile;
        return panel.Anchor != null && panel.samplePositions != null && panel.sampleAreas != null
            && panel.samplePositions.Length == count && panel.sampleAreas.Length == count;
    }

    // Pixels of the smallest copy of a panel's image that are averaged into one tile, along each side.
    private int TileBlock => Mathf.Max(VideoWidth / 8 / tilesX, 1);

    private void PanelSamples(Panel panel, Vector3[] positions, Vector3[] areas, int offset)
    {
        if (panel.grouped && !HasMeshSamples(panel))
        {
            // the group is gone: no light
            Array.Clear(positions, offset, tilesX * tilesY * LedGiPanelSamples.PerTile);
            Array.Clear(areas, offset, tilesX * tilesY * LedGiPanelSamples.PerTile);
            return;
        }
        if (HasMeshSamples(panel))
            LedGiPanelSamples.ToWorld(panel.Anchor.localToWorldMatrix, panel.samplePositions, panel.sampleAreas, positions, areas, offset);
        else
            LedGiPanelSamples.FromRectangle(panel.origin, panel.axisX, panel.axisY, panel.normal, tilesX, tilesY, positions, areas, offset);
    }

    // Least squares: position = origin + axisX * u + axisY * v over the vertices of the mesh.
    private static void FitFlatPanel(Panel panel, Mesh mesh, Vector3[] vertices, Vector2[] uvs)
    {
        double n = vertices.Length, su = 0, sv = 0, suu = 0, suv = 0, svv = 0;
        Vector3 sp = Vector3.zero, spu = Vector3.zero, spv = Vector3.zero;
        for (int i = 0; i < vertices.Length; i++)
        {
            float u = uvs[i].x, v = uvs[i].y;
            su += u;
            sv += v;
            suu += u * u;
            suv += u * v;
            svv += v * v;
            sp += vertices[i];
            spu += vertices[i] * u;
            spv += vertices[i] * v;
        }
        // inverse of [[n, su, sv], [su, suu, suv], [sv, suv, svv]]
        double c00 = suu * svv - suv * suv, c01 = sv * suv - su * svv, c02 = su * suv - sv * suu;
        double det = n * c00 + su * c01 + sv * c02;
        panel.meshFit = false;
        if (System.Math.Abs(det) < 1e-9)
            return; // the UVs lie on one line: nothing to fit
        double c11 = n * svv - sv * sv, c12 = su * sv - n * suv, c22 = n * suu - su * su;
        Vector3 origin = (sp * (float)c00 + spu * (float)c01 + spv * (float)c02) / (float)det;
        Vector3 axisX = (sp * (float)c01 + spu * (float)c11 + spv * (float)c12) / (float)det;
        Vector3 axisY = (sp * (float)c02 + spu * (float)c12 + spv * (float)c22) / (float)det;
        if (axisX.sqrMagnitude < 1e-12f || axisY.sqrMagnitude < 1e-12f)
            return;
        // the side the mesh faces
        Vector3 facing = Vector3.zero;
        int[] triangles = mesh.triangles;
        for (int i = 0; i + 2 < triangles.Length; i += 3)
            facing += Vector3.Cross(vertices[triangles[i + 1]] - vertices[triangles[i]], vertices[triangles[i + 2]] - vertices[triangles[i]]);
        panel.meshOrigin = origin;
        panel.meshAxisX = axisX;
        panel.meshAxisY = axisY;
        panel.meshFacing = Vector3.Dot(Vector3.Cross(axisX, axisY), facing) < 0f ? -1f : 1f;
        panel.meshFit = true;
    }

    // A panel renderer is a unit quad: it spans right x up, is centred on the transform and emits towards -forward.
    private static void PanelFromQuad(Transform t, out Vector3 origin, out Vector3 axisX, out Vector3 axisY, out Vector3 normal)
    {
        Vector3 scale = t.lossyScale;
        axisX = t.right * scale.x;
        axisY = t.up * scale.y;
        normal = -t.forward;
        origin = t.position - axisX * 0.5f - axisY * 0.5f;
    }

    /// <summary>Runs everything from the test image to the volume update right now.</summary>
    public void UpdateNow()
    {
        ClearPanelBlocks(false);
        // A panel was switched between casting and not casting shadows (or added, or removed): the slots changed.
        if (tiles != null && slotSignature != SlotSignature())
            Allocate();
        if (!Ready)
        {
            LedGiAreas.Report(this, false);
            return;
        }
        if (debugMode != 8)
            debugMode = 7;
        if (panelsFollowRenderers != (liveWeights != null) || (liveWeights != null && bakedPanels != BakedPanels()))
        {
            Allocate(); // switched on or off
            if (!Ready)
            {
                LedGiAreas.Report(this, false);
                return;
            }
        }
        // The slots do not depend on where the panels are, so a move needs no new targets.
        if (panelsFollowRenderers && FollowRenderers())
            slotSignature = SlotSignature();
        LedGiAreas.Report(this, true);
        bool main = LedGiAreas.DrivesGlobals(this);
        cmd.Clear();
        AppendPattern(cmd);
        AppendUpdate(cmd, true, true);
        if (main)
            AppendShadowMaps(cmd);
        else
            AppendShare(cmd);
        Graphics.ExecuteCommandBuffer(cmd);
        if (!main && (renderShadowMaps || !shadowMapsDrawn))
            shadowMapsStale = true;
        if (main)
            SetGlobals();
        else
            SetPanelBlocks();
        LedGiAreas.Publish(this);
    }

    /// <summary>Brightness of one panel's image (0 to 1).</summary>
    public float GetPanelGain(int panel)
    {
        return panel >= 0 && panel < panels.Count ? panels[panel].brightness : 1f;
    }

    public void SetPanelGain(int panel, float gain)
    {
        if (panel >= 0 && panel < panels.Count)
            panels[panel].brightness = Mathf.Clamp01(gain);
    }

    /// <summary>Brightness of panels 0 to 3 as one value (kept for scripts written before the brightness moved into the panels).</summary>
    public Vector4 panelGain
    {
        get => new Vector4(GetPanelGain(0), GetPanelGain(1), GetPanelGain(2), GetPanelGain(3));
        set
        {
            for (int i = 0; i < 4; i++)
                SetPanelGain(i, value[i]);
        }
    }

    /// <summary>Copies the brightness of every panel into gains (resized when needed) and returns it.</summary>
    public float[] GetPanelGains(float[] gains = null)
    {
        if (gains == null || gains.Length != panels.Count)
            gains = new float[panels.Count];
        for (int i = 0; i < gains.Length; i++)
            gains[i] = panels[i].brightness;
        return gains;
    }

    public void SetPanelGains(float[] gains)
    {
        for (int i = 0; gains != null && i < gains.Length; i++)
            SetPanelGain(i, gains[i]);
    }

    public void SetAllPanelGains(float gain)
    {
        for (int i = 0; i < panels.Count; i++)
            SetPanelGain(i, gain);
    }

    /// <summary>The image of panel (a texture, or a render texture), or null for the test pattern.</summary>
    public Texture GetPanelImage(int panel)
    {
        return panel >= 0 && panel < panels.Count ? panels[panel].image : null;
    }

    /// <summary>Shows image on panel in place of the test pattern (null: the test pattern again). Can be called every frame.</summary>
    public void SetPanelImage(int panel, Texture image)
    {
        if (panel >= 0 && panel < panels.Count)
            panels[panel].image = image;
    }

    internal MainTextureProperty MainTextureOf(Material material)
    {
        if (material == null || material.shader == null)
            return default;
        Shader shader = material.shader;
        if (mainTextureProperties.TryGetValue(shader, out MainTextureProperty property))
            return property;
        string name = null;
        for (int i = 0; i < shader.GetPropertyCount(); i++)
        {
            if (shader.GetPropertyType(i) == ShaderPropertyType.Texture
                && (shader.GetPropertyFlags(i) & ShaderPropertyFlags.MainTexture) != 0)
            {
                name = shader.GetPropertyName(i);
                break;
            }
        }
        if (name == null)
        {
            int index = shader.FindPropertyIndex("_BaseMap");
            if (index < 0 || shader.GetPropertyType(index) != ShaderPropertyType.Texture)
                index = shader.FindPropertyIndex("_MainTex");
            if (index >= 0 && shader.GetPropertyType(index) == ShaderPropertyType.Texture)
                name = shader.GetPropertyName(index);
        }
        if (name != null)
        {
            property.exists = true;
            property.texture = Shader.PropertyToID(name);
            property.st = Shader.PropertyToID(name + "_ST");
        }
        for (int i = 0; i < shader.GetPropertyCount(); i++)
        {
            if (shader.GetPropertyType(i) != ShaderPropertyType.Color)
                continue;
            bool flagged = (shader.GetPropertyFlags(i) & ShaderPropertyFlags.MainColor) != 0;
            if (flagged || (property.color == 0 && (shader.GetPropertyName(i) == "_BaseColor" || shader.GetPropertyName(i) == "_Color")))
                property.color = shader.GetPropertyNameId(i);
            if (flagged)
                break;
        }
        mainTextureProperties.Add(shader, property);
        return property;
    }

    private PanelSource ResolvePanelSource(int panel)
    {
        var source = new PanelSource { st = IdentityST };
        if (panel < 0 || panel >= panels.Count)
            return source;
        Panel p = panels[panel];
        Material material = p.renderer != null ? p.renderer.sharedMaterial : null;
        source.property = MainTextureOf(material);
        if (source.property.exists)
        {
            Vector2 scale = material.GetTextureScale(source.property.texture);
            Vector2 offset = material.GetTextureOffset(source.property.texture);
            source.st = new Vector4(scale.x, scale.y, offset.x, offset.y);
        }
        if (p.image != null)
        {
            source.image = p.image;
            source.kind = PanelSourceKind.Panel;
        }
        else if (source.property.exists)
        {
            // Like an image of the panel, a texture that cannot be read yet leaves the panel black: no test pattern
            // in the meantime (a Video Player creates its target when it starts).
            Texture image = material.GetTexture(source.property.texture);
            if (image != null)
            {
                source.image = image;
                source.kind = PanelSourceKind.Material;
            }
        }
        if (source.kind == PanelSourceKind.Pattern)
            source.st = IdentityST;
        return source;
    }

    /// <summary>The selected image, even if not ready yet. Null means the test pattern (or an invalid panel index).</summary>
    public Texture GetPanelSourceImage(int panel)
    {
        return ResolvePanelSource(panel).image;
    }

    // Remember the renderers themselves: a removed panel no longer tells us whose block must be cleared.
    private void ClearPanelBlocks(bool all)
    {
        for (int i = panelRenderers.Count - 1; i >= 0; i--)
        {
            Renderer renderer = panelRenderers[i];
            bool keep = false;
            if (!all && renderer != null)
            {
                for (int j = 0; j < panels.Count && j < targets.Count; j++)
                    keep |= panels[j].renderer == renderer;
            }
            if (keep)
                continue;
            if (renderer != null)
                renderer.SetPropertyBlock(null);
            panelRenderers.RemoveAt(i);
        }
    }

    /// <summary>
    /// The image can be read this frame: a 2D texture, and for a render texture one that exists already (a Video Player
    /// creates its target when it starts). Until then the panel is black.
    /// </summary>
    public static bool ImageReady(Texture image)
    {
        if (image == null || image.dimension != TextureDimension.Tex2D)
            return false;
        var rt = image as RenderTexture;
        return rt == null || rt.IsCreated();
    }

    /// <summary>Draws an image (ImageReady) into some pixels of a panel's video target, times a color (linear).</summary>
    internal void AppendImage(CommandBuffer c, RenderTexture target, Texture image, Vector4 st, Color color, RectInt pixels)
    {
        // the mip level that brings the image down to the target (0 for an image without mip levels)
        float scale = Mathf.Max(image.width * Mathf.Abs(st.x) / pixels.width, image.height * Mathf.Abs(st.y) / pixels.height);
        float lod = Mathf.Clamp(Mathf.Log(Mathf.Max(scale, 1f), 2f), 0f, Mathf.Max(image.mipmapCount - 1, 0));
        c.SetComputeVectorParam(compute, "_ImageParams", new Vector4(lod, 0f, (float)image.wrapModeU, (float)image.wrapModeV));
        c.SetComputeVectorParam(compute, "_ImageST", st);
        c.SetComputeVectorParam(compute, "_ImageColor", color);
        c.SetComputeVectorParam(compute, "_ImageCell", new Vector4(pixels.x, pixels.y, pixels.width, pixels.height));
        c.SetComputeTextureParam(compute, kImage, "_Image", image);
        c.SetComputeTextureParam(compute, kImage, "_Dst", target);
        c.DispatchCompute(compute, kImage, Groups(pixels.width, 8), Groups(pixels.height, 8), 1);
    }

    /// <summary>Fills the video target of every panel: with the panel's own image, or with the test pattern.</summary>
    public void AppendPattern(CommandBuffer c)
    {
        for (int i = 0; i < targets.Count; i++)
        {
            if (panels[i].grouped)
            {
                if (panels[i].group != null)
                    panels[i].group.AppendImages(c, this, targets[i].video, TileBlock * 8, GetPanelGain(i));
                else
                {
                    c.SetRenderTarget(targets[i].video);
                    c.ClearRenderTarget(false, true, Color.clear);
                }
                continue;
            }
            PanelSource source = ResolvePanelSource(i);
            Texture image = source.image;
            if (image != null)
            {
                if (ImageReady(image))
                    AppendImage(c, targets[i].video, image, source.st, Color.white * GetPanelGain(i), new RectInt(0, 0, VideoWidth, VideoHeight));
                else
                {
                    c.SetRenderTarget(targets[i].video);
                    c.ClearRenderTarget(false, true, Color.clear);
                }
                continue;
            }
            c.SetComputeIntParam(compute, "_PatternMode", patternMode);
            c.SetComputeFloatParam(compute, "_PatternTime", patternTime);
            c.SetComputeVectorParam(compute, "_PatternPixel", new Vector4(960f, 400f, 0.05f, 0f));
            c.SetComputeVectorParam(compute, "_PatternUv", new Vector4(i, 1f / targets.Count, 1f - GetPanelGain(i), 0f));
            c.SetComputeTextureParam(compute, kPattern, "_Dst", targets[i].video);
            c.DispatchCompute(compute, kPattern, Groups(VideoWidth, 8), Groups(VideoHeight, 8), 1);
        }
    }

    /// <summary>Per-frame update. The downsample (area average) and the volume update can be appended separately.</summary>
    public void AppendUpdate(CommandBuffer c, bool downsample, bool volume)
    {
        if (downsample)
        {
            for (int i = 0; i < targets.Count; i++)
            {
                PanelTargets t = targets[i];
                AppendDownsample(c, t.video, t.down1);
                AppendDownsample(c, t.down1, t.down2);
                AppendDownsample(c, t.down2, t.down3);
                c.SetComputeIntParam(compute, "_TileBlock", TileBlock);
                c.SetComputeIntParam(compute, "_TileOffsetX", i * tilesX);
                c.SetComputeTextureParam(compute, kTileAverage, "_Src", t.down3);
                c.SetComputeTextureParam(compute, kTileAverage, "_Dst", tiles);
                c.DispatchCompute(compute, kTileAverage, Groups(tilesX, 8), Groups(tilesY, 8), 1);
            }
            AppendTileMerge(c);
        }

        if (volume)
        {
            c.SetComputeIntParam(compute, "_VolSizeX", VoxelResolution.x);
            c.SetComputeIntParam(compute, "_VolSizeY", VoxelResolution.y);
            c.SetComputeIntParam(compute, "_VolSizeZ", VoxelResolution.z);
            c.SetComputeIntParam(compute, "_TileCountX", tilesX * panels.Count);
            c.SetComputeIntParam(compute, "_TileCountY", tilesY);
            c.SetComputeIntParam(compute, "_WeightColumns", Mathf.Max(weightColumns, 1));
            c.SetComputeIntParam(compute, "_PanelAtlas", volumeSlots);
            c.SetComputeIntParam(compute, "_SharedSlot", volumeSlots > shadowSlots ? shadowSlots : -1);
            c.SetComputeIntParam(compute, "_MergeCount", Mathf.Min(volumeSlots, shadowSlots + 1));
            SetGridParams(c);
            c.SetComputeIntParam(compute, "_PanelCount", panels.Count);
            UpdateFlatPanels();
            c.SetComputeVectorArrayParam(compute, "_PanelSlots", panelSlots);
            c.SetComputeVectorArrayParam(compute, "_PanelPlanes", updatePlanes);
            c.SetComputeVectorParam(compute, "_UpdateVolMin", volumeMin);
            c.SetComputeVectorParam(compute, "_UpdateVolCell", new Vector4(volumeSize.x / volumeResolution.x, volumeSize.y / volumeResolution.y, volumeSize.z / volumeResolution.z, flatMargin));
            c.SetComputeFloatParam(compute, "_LedIntensity", intensity);
            PrepareDirect(c);
            int kUpdate = anyDirect ? kVolumeUpdateDirect : kVolumeUpdate;
            if (anyDirect)
            {
                c.SetComputeTextureParam(compute, kUpdate, "_TileLevels", tileLevels);
                c.SetComputeBufferParam(compute, kUpdate, "_PanelSamples", sampleBuffer);
                c.SetComputeBufferParam(compute, kUpdate, "_DirectNodes", nodeBuffer);
            }
            if (liveWeights != null)
            {
                // The weights of the panels that moved, for where they are now. The same form factors as the bake
                // (LedGiBaker), without its fill of the voxels inside objects.
                int voxels = VoxelResolution.x * VoxelResolution.y * VoxelResolution.z;
                if (bakedPanels != 0 && !bakedPanelsCopied)
                    c.CopyTexture(weights, 0, 0, liveWeights, 0, 0); // the part of the other panels is written right after
                bakedPanelsCopied = true;
                for (int i = 0; i < panels.Count && i < MaxPanels; i++)
                {
                    if (!panelMoved[i])
                        continue;
                    panelMoved[i] = false;
                    if (panelDirect[i])
                        continue; // lit directly: nothing to work out (DirectPanel, DirectMesh in the compute shader)
                    Panel panel = panels[i];
                    // where its points are now
                    int perPanel = tilesX * tilesY * LedGiPanelSamples.PerTile;
                    PanelSamples(panel, samplePositions, sampleAreas, 0);
                    for (int k = 0; k < perPanel; k++)
                    {
                        samplePacked[k * 2] = samplePositions[k];
                        samplePacked[k * 2 + 1] = sampleAreas[k];
                    }
                    sampleBuffer.SetData(samplePacked, 0, i * perPanel * 2, perPanel * 2);
                    c.SetComputeIntParam(compute, "_BakePanel", i);
                    c.SetComputeVectorParam(compute, "_BakeOrigin", panel.origin);
                    // a flat panel is mirrored at its plane (see the kernel); a curved one has no plane
                    c.SetComputeVectorParam(compute, "_BakeNormal", panel.curved ? Vector3.zero : panel.normal.normalized);
                    c.SetComputeBufferParam(compute, kWeightBake, "_PanelSamples", sampleBuffer);
                    c.SetComputeTextureParam(compute, kWeightBake, "_WeightsOut", liveWeights);
                    c.DispatchCompute(compute, kWeightBake, Groups(tilesX * tilesY, 8), Groups(voxels, 8), 1);
                }
            }
            c.SetComputeTextureParam(compute, kUpdate, "_Weights", liveWeights != null ? (Texture)liveWeights : weights);
            c.SetComputeTextureParam(compute, kUpdate, "_Tiles", tiles);
            c.SetComputeTextureParam(compute, kUpdate, "_ShR", shR);
            c.SetComputeTextureParam(compute, kUpdate, "_ShG", shG);
            c.SetComputeTextureParam(compute, kUpdate, "_ShB", shB);
            c.DispatchCompute(compute, kUpdate, Groups(VoxelResolution.x * PanelSlots, 4), Groups(VoxelResolution.y, 4),
                Groups(VoxelResolution.z, 4));
            AppendMerge(c);
        }
    }

    // The panels lit directly read their tiles merged into fewer, larger patches (DirectPanel in the compute shader).
    private void AppendTileMerge(CommandBuffer c)
    {
        PrepareDirect(c);
        if (!anyDirect || tileLevels == null)
            return;
        c.SetComputeIntParam(compute, "_TileCountX", tilesX * panels.Count);
        c.SetComputeIntParam(compute, "_TileCountY", tilesY);
        c.SetComputeIntParam(compute, "_PanelCount", panels.Count);
        c.SetComputeBufferParam(compute, kTileMerge, "_PanelSamples", sampleBuffer);
        c.SetComputeTextureParam(compute, kTileMerge, "_Tiles", tiles);
        c.SetComputeTextureParam(compute, kTileMerge, "_TileLevelsOut", tileLevels);
        c.DispatchCompute(compute, kTileMerge, Groups(tileLevels.width, 8), Groups(tileLevels.height, 8), 1);
    }

    // Experiment (receiver mode 8): one merged volume = every panel's volume + the bar volume, if one with the same
    // resolution is active. Receivers read only this one; the shadows come from the screen-space ratio.
    private void AppendMerge(CommandBuffer c)
    {
        mergedHasBars = false;
        if (debugMode != 8 || mergedR == null || !LedGiAreas.DrivesGlobals(this))
            return;
        Texture barR = Shader.GetGlobalTexture("_LedGiBarShR");
        Texture barG = Shader.GetGlobalTexture("_LedGiBarShG");
        Texture barB = Shader.GetGlobalTexture("_LedGiBarShB");
        var barVolume = barR as RenderTexture;
        mergedHasBars = Shader.GetGlobalVector("_LedGiBarParams").x > 0.5f && barVolume != null && barG != null && barB != null
            && barVolume.width == VoxelResolution.x && barVolume.height == VoxelResolution.y && barVolume.volumeDepth == VoxelResolution.z
            && (Vector3)Shader.GetGlobalVector("_LedGiBarVolMin") == volumeMin
            && LedGiBars.AreaGridHash == Grid.Hash; // baked for the same voxel positions
        c.SetComputeIntParam(compute, "_MergeBars", mergedHasBars ? 1 : 0);
        c.SetComputeTextureParam(compute, kVolumeMerge, "_AtlasR", shR);
        c.SetComputeTextureParam(compute, kVolumeMerge, "_AtlasG", shG);
        c.SetComputeTextureParam(compute, kVolumeMerge, "_AtlasB", shB);
        c.SetComputeTextureParam(compute, kVolumeMerge, "_BarR", mergedHasBars ? barR : shR);
        c.SetComputeTextureParam(compute, kVolumeMerge, "_BarG", mergedHasBars ? barG : shG);
        c.SetComputeTextureParam(compute, kVolumeMerge, "_BarB", mergedHasBars ? barB : shB);
        c.SetComputeTextureParam(compute, kVolumeMerge, "_ShR", mergedR);
        c.SetComputeTextureParam(compute, kVolumeMerge, "_ShG", mergedG);
        c.SetComputeTextureParam(compute, kVolumeMerge, "_ShB", mergedB);
        c.DispatchCompute(compute, kVolumeMerge, Groups(VoxelResolution.x, 4), Groups(VoxelResolution.y, 4), Groups(VoxelResolution.z, 4));
    }

    // Several areas are active and this one is not the main one: its light goes into the texture they share.
    private void AppendShare(CommandBuffer c)
    {
        if (!LedGiAreas.Place(this, out Vector4 front, out Vector4 behind, out RenderTexture r, out RenderTexture g, out RenderTexture b))
            return;
        LedGiBars bars = LedGiAreas.BarsOf(this);
        sharedBars = bars;
        mergedHasBars = bars != null;
        FillSlotPlanes();
        c.SetComputeIntParam(compute, "_MergeBars", bars != null ? 1 : 0);
        c.SetComputeIntParam(compute, "_ShareOwn", shadowSlots);
        c.SetComputeVectorArrayParam(compute, "_SharePlanes", panelPlanes);
        c.SetComputeVectorParam(compute, "_ShareFront", front);
        c.SetComputeVectorParam(compute, "_ShareBehind", behind);
        c.SetComputeTextureParam(compute, kVolumeShare, "_AtlasR", shR);
        c.SetComputeTextureParam(compute, kVolumeShare, "_AtlasG", shG);
        c.SetComputeTextureParam(compute, kVolumeShare, "_AtlasB", shB);
        c.SetComputeTextureParam(compute, kVolumeShare, "_BarR", bars != null ? bars.VolumeR : shR);
        c.SetComputeTextureParam(compute, kVolumeShare, "_BarG", bars != null ? bars.VolumeG : shG);
        c.SetComputeTextureParam(compute, kVolumeShare, "_BarB", bars != null ? bars.VolumeB : shB);
        c.SetComputeTextureParam(compute, kVolumeShare, "_ShR", r);
        c.SetComputeTextureParam(compute, kVolumeShare, "_ShG", g);
        c.SetComputeTextureParam(compute, kVolumeShare, "_ShB", b);
        c.DispatchCompute(compute, kVolumeShare, Groups(VoxelResolution.x, 4), Groups(VoxelResolution.y, 4), Groups(VoxelResolution.z, 4));
    }

    /// <summary>
    /// The plane and the rectangle of every flat panel, for the surfaces that read the light of this area from the
    /// shared texture. Returns how many there are.
    /// </summary>
    internal int FillFlatPanels(int first)
    {
        int count = 0;
        for (int i = 0; i < panels.Count && i < MaxPanels; i++)
        {
            if (panels[i].curved)
                continue;
            int at = first + count;
            FlatPanel(panels[i], out LedGiAreas.planes[at], out LedGiAreas.origins[at], out LedGiAreas.axesX[at], out LedGiAreas.axesY[at],
                out float margin);
            LedGiAreas.margins[at] = new Vector4(margin, panels[i].CastsShadows ? 1f : 0f, 0f, 0f);
            count++;
        }
        return count;
    }

    /// <summary>
    /// Makes this area the one the surfaces, the shadow mask and the fog read. UpdateNow does it for the main area;
    /// with several active areas, calling it on another one replaces the main area's light until its next update.
    /// </summary>
    public void SetGlobals()
    {
        ClearPanelBlocks(false);
        WriteGlobals(null);
        SetPanelBlocks();
    }

    // What the surfaces, the shadow mask and the fog read of an area. c: null to set it at once.
    private void WriteGlobals(CommandBuffer c)
    {
        SetGlobal(c, "_LedGiShR", shR);
        SetGlobal(c, "_LedGiShG", shG);
        SetGlobal(c, "_LedGiShB", shB);
        SetGlobal(c, "_LedGiTiles", tiles);
        SetGlobal(c, "_LedGiVolMin", volumeMin);
        SetGlobal(c, "_LedGiVolInvSize",
            new Vector4(1f / volumeSize.x, 1f / volumeSize.y, 1f / volumeSize.z, 0f));
        SetGlobal(c, "_LedGiParams", new Vector4(intensity, normalBias, debugMode, 0f));
        SetGlobal(c, "_LedGiWarp", Grid.warp);
        SetGlobal(c, "_LedGiWarpParams", new Vector4(Adaptive ? 1f : 0f, 0f, 0f, 0f));
        SetGlobal(c, "_LedGiVolumeSmooth", smoothVolume ? 1f : 0f);
        SetGlobal(c, "_LedGiAtlasParams", new Vector4(PanelSlots, VoxelResolution.x, shadowFlipY ? 1f : 0f, mergedHasBars ? 1f : 0f));
        if (mergedR != null)
        {
            SetGlobal(c, "_LedGiMergedShR", mergedR);
            SetGlobal(c, "_LedGiMergedShG", mergedG);
            SetGlobal(c, "_LedGiMergedShB", mergedB);
        }
        FillSlotPlanes();
        SetGlobal(c, "_LedGiPanelPlaneArray", panelPlanes);
        // z: number of panel rectangles (a panel blocks the light of the other panels, see LedGiPanelUnblocked)
        SetGlobal(c, "_LedGiPanelClip", new Vector4(1f / 0.02f, shadowSlots, Mathf.Min(panels.Count, MaxPanels), 0f));
        FillPanelRects();
        SetGlobal(c, "_LedGiPanelOrigins", fogPanelOrigins);
        SetGlobal(c, "_LedGiPanelAxesX", fogPanelAxesX);
        SetGlobal(c, "_LedGiPanelAxesY", fogPanelAxesY);
        UpdateFlatPanels();
        SetGlobal(c, "_LedGiFlatParams", new Vector4(flatCount, flatMargin, HasSharedSlot ? 1f : 0f, 0f));
        SetGlobal(c, "_LedGiFlatMargins", flatMargins);
        SetGlobal(c, "_LedGiFlatPlanes", flatPlanes);
        SetGlobal(c, "_LedGiFlatOrigins", flatOrigins);
        SetGlobal(c, "_LedGiFlatAxesX", flatAxesX);
        SetGlobal(c, "_LedGiFlatAxesY", flatAxesY);

        if (shadowMaps != null)
        {
            SetGlobal(c, "_LedGiShadowMaps", shadowMaps);
            SetGlobal(c, "_LedGiPanelShadowVP", shadowVP);
            SetGlobal(c, "_LedGiShadowRects", shadowRects);
            SetGlobal(c, "_LedGiShadowTaps", new Vector4(searchTaps, filterTaps, shadowSkipThreshold, Mathf.Max(shadowPullBack, 0f)));
            SetGlobal(c, "_LedGiShadowParams", new Vector4(lightSize,
                Mathf.Tan(shadowFov * 0.5f * Mathf.Deg2Rad), shadowBias, shadowNormalOffset));
        }
    }

    private static void SetGlobal(CommandBuffer c, string name, Texture value)
    {
        if (c != null)
            c.SetGlobalTexture(name, value);
        else
            Shader.SetGlobalTexture(name, value);
    }

    private static void SetGlobal(CommandBuffer c, string name, float value)
    {
        if (c != null)
            c.SetGlobalFloat(name, value);
        else
            Shader.SetGlobalFloat(name, value);
    }

    private static void SetGlobal(CommandBuffer c, string name, Vector4 value)
    {
        if (c != null)
            c.SetGlobalVector(name, value);
        else
            Shader.SetGlobalVector(name, value);
    }

    private static void SetGlobal(CommandBuffer c, string name, Vector4[] value)
    {
        if (c != null)
            c.SetGlobalVectorArray(name, value);
        else
            Shader.SetGlobalVectorArray(name, value);
    }

    private static void SetGlobal(CommandBuffer c, string name, Matrix4x4[] value)
    {
        if (c != null)
            c.SetGlobalMatrixArray(name, value);
        else
            Shader.SetGlobalMatrixArray(name, value);
    }

    // Volumes of one panel: cut the light behind the panel's plane (voxel interpolation leaks about one voxel there).
    // Indexed by slot. The shared slot has no single plane: see UpdateFlatPanels.
    private void FillSlotPlanes()
    {
        for (int i = 0; i < panelPlanes.Length; i++)
        {
            if (i < shadowSlots)
            {
                Panel panel = panels[slotOrder[i]];
                Vector3 n = panel.normal.normalized;
                panelPlanes[i] = new Vector4(n.x, n.y, n.z, -Vector3.Dot(n, panel.origin));
            }
            else
                panelPlanes[i] = Vector4.zero;
        }
    }

    // The image every panel's renderer shows.
    private void SetPanelBlocks()
    {
        if (block == null)
            block = new MaterialPropertyBlock();
        for (int i = 0; i < panels.Count && i < targets.Count; i++)
        {
            if (panels[i].renderer == null)
                continue;
            PanelSource source = ResolvePanelSource(i);
            bool ready = ImageReady(source.image);
            // An image that is not ready stays black: the panel's own one does not fall back to the material, and
            // the material's does not fall back to the test pattern.
            Texture shown = source.kind == PanelSourceKind.Pattern ? targets[i].video
                : ready ? source.image : Texture2D.blackTexture;
            block.Clear();
            if (source.property.exists && source.kind != PanelSourceKind.Material)
            {
                block.SetTexture(source.property.texture, shown);
                if (source.kind == PanelSourceKind.Pattern)
                    block.SetVector(source.property.st, IdentityST);
            }
            block.SetTexture("_LedGiVideo", shown);
            block.SetVector("_LedGiVideoST", source.st);
            block.SetFloat("_LedGiVideoDim", source.kind != PanelSourceKind.Pattern ? 1f - GetPanelGain(i) : 0f);
            Renderer renderer = panels[i].renderer;
            renderer.SetPropertyBlock(block);
            if (!panelRenderers.Contains(renderer))
                panelRenderers.Add(renderer);
        }
    }

    /// <summary>
    /// The rectangle of every panel, in slot order: the panels that cast shadows first (one slot each), then the panels
    /// of the shared slot. Used by the fog, and to let a panel block the light of the other panels.
    /// </summary>
    private void FillPanelRects()
    {
        int count = Mathf.Min(panels.Count, MaxPanels);
        for (int i = 0; i < MaxPanels; i++)
        {
            bool used = i < count;
            Panel panel = used ? panels[slotOrder[i]] : null;
            Vector3 axisX = used ? panel.axisX : Vector3.right, axisY = used ? panel.axisY : Vector3.up;
            Vector3 dirX = axisX.normalized, dirY = axisY.normalized;
            if (used && panel.curved)
            {
                // A curved panel (origin.w > 0): the box around it, origin on its middle plane and w its depth. The
                // shaders measure the distance to the box, and leave it out where they test the rectangles that block
                // the other panels.
                fogPanelOrigins[i] = new Vector4(panel.origin.x, panel.origin.y, panel.origin.z, Mathf.Max(panel.axisZ.magnitude, 1e-3f));
                fogPanelAxesX[i] = new Vector4(dirX.x, dirX.y, dirX.z, axisX.magnitude);
                fogPanelAxesY[i] = new Vector4(dirY.x, dirY.y, dirY.z, axisY.magnitude);
                continue;
            }
            fogPanelOrigins[i] = used ? panel.origin : Vector3.zero;
            fogPanelAxesX[i] = new Vector4(dirX.x, dirX.y, dirX.z, axisX.magnitude);
            fogPanelAxesY[i] = new Vector4(dirY.x, dirY.y, dirY.z, axisY.magnitude);
        }
    }

    /// <summary>
    /// The casters of an area that is not the main one, from the list the main area has just collected: only those that
    /// reach into its volume. The light of its panels stays inside, so nothing else can block it.
    /// </summary>
    private void PickCasters(LedGiArea main)
    {
        casters.Clear();
        var box = new Bounds(volumeMin + volumeSize * 0.5f, volumeSize);
        foreach (Panel panel in panels)
        {
            // a panel may hang just outside the volume
            box.Encapsulate(panel.origin);
            box.Encapsulate(panel.origin + panel.axisX);
            box.Encapsulate(panel.origin + panel.axisY);
            box.Encapsulate(panel.origin + panel.axisX + panel.axisY);
        }
        box.Expand(0.1f);
        foreach (Renderer r in main.casters)
        {
            if ((!skinnedCasters && r is SkinnedMeshRenderer) || !box.Intersects(r.bounds))
                continue;
            bool isPanel = false;
            foreach (Panel panel in panels)
                isPanel |= panel.renderer == r;
            if (!isPanel)
                casters.Add(r);
        }
        if (!skinnedCasters || main.skinnedCasters)
            return;
        foreach (SkinnedMeshRenderer r in FindObjectsByType<SkinnedMeshRenderer>(FindObjectsSortMode.None))
        {
            if (r.enabled && r.gameObject.activeInHierarchy && box.Intersects(r.bounds))
                casters.Add(r);
        }
    }

    private void CollectCasters(bool includePanels)
    {
        casters.Clear();
        foreach (MeshRenderer r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
        {
            if (!r.enabled || !r.gameObject.activeInHierarchy)
                continue;
            bool isPanel = false;
            foreach (Panel panel in panels)
                isPanel |= panel.renderer == r;
            if (!isPanel || includePanels)
                casters.Add(r);
        }
        if (skinnedCasters)
        {
            foreach (SkinnedMeshRenderer r in FindObjectsByType<SkinnedMeshRenderer>(FindObjectsSortMode.None))
            {
                if (r.enabled && r.gameObject.activeInHierarchy)
                    casters.Add(r);
            }
        }
    }

    /// <summary>
    /// Draws the forward distance seen from the center of each panel, or from shadowPullBack meters behind it.
    /// Only needed on frames where the set moved.
    /// </summary>
    public void AppendShadowMaps(CommandBuffer c)
    {
        if (shadowSlots == 0 || shadowMaps == null || (!renderShadowMaps && !shadowMapsStale && !shadowMomentsStale))
            return;
        CollectCasters(false);
        DrawShadowMaps(c, true);
    }

    // Draws what is in `casters`. moments: also the copy of the maps that the fog reads.
    private void DrawShadowMaps(CommandBuffer c, bool moments)
    {
        shadowMapsStale = false;
        shadowMapsDrawn = true;
        shadowMomentsStale = true;
        if (depthMaterial == null)
            depthMaterial = new Material(Shader.Find("Hidden/LedGi/Depth")) { hideFlags = HideFlags.HideAndDontSave };
        if (bakedOccluderSet == null)
            bakedOccluderSet = new HashSet<Renderer>(bakedOccluders);
        // Far enough to cover the whole volume from any panel (the map stores linear distance, so the range is free).
        // With a pull-back the near plane stays just in front of the panel, so nothing behind the panel casts a shadow.
        float back = Mathf.Max(shadowPullBack, 0f);
        Matrix4x4 proj = Matrix4x4.Perspective(shadowFov, 1f, back + 0.05f, ShadowFar(back));
        for (int i = 0; i < shadowSlots; i++)
        {
            Panel panel = panels[slotOrder[i]];
            Vector3 normal = panel.normal.normalized;
            Vector3 eye = panel.origin + panel.axisX * 0.5f + panel.axisY * 0.5f + normal * (0.01f - back);
            Matrix4x4 view = Matrix4x4.Scale(new Vector3(1f, 1f, -1f))
                * Matrix4x4.TRS(eye, Quaternion.LookRotation(normal, panel.axisY.normalized), Vector3.one).inverse;
            shadowVP[i] = proj * view;
            // A panel with a smaller map draws into the corner of its slice.
            int size = Mathf.Min(ShadowResolutionOf(panel), shadowMaps.width);
            float part = (float)size / shadowMaps.width;
            shadowRects[i] = new Vector4(part, part, (size - 0.5f) / shadowMaps.width, (size - 0.5f) / shadowMaps.width);
            momentRects[i] = new Vector4(Mathf.Max(size / shadowMoments.width, 1), 0f, 0f, 0f);
            // Only the corner is cleared and drawn: nothing reads the rest of the slice.
            c.SetRenderTarget(shadowMaps, 0, CubemapFace.Unknown, i);
            c.SetViewport(new Rect(0f, 0f, size, size));
            c.ClearRenderTarget(true, true, new Color(1e5f, 0f, 0f, 0f));
            c.SetViewProjectionMatrices(view, proj);
            bool leaveOutBaked = UsesBakedStatic(panel); // their shadows are in the weights already
            foreach (Renderer r in casters)
            {
                if (!leaveOutBaked || !bakedOccluderSet.Contains(r))
                    c.DrawRenderer(r, depthMaterial, 0, 0);
            }
        }
        if (moments)
            AppendShadowMoments(c);
    }

    // The smaller, filterable copy of the shadow maps for the fog.
    private void AppendShadowMoments(CommandBuffer c)
    {
        shadowMomentsStale = false;
        c.SetComputeTextureParam(compute, kShadowMoments, "_MomentSrc", shadowMaps);
        c.SetComputeTextureParam(compute, kShadowMoments, "_MomentDst", shadowMoments);
        c.SetComputeVectorParam(compute, "_MomentParams", new Vector4(shadowMaps.width / shadowMoments.width, ShadowFar(Mathf.Max(shadowPullBack, 0f)), 0f, 0f));
        c.SetComputeVectorArrayParam(compute, "_MomentRects", momentRects);
        c.DispatchCompute(compute, kShadowMoments, Groups(shadowMoments.width, 8), Groups(shadowMoments.height, 8), shadowSlots);
        c.GenerateMips(shadowMoments);
    }

    // Far plane of the shadow maps (distance from their eye). Also stands for "nothing there" in the copy for the fog.
    private float ShadowFar(float back)
    {
        return back + Mathf.Max(80f, volumeSize.magnitude * 1.5f);
    }

    public void RenderShadowMaps()
    {
        if (!Ready)
            return;
        cmd.Clear();
        AppendShadowMaps(cmd);
        Graphics.ExecuteCommandBuffer(cmd);
        if (LedGiAreas.DrivesGlobals(this))
            SetGlobals();
    }

    /// <summary>
    /// Adds the LED fog to target: of this area, or of every area with fog when it is the main one. Call it after the camera has rendered (with cam.targetTexture set to target).
    /// drawDepth: draw the scene depth for the fog here; pass false to reuse the depth of the previous call.
    /// </summary>
    public void AppendFog(CommandBuffer c, Camera cam, RenderTexture target, bool drawDepth, bool flipY)
    {
        RenderTexture depth = drawDepth ? null : fogDepth;
        // Here the spot lights always go through the grid: the beam cones are drawn by the automatic per-camera pass only.
        if (!AppendFogFroxels(c, cam, target.width, target.height, ref depth, flipY, false, true))
            return;
        c.SetGlobalTexture("_LedGiFogDepth", depth);
        c.SetGlobalTexture("_LedGiFogFroxels", froxelIntegrated);
        c.SetGlobalVector("_LedGiFogFroxelParams", froxelParams);
        c.SetRenderTarget(target);
        c.DrawProcedural(Matrix4x4.identity, fogMaterial, FroxelCompositePass, MeshTopology.Triangles, 3, 1);
    }

    // The areas whose light or fog goes into the grid of the camera that is about to render. Those without fog are there
    // for the light they give to the fog of an area they overlap.
    private static readonly List<LedGiArea> fogAreas = new List<LedGiArea>();
    private static readonly List<LedGiBeams> fogBeams = new List<LedGiBeams>();
    private static readonly Vector4[] fogAreaMin = new Vector4[MaxAreas];     // w: density of its fog, 0: none
    private static readonly Vector4[] fogAreaMax = new Vector4[MaxAreas];
    private static readonly Vector4[] fogAreaFadeMin = new Vector4[MaxAreas];
    private static readonly Vector4[] fogAreaFadeMax = new Vector4[MaxAreas];

    private static bool AnyFogIn(IReadOnlyList<LedGiArea> areas)
    {
        for (int i = 0; i < areas.Count; i++)
        {
            if (areas[i].fog)
                return true;
        }
        return false;
    }

    // This area draws the fog of all of them while it is the main one.
    private bool AnyFog()
    {
        return LedGiAreas.Main == this ? AnyFogIn(LedGiAreas.Lit) : fog;
    }

    private Bounds VolumeBounds => new Bounds(volumeMin + volumeSize * 0.5f, volumeSize);

    /// <summary>
    /// Fills fogAreas and returns the area whose Grid Size and Max Distance are used: the first one with fog. Null: there
    /// is no fog in view. always: this area has fog even while its fog is off (a script asks for it).
    /// </summary>
    private LedGiArea CollectFogAreas(Camera cam, bool always)
    {
        fogAreas.Clear();
        IReadOnlyList<LedGiArea> lit = LedGiAreas.Lit;
        if (lit.Count < 2 || LedGiAreas.Main != this)
        {
            fogAreas.Add(this);
            return fog || always ? this : null;
        }
        GeometryUtility.CalculateFrustumPlanes(cam, cameraPlanes);
        LedGiArea first = null;
        for (int pass = 0; pass < 2; pass++)
        {
            int foggy = fogAreas.Count;
            for (int i = 0; i < lit.Count; i++)
            {
                LedGiArea area = lit[i];
                bool hasFog = area.fog || (always && area == this);
                if (hasFog != (pass == 0) || !area.Ready || area.shadowMaps == null)
                    continue;
                Bounds box = area.VolumeBounds;
                if (!GeometryUtility.TestPlanesAABB(cameraPlanes, box))
                    continue;
                bool used = pass == 0;
                for (int k = 0; k < foggy && !used; k++)
                    used = fogAreas[k].VolumeBounds.Intersects(box);
                if (!used)
                    continue;
                if (first == null)
                    first = area;
                fogAreas.Add(area);
            }
            if (first == null)
                return null;
        }
        return first;
    }

    /// <summary>
    /// Froxel fog: fills a camera-aligned grid with the light scattered in each cell (per-panel volumes x shadow maps) and
    /// accumulates it along the view direction. The result is added to the camera color separately, with one read per pixel.
    /// The areas add their light and their fog to the same grid one after another, so fog behind fog comes out right.
    /// depth: forward distance of the scene seen from the camera; pass null to have it drawn here.
    /// spotBeams: leave the spot lights out of the grid where an area draws their beams as cones (see fogBeams).
    /// Returns false when no volume with fog is in front of the camera (nothing to add).
    /// </summary>
    private bool AppendFogFroxels(CommandBuffer c, Camera cam, int width, int height, ref RenderTexture depth, bool flipY, bool spotBeams,
        bool always = false)
    {
        fogBeams.Clear();
        LedGiArea first = CollectFogAreas(cam, always);
        if (first == null)
            return false;
        if (fogMaterial == null)
            fogMaterial = new Material(Shader.Find("Hidden/LedGi/Fog")) { hideFlags = HideFlags.HideAndDontSave };
        if (depthMaterial == null)
            depthMaterial = new Material(Shader.Find("Hidden/LedGi/Depth")) { hideFlags = HideFlags.HideAndDontSave };

        // The fog exists inside the volumes only, so the slices cover just the depth range the volumes with fog occupy.
        Transform t = cam.transform;
        float nearest = float.MaxValue, farthest = float.MinValue;
        bool cut = LedGiAreas.Cut;
        for (int k = 0; k < fogAreas.Count; k++)
        {
            LedGiArea area = fogAreas[k];
            bool hasFog = area.fog || (always && area == this);
            Vector3 lo = area.volumeMin, hi = area.volumeMin + area.volumeSize;
            fogAreaMin[k] = new Vector4(lo.x, lo.y, lo.z, hasFog ? Mathf.Max(area.fogDensity, 0f) : 0f);
            fogAreaMax[k] = hi;
            fogAreaFadeMin[k] = LedGiAreas.Inverse(cut ? area.fadeMin : Vector3.zero, 0f);
            fogAreaFadeMax[k] = LedGiAreas.Inverse(cut ? area.fadeMax : Vector3.zero, 0f);
            if (!hasFog)
                continue;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = lo + Vector3.Scale(area.volumeSize, new Vector3(i & 1, (i >> 1) & 1, (i >> 2) & 1));
                float forward = Vector3.Dot(corner - t.position, t.forward);
                nearest = Mathf.Min(nearest, forward);
                farthest = Mathf.Max(farthest, forward);
            }
        }
        float start = Mathf.Max(nearest, cam.nearClipPlane);
        float end = Mathf.Min(Mathf.Min(farthest, cam.farClipPlane), start + Mathf.Max(first.fogMaxDistance, 0.01f));
        if (end <= start + 0.01f)
            return false;

        Vector3Int resolution = first.fogFroxelResolution;
        var size = new Vector3Int(Mathf.Clamp(resolution.x, 8, 512), Mathf.Clamp(resolution.y, 8, 512), Mathf.Clamp(resolution.z, 8, 512));
        if (froxelScatter == null || froxelScatter.width != size.x || froxelScatter.height != size.y || froxelScatter.volumeDepth != size.z)
        {
            Destroy(ref froxelScatter);
            Destroy(ref froxelAdd);
            Destroy(ref froxelIntegrated);
            froxelScatter = MakeFroxels(size);
            froxelIntegrated = MakeFroxels(size);
        }
        if (fogAreas.Count > 1 && froxelAdd == null)
            froxelAdd = MakeFroxels(size);

        bool collected = false;
        if (depth == null)
        {
            if (fogDepth == null || fogDepth.width != width || fogDepth.height != height)
            {
                Destroy(ref fogDepth);
                fogDepth = new RenderTexture(width, height, 24, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear)
                {
                    filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave,
                };
                fogDepth.Create();
            }
            CollectCasters(true);
            collected = true;
            c.SetRenderTarget(fogDepth);
            c.ClearRenderTarget(true, true, new Color(1e5f, 0f, 0f, 0f));
            c.SetViewProjectionMatrices(cam.worldToCameraMatrix, cam.projectionMatrix);
            foreach (Renderer r in casters)
                c.DrawRenderer(r, depthMaterial, 0, 1);
            depth = fogDepth;
        }
        // The shadow maps of the other areas are drawn when they are needed (see AppendOtherAreas).
        foreach (LedGiArea area in fogAreas)
        {
            if (area == this || area.shadowSlots == 0)
                continue;
            if (area.shadowMapsStale)
            {
                if (!collected)
                    CollectCasters(true);
                collected = true;
                area.PickCasters(this);
                area.DrawShadowMaps(c, true);
            }
            else if (area.shadowMomentsStale)
                area.AppendShadowMoments(c);
        }

        cam.CalculateFrustumCorners(new Rect(0f, 0f, 1f, 1f), 1f, Camera.MonoOrStereoscopicEye.Mono, frustumCorners);
        var grid = new FogGrid
        {
            size = size, range = new Vector4(start, end - start, FroxelExponent, 0f), position = t.position,
            rayBL = t.TransformVector(frustumCorners[0]), rayTL = t.TransformVector(frustumCorners[1]),
            rayTR = t.TransformVector(frustumCorners[2]), rayBR = t.TransformVector(frustumCorners[3]),
        };
        c.SetGlobalVector("_LedGiFogRayBL", grid.rayBL);
        c.SetGlobalVector("_LedGiFogRayTL", grid.rayTL);
        c.SetGlobalVector("_LedGiFogRayTR", grid.rayTR);
        c.SetGlobalVector("_LedGiFogRayBR", grid.rayBR);
        c.SetGlobalVector("_LedGiFogCamPos", grid.position);
        c.SetGlobalVector("_LedGiFogParams", new Vector4(first.fogDensity, first.fogMaxDistance, 0f, flipY ? 1f : 0f));
        c.SetGlobalVector("_LedGiFogAreaParams", new Vector4(fogAreas.Count, 0f, 0f, 0f));
        c.SetGlobalVectorArray("_LedGiFogAreaMin", fogAreaMin);
        c.SetGlobalVectorArray("_LedGiFogAreaMax", fogAreaMax);
        c.SetGlobalVectorArray("_LedGiFogAreaFadeMin", fogAreaFadeMin);
        c.SetGlobalVectorArray("_LedGiFogAreaFadeMax", fogAreaFadeMax);
        froxelParams = new Vector4(start, 1f / (end - start), 1f / FroxelExponent, size.z);

        for (int k = 0; k < fogAreas.Count; k++)
        {
            fogAreas[k].AppendFogInject(c, grid, k, k > 0 ? froxelAdd : null, froxelScatter, spotBeams, first);
            if (k + 1 < fogAreas.Count)
                (froxelScatter, froxelAdd) = (froxelAdd, froxelScatter);
        }
        c.SetComputeVectorParam(compute, "_FogSize", new Vector4(size.x, size.y, size.z, 0f));
        c.SetComputeTextureParam(compute, kFogIntegrate, "_FogSrc", froxelScatter);
        c.SetComputeTextureParam(compute, kFogIntegrate, "_FogDst", froxelIntegrated);
        c.DispatchCompute(compute, kFogIntegrate, Groups(size.x, 8), Groups(size.y, 8), 1);
        return true;
    }

    // The fog grid of a camera.
    private struct FogGrid
    {
        public Vector3Int size;
        public Vector4 range; // _FogRange in LedGi.compute
        public Vector3 position;
        public Vector4 rayBL, rayTL, rayTR, rayBR; // view ray per meter of forward distance (the four screen corners)
    }

    /// <summary>
    /// Adds the light and the fog of this area to the grid: from sum (null: the grid is empty so far) to target.
    /// index: its place in fogAreas. first: the area whose settings count for the beams of all of them.
    /// </summary>
    private void AppendFogInject(CommandBuffer c, in FogGrid grid, int index, RenderTexture sum, RenderTexture target, bool spotBeams, LedGiArea first)
    {
        float density = fogAreaMin[index].w;
        Texture barR = null, barG = null, barB = null;
        Vector4 barMin = Vector4.zero, barInvSize = Vector4.one;
        bool bars;
        if (LedGiAreas.DrivesGlobals(this))
        {
            barR = Shader.GetGlobalTexture("_LedGiBarShR");
            barG = Shader.GetGlobalTexture("_LedGiBarShG");
            barB = Shader.GetGlobalTexture("_LedGiBarShB");
            bars = Shader.GetGlobalVector("_LedGiBarParams").x > 0.5f && barR != null && barG != null && barB != null;
            if (bars)
            {
                barMin = Shader.GetGlobalVector("_LedGiBarVolMin");
                barMin.w = Shader.GetGlobalVector("_LedGiBarParams").z; // 1: the bar volume uses the area's voxel positions
                barInvSize = Shader.GetGlobalVector("_LedGiBarVolInvSize");
            }
        }
        else
        {
            bars = sharedBars != null && sharedBars.VolumeR != null;
            if (bars)
            {
                barR = sharedBars.VolumeR;
                barG = sharedBars.VolumeG;
                barB = sharedBars.VolumeB;
                barMin = sharedBars.volumeMin;
                barMin.w = sharedBars.UsesAreaGrid ? 1f : 0f;
                barInvSize = new Vector4(1f / sharedBars.volumeSize.x, 1f / sharedBars.volumeSize.y, 1f / sharedBars.volumeSize.z, 0f);
            }
        }

        int fogPanels = Mathf.Min(panels.Count, MaxPanels);
        c.SetComputeVectorParam(compute, "_FogSize", new Vector4(grid.size.x, grid.size.y, grid.size.z, fogPanels));
        c.SetComputeVectorParam(compute, "_FogCamPos", grid.position);
        c.SetComputeVectorParam(compute, "_FogRayBL", grid.rayBL);
        c.SetComputeVectorParam(compute, "_FogRayTL", grid.rayTL);
        c.SetComputeVectorParam(compute, "_FogRayTR", grid.rayTR);
        c.SetComputeVectorParam(compute, "_FogRayBR", grid.rayBR);
        c.SetComputeVectorParam(compute, "_FogRange", grid.range);
        c.SetComputeVectorParam(compute, "_FogArea", new Vector4(index, fogAreas.Count, sum != null ? 1f : 0f, 0f));
        c.SetComputeVectorArrayParam(compute, "_FogAreaMin", fogAreaMin);
        c.SetComputeVectorArrayParam(compute, "_FogAreaMax", fogAreaMax);
        c.SetComputeVectorArrayParam(compute, "_FogAreaFadeMin", fogAreaFadeMin);
        c.SetComputeVectorArrayParam(compute, "_FogAreaFadeMax", fogAreaFadeMax);
        c.SetComputeVectorParam(compute, "_FogVolMin", volumeMin);
        c.SetComputeVectorParam(compute, "_FogVolInvSize", new Vector4(1f / volumeSize.x, 1f / volumeSize.y, 1f / volumeSize.z, 0f));
        c.SetComputeVectorParam(compute, "_FogAtlas", new Vector4(PanelSlots, VoxelResolution.x, shadowFlipY ? 1f : 0f, bars ? 1f : 0f));
        FillPanelRects();
        FillSlotPlanes();
        c.SetComputeVectorParam(compute, "_FogShadow", new Vector4(shadowBias, 1f / 0.02f, fogAttenuatesLight ? density : 0f, shadowSlots));
        c.SetComputeMatrixArrayParam(compute, "_FogShadowVP", shadowVP);
        c.SetComputeVectorArrayParam(compute, "_FogPanelPlanes", panelPlanes);
        c.SetComputeVectorArrayParam(compute, "_FogSlotRanges", slotRanges);
        c.SetComputeVectorParam(compute, "_FogFlatParams", new Vector4(flatCount, flatMargin, HasSharedSlot ? 1f : 0f, 0f));
        c.SetComputeVectorArrayParam(compute, "_FogFlatMargins", flatMargins);
        SetGridParams(c);
        c.SetComputeVectorArrayParam(compute, "_FogFlatPlanes", flatPlanes);
        c.SetComputeVectorArrayParam(compute, "_FogFlatOrigins", flatOrigins);
        c.SetComputeVectorArrayParam(compute, "_FogFlatAxesX", flatAxesX);
        c.SetComputeVectorArrayParam(compute, "_FogFlatAxesY", flatAxesY);
        c.SetComputeVectorArrayParam(compute, "_FogPanelOrigins", fogPanelOrigins);
        c.SetComputeVectorArrayParam(compute, "_FogPanelAxesX", fogPanelAxesX);
        c.SetComputeVectorArrayParam(compute, "_FogPanelAxesY", fogPanelAxesY);
        beams.count = 0;
        spotBeams &= fogSharpSpotBeams;
        c.SetComputeVectorParam(compute, "_FogLights", new Vector4(fogRegularLights && density > 0f ? CollectFogLights(spotBeams) : 0, Mathf.Max(fogRegularLightIntensity, 0f), 0f, 0f));
        c.SetComputeVectorArrayParam(compute, "_FogLightPositions", fogLightPositions);
        c.SetComputeVectorArrayParam(compute, "_FogLightColors", fogLightColors);
        c.SetComputeVectorArrayParam(compute, "_FogLightDirections", fogLightDirections);
        c.SetComputeVectorParam(compute, "_FogBarVolMin", barMin);
        c.SetComputeVectorParam(compute, "_FogBarVolInvSize", barInvSize);
        c.SetComputeTextureParam(compute, kFogInject, "_FogShadowMoments", shadowMoments);
        // x: half the light size (m), y: pull-back of the shadow maps' eye (m), z: uv per meter at 1 m, w: size of the moments (pixels)
        c.SetComputeVectorParam(compute, "_FogSoft", new Vector4(lightSize * 0.5f * FogShadowLightScale, Mathf.Max(shadowPullBack, 0f),
            0.5f / Mathf.Tan(shadowFov * 0.5f * Mathf.Deg2Rad), shadowMoments.width));
        c.SetComputeTextureParam(compute, kFogInject, "_AtlasR", shR);
        c.SetComputeTextureParam(compute, kFogInject, "_AtlasG", shG);
        c.SetComputeTextureParam(compute, kFogInject, "_AtlasB", shB);
        c.SetComputeTextureParam(compute, kFogInject, "_BarR", bars ? barR : shR);
        c.SetComputeTextureParam(compute, kFogInject, "_BarG", bars ? barG : shG);
        c.SetComputeTextureParam(compute, kFogInject, "_BarB", bars ? barB : shB);
        c.SetComputeTextureParam(compute, kFogInject, "_FogSrc", sum != null ? sum : shR); // not read without a sum
        c.SetComputeTextureParam(compute, kFogInject, "_FogDst", target);
        c.DispatchCompute(compute, kFogInject, Groups(grid.size.x, 4), Groups(grid.size.y, 4), Groups(grid.size.z, 4));

        if (beams.count == 0)
            return;
        GroupBeams();
        beams.area = index;
        beams.parameters = new Vector4(density, fogAttenuatesLight ? density : 0f, 0.25f * Mathf.Max(fogRegularLightIntensity, 0f), 0f);
        beams.tableSize = new Vector4(BeamTablePlaces, BeamTableOffsets, BeamTableDirections, 0f);
        beams.castShadows = fogBeamShadows;
        beams.shadowDownscale = first.fogBeamShadowDownscale;
        beams.referenceSteps = Mathf.Clamp(first.fogBeamReferenceSteps, 0, 256);
        fogBeams.Add(beams);
    }

    /// <summary>
    /// Fills the fog light arrays with the point and spot lights that reach the volume and returns how many there are.
    /// spotBeams: the spot lights go to the beam arrays (beams) instead.
    /// </summary>
    private int CollectFogLights(bool spotBeams)
    {
        // Looking the lights up allocates, so it is not done every frame; a light that appears is picked up within half a second.
        float now = Time.realtimeSinceStartup;
        if (now - sceneLightsTime > 0.5f || now < sceneLightsTime)
        {
            sceneLights = FindObjectsByType<Light>(FindObjectsSortMode.None);
            sceneLightsTime = now;
        }

        var volume = new Bounds(volumeMin + volumeSize * 0.5f, volumeSize);
        bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
        int count = 0;
        foreach (Light light in sceneLights)
        {
            if (light == null || !light.isActiveAndEnabled || light.intensity <= 0f || light.range <= 0f)
                continue;
            if (light.type != LightType.Point && light.type != LightType.Spot)
                continue;
            Transform lt = light.transform;
            Vector3 position = lt.position;
            if (volume.SqrDistance(position) >= light.range * light.range)
                continue; // does not reach the volume

            Color color = (linear ? light.color.linear : light.color) * light.intensity;
            if (light.useColorTemperature)
                color *= Mathf.CorrelatedColorTemperatureToRGB(light.colorTemperature);
            // cone falloff of a spot light, as URP computes it: saturate(cos x scale + offset)^2
            float scale = 0f, offset = 1f;
            if (light.type == LightType.Spot)
            {
                float cosOuter = Mathf.Cos(Mathf.Deg2Rad * light.spotAngle * 0.5f);
                float cosInner = Mathf.Cos(Mathf.Deg2Rad * Mathf.Min(light.innerSpotAngle, light.spotAngle) * 0.5f);
                scale = 1f / Mathf.Max(cosInner - cosOuter, 0.001f);
                offset = -cosOuter * scale;
            }
            Vector3 forward = lt.forward;
            var positionRange = new Vector4(position.x, position.y, position.z, 1f / (light.range * light.range));
            var colorOffset = new Vector4(color.r, color.g, color.b, offset);
            var directionScale = new Vector4(forward.x, forward.y, forward.z, scale);
            if (spotBeams && light.type == LightType.Spot)
            {
                if (beams.count >= MaxFogLights)
                    continue;
                Vector3 right = lt.right;
                beams.lights[beams.count] = light;
                beams.positions[beams.count] = positionRange;
                beams.colors[beams.count] = colorOffset;
                beams.directions[beams.count] = directionScale;
                beams.rights[beams.count] = new Vector4(right.x, right.y, right.z, Mathf.Tan(Mathf.Deg2Rad * light.spotAngle * 0.5f));
                beams.count++;
            }
            else
            {
                if (count >= MaxFogLights)
                    continue;
                fogLightPositions[count] = positionRange;
                fogLightColors[count] = colorOffset;
                fogLightDirections[count] = directionScale;
                count++;
            }
        }
        return count;
    }

    /// <summary>
    /// Orders the beams so that lights with the same cookie follow each other (one draw call per cookie) and makes sure
    /// each cookie has its table.
    /// </summary>
    private void GroupBeams()
    {
        beams.groups.Clear();
        int count = beams.count;
        for (int i = 0; i < count; i++)
        {
            Texture cookie = fogBeamCookies ? beams.lights[i].cookie : null;
            beamCookies[i] = cookie != null && cookie.dimension == TextureDimension.Tex2D ? cookie : null;
        }
        int placed = 0;
        while (placed < count)
        {
            Texture cookie = beamCookies[placed];
            var group = new LedGiBeams.Group { first = placed };
            for (int i = placed; i < count; i++)
            {
                if (!ReferenceEquals(beamCookies[i], cookie))
                    continue;
                SwapBeams(i, placed);
                placed++;
            }
            group.count = placed - group.first;
            if (cookie != null)
            {
                group.table = BeamTable(cookie);
                group.cookie = group.table != null ? cookie : null;
                group.mask = CookieMask(cookie);
            }
            beams.groups.Add(group);
        }
        for (int i = 0; i < count; i++)
            beamCookies[i] = null;
    }

    private void SwapBeams(int a, int b)
    {
        if (a == b)
            return;
        (beams.lights[a], beams.lights[b]) = (beams.lights[b], beams.lights[a]);
        (beams.positions[a], beams.positions[b]) = (beams.positions[b], beams.positions[a]);
        (beams.colors[a], beams.colors[b]) = (beams.colors[b], beams.colors[a]);
        (beams.directions[a], beams.directions[b]) = (beams.directions[b], beams.directions[a]);
        (beams.rights[a], beams.rights[b]) = (beams.rights[b], beams.rights[a]);
        (beamCookies[a], beamCookies[b]) = (beamCookies[b], beamCookies[a]);
    }

    /// <summary>
    /// The table of a cookie image: the cookie added up along every line of the image (see BeamLineTable in
    /// LedGi.compute). Built the first time the image is seen; it does not depend on the light or the camera.
    /// Returns null when there are already too many tables (the cookie is then left out of the fog).
    /// </summary>
    private RenderTexture BeamTable(Texture cookie)
    {
        if (beamTables.TryGetValue(cookie, out RenderTexture table) && table != null)
            return table;
        if (beamTables.Count >= MaxBeamTables)
        {
            // drop the tables of cookies that no longer exist
            deadCookies.Clear();
            foreach (KeyValuePair<Texture, RenderTexture> pair in beamTables)
                if (pair.Key == null)
                    deadCookies.Add(pair.Key);
            foreach (Texture dead in deadCookies)
            {
                RenderTexture old = beamTables[dead];
                Destroy(ref old);
                beamTables.Remove(dead);
            }
            if (beamTables.Count >= MaxBeamTables)
                return null;
        }
        table = new RenderTexture(BeamTablePlaces, BeamTableOffsets, 0, GraphicsFormat.R16_UNorm)
        {
            dimension = TextureDimension.Tex3D, volumeDepth = BeamTableDirections, enableRandomWrite = true,
            filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave,
            name = "LedGi Beam Table",
        };
        table.Create();
        compute.SetTexture(kBeamLineTable, "_BeamCookie", cookie);
        compute.SetTexture(kBeamLineTable, "_BeamTable", table);
        compute.SetVector("_BeamTableSize", new Vector4(BeamTablePlaces, BeamTableOffsets, BeamTableDirections, 8f));
        compute.SetVector("_BeamCookieMask", CookieMask(cookie));
        compute.Dispatch(kBeamLineTable, Groups(BeamTableOffsets, 8), Groups(BeamTableDirections, 8), 1);
        beamTables[cookie] = table;
        return table;
    }

    /// <summary>Channels of a cookie that make up its brightness (the fog treats a cookie as a grayscale image).</summary>
    private static Vector4 CookieMask(Texture cookie)
    {
        GraphicsFormat format = cookie.graphicsFormat;
        if (GraphicsFormatUtility.IsAlphaOnlyFormat(format))
            return new Vector4(0f, 0f, 0f, 1f);
        if (GraphicsFormatUtility.GetComponentCount(format) == 1)
            return new Vector4(1f, 0f, 0f, 0f);
        return new Vector4(1f / 3f, 1f / 3f, 1f / 3f, 0f);
    }

    private static RenderTexture MakeFroxels(Vector3Int size)
    {
        var rt = new RenderTexture(size.x, size.y, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
        {
            dimension = TextureDimension.Tex3D, volumeDepth = size.z, enableRandomWrite = true,
            filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave,
        };
        rt.Create();
        return rt;
    }

    /// <summary>
    /// Builds the shadow mask: draws the depth from the camera, computes the per-panel shadows at reduced resolution and blurs once.
    /// In receiver mode 7 the receivers only read this mask once.
    /// </summary>
    public void AppendShadowMask(CommandBuffer c, Camera cam, int width, int height, int downscale, bool drawDepth, bool flipY)
    {
        if (fogMaterial == null)
            fogMaterial = new Material(Shader.Find("Hidden/LedGi/Fog")) { hideFlags = HideFlags.HideAndDontSave };
        if (depthMaterial == null)
            depthMaterial = new Material(Shader.Find("Hidden/LedGi/Depth")) { hideFlags = HideFlags.HideAndDontSave };
        if (maskDepth == null || maskDepth.width != width || maskDepth.height != height || maskA.width != width / downscale)
        {
            Destroy(ref maskDepth);
            Destroy(ref maskA);
            Destroy(ref maskB);
            maskDepth = new RenderTexture(width, height, 24, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear)
            {
                filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave,
            };
            maskDepth.Create();
            maskA = MakeFog(width / downscale, height / downscale);
            maskB = MakeFog(width / downscale, height / downscale);
        }

        if (drawDepth)
        {
            CollectCasters(true);
            c.SetRenderTarget(maskDepth);
            c.ClearRenderTarget(true, true, new Color(1e5f, 0f, 0f, 0f));
            c.SetViewProjectionMatrices(cam.worldToCameraMatrix, cam.projectionMatrix);
            foreach (Renderer r in casters)
                c.DrawRenderer(r, depthMaterial, 0, 1);
        }

        cam.CalculateFrustumCorners(new Rect(0f, 0f, 1f, 1f), 1f, Camera.MonoOrStereoscopicEye.Mono, frustumCorners);
        Transform t = cam.transform;
        c.SetGlobalVector("_LedGiFogRayBL", t.TransformVector(frustumCorners[0]));
        c.SetGlobalVector("_LedGiFogRayTL", t.TransformVector(frustumCorners[1]));
        c.SetGlobalVector("_LedGiFogRayTR", t.TransformVector(frustumCorners[2]));
        c.SetGlobalVector("_LedGiFogRayBR", t.TransformVector(frustumCorners[3]));
        c.SetGlobalVector("_LedGiFogCamPos", t.position);
        c.SetGlobalVector("_LedGiFogParams", new Vector4(fogDensity, fogMaxDistance, 0f, flipY ? 1f : 0f));
        c.SetGlobalTexture("_LedGiFogDepth", maskDepth);
        c.SetRenderTarget(maskA);
        // Mask: visible fraction of each panel (mode 7). Ratio: ratio of shadowed to unshadowed light (mode 8)
        c.SetGlobalVector("_LedGiMaskDepthSize", new Vector4(maskDepth.width, maskDepth.height, 1f / maskDepth.width, 1f / maskDepth.height));
        c.DrawProcedural(Matrix4x4.identity, fogMaterial, debugMode == 8 ? RatioPass : MaskPass, MeshTopology.Triangles, 3, 1);
        AppendMaskBlur(c, maskA, maskB);
        c.SetGlobalTexture(ShadowMaskId, maskA);
        c.SetGlobalVector("_LedGiShadowMaskSize", new Vector4(maskA.width, maskA.height, 1f / maskA.width, 1f / maskA.height));
        AppendOtherAreas(c, cam, !drawDepth);
    }

    private void AppendMaskBlur(CommandBuffer c, RenderTexture mask, RenderTexture scratch)
    {
        // Each round reads twice as far as the one before (the same 5 taps), so a few rounds cover a wide area cheaply.
        int rounds = Mathf.Clamp(shadowMaskBlurRounds, 1, 3);
        for (int round = 0; round < rounds; round++)
        {
            float step = 1 << round;
            c.SetGlobalTexture("_LedGiFogSource", mask);
            c.SetGlobalVector("_LedGiFogTexel", new Vector4(step / mask.width, 0f, 0f, 0f));
            c.SetRenderTarget(scratch);
            c.DrawProcedural(Matrix4x4.identity, fogMaterial, BlurPass, MeshTopology.Triangles, 3, 1);
            c.SetGlobalTexture("_LedGiFogSource", scratch);
            c.SetGlobalVector("_LedGiFogTexel", new Vector4(0f, step / mask.height, 0f, 0f));
            c.SetRenderTarget(mask);
            c.DrawProcedural(Matrix4x4.identity, fogMaterial, BlurPass, MeshTopology.Triangles, 3, 1);
        }
    }

    // The main area, with several lit: one ratio of shadowed to unshadowed light for all the other areas together. The
    // light of each area the camera sees is added up with and without its shadows, then the two are divided.
    private void AppendOtherAreas(CommandBuffer c, Camera cam, bool collect)
    {
        IReadOnlyList<LedGiArea> lit = LedGiAreas.Lit;
        if (lit.Count < 2 || LedGiAreas.Main != this)
            return;
        GeometryUtility.CalculateFrustumPlanes(cam, cameraPlanes);
        bool any = false, barsChanged = false;
        for (int i = 1; i < lit.Count; i++)
        {
            LedGiArea area = lit[i];
            if (area.shadowSlots == 0 || area.shadowMaps == null || !area.Ready
                || !GeometryUtility.TestPlanesAABB(cameraPlanes, new Bounds(area.volumeMin + area.volumeSize * 0.5f, area.volumeSize + Vector3.one * 0.1f)))
                continue;
            if (!any)
            {
                any = true;
                if (othersMask == null || othersMask.width != maskA.width || othersMask.height != maskA.height)
                {
                    Destroy(ref othersLit);
                    Destroy(ref othersFull);
                    Destroy(ref othersMask);
                    othersLit = MakeFog(maskA.width, maskA.height);
                    othersFull = MakeFog(maskA.width, maskA.height);
                    othersMask = MakeFog(maskA.width, maskA.height);
                }
                othersTargets[0] = othersLit;
                othersTargets[1] = othersFull;
                c.SetRenderTarget(othersTargets, othersLit);
                c.ClearRenderTarget(false, true, Color.clear);
            }
            if (area.shadowMapsStale)
            {
                if (collect)
                    CollectCasters(true);
                collect = false;
                area.PickCasters(this);
                area.DrawShadowMaps(c, false);
            }
            area.WriteGlobals(c);
            if (area.sharedBars != null)
            {
                area.sharedBars.WriteGlobals(c);
                barsChanged = true;
            }
            c.SetGlobalFloat("_LedGiAreasIndex", i);
            c.SetRenderTarget(othersTargets, othersLit);
            c.DrawProcedural(Matrix4x4.identity, fogMaterial, OthersLightPass, MeshTopology.Triangles, 3, 1);
        }
        if (!any)
            return;
        WriteGlobals(c);
        if (barsChanged)
            LedGiAreas.RestoreBars(c);
        c.SetGlobalTexture("_LedGiAreasLit", othersLit);
        c.SetGlobalTexture("_LedGiAreasFull", othersFull);
        c.SetRenderTarget(othersMask);
        c.DrawProcedural(Matrix4x4.identity, fogMaterial, OthersRatioPass, MeshTopology.Triangles, 3, 1);
        AppendMaskBlur(c, othersMask, othersLit);
        c.SetGlobalTexture("_LedGiAreasMask", othersMask);
        c.SetGlobalVector("_LedGiAreasMaskParams", new Vector4(1f, 0f, 0f, 0f));
    }

    private readonly RenderTargetIdentifier[] othersTargets = new RenderTargetIdentifier[2];

    public void RenderShadowMask(Camera cam, int width, int height, int downscale, bool flipY)
    {
        cmd.Clear();
        AppendShadowMask(cmd, cam, width, height, downscale, true, flipY);
        Graphics.ExecuteCommandBuffer(cmd);
    }

    public void RenderFog(Camera cam, RenderTexture target, bool flipY)
    {
        cmd.Clear();
        AppendFog(cmd, cam, target, true, flipY);
        Graphics.ExecuteCommandBuffer(cmd);
    }

    private static RenderTexture MakeFog(int width, int height)
    {
        var rt = new RenderTexture(width, height, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
        {
            filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave,
        };
        rt.Create();
        return rt;
    }

    private void AppendDownsample(CommandBuffer c, RenderTexture src, RenderTexture dst)
    {
        c.SetComputeTextureParam(compute, kDownsample, "_Src", src);
        c.SetComputeTextureParam(compute, kDownsample, "_Dst", dst);
        c.DispatchCompute(compute, kDownsample, Groups(dst.width, 8), Groups(dst.height, 8), 1);
    }

    private static int Groups(int size, int threads)
    {
        return (size + threads - 1) / threads;
    }

    private void Allocate()
    {
        if (compute == null || panels.Count == 0)
            return;
        Release();
        // The points read from the meshes are for other tile counts: read them again.
        int samples = tilesX * tilesY * LedGiPanelSamples.PerTile;
        foreach (Panel panel in panels)
        {
            if (panel.samplePositions != null && panel.samplePositions.Length > 0 && panel.samplePositions.Length != samples)
            {
                FitPanelsToMeshes();
                break;
            }
        }
        kPattern = compute.FindKernel("Pattern");
        kImage = compute.FindKernel("Image");
        kDownsample = compute.FindKernel("Downsample");
        kTileAverage = compute.FindKernel("TileAverage");
        kVolumeUpdate = compute.FindKernel("VolumeUpdate");
        kVolumeMerge = compute.FindKernel("VolumeMerge");
        kVolumeShare = compute.FindKernel("VolumeShare");
        kFogInject = compute.FindKernel("FogInject");
        kWeightBake = compute.FindKernel("WeightBake");
        kShadowMoments = compute.FindKernel("ShadowMoments");
        kFogIntegrate = compute.FindKernel("FogIntegrate");
        kBeamLineTable = compute.FindKernel("BeamLineTable");
        kTileMerge = compute.FindKernel("TileMerge");
        kVolumeUpdateDirect = compute.FindKernel("VolumeUpdateDirect");

        for (int i = 0; i < panels.Count; i++)
        {
            targets.Add(new PanelTargets
            {
                video = Make2D(VideoWidth, VideoHeight, FilterMode.Bilinear),
                down1 = Make2D(VideoWidth / 2, VideoHeight / 2, FilterMode.Point),
                down2 = Make2D(VideoWidth / 4, VideoHeight / 4, FilterMode.Point),
                down3 = Make2D(VideoWidth / 8, VideoHeight / 8, FilterMode.Point),
            });
        }
        tiles = Make2D(tilesX * panels.Count, tilesY, FilterMode.Point);
        // The levels of merged tiles: each has patches twice as wide as the one before, down to a single patch.
        directLevelCount = 1;
        directLevels[0] = new Vector4(tilesX, tilesY, 0f, 1f);
        int levelRows = 0;
        for (int span = 2; directLevelCount < directLevels.Length; span *= 2)
        {
            int px = (tilesX + span - 1) / span, py = (tilesY + span - 1) / span;
            directLevels[directLevelCount++] = new Vector4(px, py, levelRows, span);
            levelRows += py;
            if (px == 1 && py == 1)
                break;
        }
        tileLevels = Make2D(tilesX * Mathf.Max(panels.Count, 1), Mathf.Max(levelRows, 1), FilterMode.Point);
        for (int i = 0; i < MaxPanels; i++)
            panelDirect[i] = false;
        nodeRoom = 0;
        for (int l = 0; l < directLevelCount; l++)
            nodeRoom += (int)directLevels[l].x * (int)directLevels[l].y;
        nodePacked = new Vector4[nodeRoom * 3];
        for (int i = 0; i < MaxPanels; i++)
            directSource[i] = null;
        AssignSlots();
        shadowMapsDrawn = shadowMomentsStale = false;
        shR = Make3D(PanelSlots);
        shG = Make3D(PanelSlots);
        shB = Make3D(PanelSlots);
        cmd = new CommandBuffer { name = "LedGiArea" };
        {
            mergedR = Make3D(1);
            mergedG = Make3D(1);
            mergedB = Make3D(1);
            // one slice per panel that casts shadows (a small placeholder when none does, so the shaders have something bound)
            int shadowSize = shadowSlots > 0 ? ShadowArraySize() : 4;
            shadowMaps = new RenderTexture(shadowSize, shadowSize, 24, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear)
            {
                dimension = TextureDimension.Tex2DArray,
                volumeDepth = Mathf.Max(shadowSlots, 1),
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            shadowMaps.Create();
            if (panelsFollowRenderers && WeightsMatch)
            {
                int columns = Mathf.Max(weightColumns, 1);
                int voxels = VoxelResolution.x * VoxelResolution.y * VoxelResolution.z;
                liveWeights = new RenderTexture(TileCount * columns, (voxels + columns - 1) / columns, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
                {
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    enableRandomWrite = true,
                    hideFlags = HideFlags.HideAndDontSave,
                };
                liveWeights.Create();
                int perPanel = tilesX * tilesY * LedGiPanelSamples.PerTile;
                sampleBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Mathf.Max(panels.Count, 1) * perPanel * 2, 16);
                nodeBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Mathf.Max(panels.Count, 1) * nodeRoom * 3, 16);
                samplePositions = new Vector3[perPanel];
                sampleAreas = new Vector3[perPanel];
                samplePacked = new Vector4[perPanel * 2];
                // Every panel is worked out once: the baked weights may be for another layout, or missing. Only the panels
                // with baked shadows take theirs, as long as they fit.
                bakedPanels = BakedPanels();
                bakedPanelsCopied = false;
                for (int i = 0; i < MaxPanels; i++)
                    panelMoved[i] = i < panels.Count && (bakedPanels >> i & 1) == 0;
                gridFrozen = true;
            }
            int momentSize = Mathf.Min(shadowSize, ShadowMomentSize);
            shadowMoments = new RenderTexture(momentSize, momentSize, 0, RenderTextureFormat.RGFloat, RenderTextureReadWrite.Linear)
            {
                dimension = TextureDimension.Tex2DArray,
                volumeDepth = Mathf.Max(shadowSlots, 1),
                filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = true,
                autoGenerateMips = false,
                enableRandomWrite = true,
                hideFlags = HideFlags.HideAndDontSave,
            };
            shadowMoments.Create();
        }
    }

    private void Release()
    {
        ClearPanelBlocks(true);
        mainTextureProperties.Clear(); // a shader may have been edited since
        foreach (PanelTargets t in targets)
        {
            Destroy(ref t.video);
            Destroy(ref t.down1);
            Destroy(ref t.down2);
            Destroy(ref t.down3);
        }
        targets.Clear();
        Destroy(ref tiles);
        Destroy(ref shR);
        Destroy(ref shG);
        Destroy(ref shB);
        Destroy(ref mergedR);
        Destroy(ref mergedG);
        Destroy(ref mergedB);
        Destroy(ref shadowMaps);
        Destroy(ref liveWeights);
        Destroy(ref tileLevels);
        if (sampleBuffer != null)
        {
            sampleBuffer.Release();
            sampleBuffer = null;
        }
        if (nodeBuffer != null)
        {
            nodeBuffer.Release();
            nodeBuffer = null;
        }
        gridFrozen = false;
        // placed again for the next allocation: while frozen the grid ignores a change of the volume or its resolution
        gridBuilt = false;
        Destroy(ref shadowMoments);
        Destroy(ref fogDepth);
        Destroy(ref froxelScatter);
        Destroy(ref froxelAdd);
        Destroy(ref froxelIntegrated);
        Destroy(ref maskDepth);
        Destroy(ref maskA);
        Destroy(ref maskB);
        Destroy(ref othersLit);
        Destroy(ref othersFull);
        Destroy(ref othersMask);
        foreach (KeyValuePair<Texture, RenderTexture> pair in beamTables)
        {
            RenderTexture table = pair.Value;
            Destroy(ref table);
        }
        beamTables.Clear();
        PurgeCameraTargets(true);
        if (cmd != null)
        {
            cmd.Release();
            cmd = null;
        }
    }

    private static void Destroy(ref RenderTexture rt)
    {
        if (rt == null)
            return;
        rt.Release();
        if (Application.isPlaying)
            UnityEngine.Object.Destroy(rt);
        else
            UnityEngine.Object.DestroyImmediate(rt);
        rt = null;
    }

    private static RenderTexture Make2D(int width, int height, FilterMode filter)
    {
        var rt = new RenderTexture(width, height, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
        {
            enableRandomWrite = true,
            useMipMap = false,
            filterMode = filter,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave,
        };
        rt.Create();
        return rt;
    }

    private RenderTexture Make3D(int slots)
    {
        var rt = new RenderTexture(VoxelResolution.x * slots, VoxelResolution.y, 0, RenderTextureFormat.ARGBHalf,
            RenderTextureReadWrite.Linear)
        {
            dimension = TextureDimension.Tex3D,
            volumeDepth = VoxelResolution.z,
            enableRandomWrite = true,
            useMipMap = false,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave,
        };
        rt.Create();
        return rt;
    }
}
