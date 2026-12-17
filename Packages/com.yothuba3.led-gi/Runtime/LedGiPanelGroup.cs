using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Many LED surfaces that light the scene as one panel of a LedGiStage: a wall of separate modules, a gallery of screens,
/// signs of any shape. Each LED keeps its own renderer and its own material. The group gives each a few tiles of the
/// panel's image, by its size, and draws the LED's image into them every frame. The LEDs hold their places relative to the
/// group: either the group stays where it is (its light can then hold the baked shadows of static objects), or it moves
/// as one rigid object and its light follows, without shadows.
/// </summary>
[ExecuteAlways, DisallowMultipleComponent]
public sealed class LedGiPanelGroup : MonoBehaviour
{
    /// <summary>Name of the shader pass that draws a LED's image for shaders that make it themselves (see LedGiImagePass.hlsl).</summary>
    public const string ImagePass = "LedGiImage";

    /// <summary>One LED surface.</summary>
    [Serializable]
    public sealed class Led
    {
        [Tooltip("Mesh renderer that shows the LED.")]
        public Renderer renderer;
        [Tooltip("Which material of the renderer is the LED surface (for a mesh that holds the casing as well).")]
        [Min(0)] public int material;
        [Tooltip("Image of the LED. None: the image of its material (its main or emission texture, times its color).")]
        public Texture image;
        [Tooltip("Brightness of the LED's light (0 to 1).")]
        [Range(0f, 1f)] public float brightness = 1f;
        [Tooltip("The LED gives light on both sides. Takes twice the tiles.")]
        public bool twoSided;
        [Tooltip("Tiles along the U and V of the LED's image. 0: shared out by the size of the LEDs.")]
        public Vector2Int tiles;
    }

    /// <summary>The part of the panel's image that holds one side of a LED.</summary>
    [Serializable]
    public struct Cell
    {
        public int led;
        public bool back;
        public RectInt tiles;
        public Rect uv; // the part of UV space the mesh covers: it fills the cell
    }

    // What an LED was when the group was fitted.
    [Serializable]
    private struct Fitted
    {
        public Renderer renderer;
        public Matrix4x4 toGroup;
        public int vertexCount;
        public Bounds bounds;
        public int material;
        public bool twoSided;
        public Vector2Int tiles;
        public float lost;
    }

    [Tooltip("The stage the group lights the scene with. The group is one of its panels.")]
    public LedGiStage stage;
    [Tooltip("The group moves as one rigid object (with its LEDs as children), and its light follows. A moving group casts no shadows. Needs the stage's Setup > Panels Follow Renderers.\n\nOff: the group stays where it is, and the shadows of static objects are baked into its light (re-bake the stage's weights).")]
    public bool moves;
    [Tooltip("The LEDs of the group.")]
    public List<Led> leds = new List<Led>();

    [SerializeField, HideInInspector] private List<Cell> cells = new List<Cell>();
    [SerializeField, HideInInspector] private List<Fitted> fitted = new List<Fitted>();
    [SerializeField, HideInInspector] private Vector2Int fittedTiles;
    [SerializeField, HideInInspector] private string problem;

    private MaterialPropertyBlock block;

    /// <summary>The tiles of every LED, as they were shared out last.</summary>
    public IReadOnlyList<Cell> Cells => cells;
    /// <summary>Why the LEDs could not be fitted (null or empty: they were).</summary>
    public string Problem => problem;

    /// <summary>The panel of the stage that stands for this group, or null.</summary>
    public LedGiStage.Panel Panel => stage != null ? stage.panels.Find(p => p.group == this) : null;

    /// <summary>
    /// Makes the group a panel of its stage, shares the tiles out again and updates the stage. Call it after changing the
    /// group from a script. Returns false when the group cannot light the scene (see Problem).
    /// </summary>
    public bool Apply()
    {
        if (stage == null)
            return false;
        LedGiStage.Panel panel = Panel;
        if (panel == null)
        {
            if (stage.panels.Count >= LedGiStage.MaxPanels)
            {
                problem = "The stage already has " + LedGiStage.MaxPanels + " panels, the most it can hold.";
                return false;
            }
            panel = new LedGiStage.Panel { group = this, grouped = true, castShadows = false, voxelDetail = 0f };
            stage.panels.Add(panel);
        }
        panel.direct = moves;
        panel.bakeStatic = !moves;
        stage.FitPanelsToMeshes();
        if (!stage.FitWeightColumns() && string.IsNullOrEmpty(problem))
            problem = "The stage has too many tiles and voxels: its weights do not fit into one texture. Lower the stage's Setup > Tiles Per Panel or Resolution.";
        if (stage.isActiveAndEnabled)
            stage.Rebuild();
        return string.IsNullOrEmpty(problem);
    }

    /// <summary>Takes the group out of its stage.</summary>
    public void Detach()
    {
        if (stage == null || stage.panels.RemoveAll(p => p.group == this) == 0)
            return;
        if (stage.isActiveAndEnabled)
            stage.Rebuild();
    }

    /// <summary>Adds the renderers below the group that look like LEDs and are not in the list yet. Returns how many.</summary>
    public int AddChildren()
    {
        int before = leds.Count;
        foreach (MeshRenderer r in GetComponentsInChildren<MeshRenderer>(true))
        {
            if (leds.Exists(l => l.renderer == r))
                continue;
            Material[] materials = r.sharedMaterials;
            int material = Array.FindIndex(materials, LooksLikeLed);
            if (material >= 0)
                leds.Add(new Led { renderer = r, material = material });
        }
        return leds.Count - before;
    }

    // The panel shader, a shader that draws its own image, an unlit one, or one that glows.
    private static bool LooksLikeLed(Material material)
    {
        return material != null && material.shader != null && (material.shader.name == "LedGi/Led" || material.FindPass(ImagePass) >= 0
            || material.shader.name.Contains("Unlit") || material.IsKeywordEnabled("_EMISSION"));
    }

#if UNITY_EDITOR
    private void Reset()
    {
        stage = LedGiStage.StageOf(this);
        AddChildren();
    }
#endif

    /// <summary>Share of the LED's surface that gives no light, because its UVs overlap or lie on one line (0 to 1).</summary>
    public float LostSurface(int led)
    {
        return led < fitted.Count ? fitted[led].lost : 0f;
    }

    /// <summary>False when an LED was changed, or moved within the group, since the tiles were shared out.</summary>
    public bool IsFitted()
    {
        if (stage == null || fitted.Count != leds.Count || fittedTiles != new Vector2Int(stage.tilesX, stage.tilesY))
            return false;
        Matrix4x4 toGroup = transform.worldToLocalMatrix;
        for (int i = 0; i < leds.Count; i++)
        {
            Fitted now = Describe(leds[i], toGroup), then = fitted[i];
            if (now.renderer != then.renderer || now.vertexCount != then.vertexCount || now.material != then.material
                || now.twoSided != then.twoSided || now.tiles != then.tiles || (now.bounds.center - then.bounds.center).magnitude > 1e-4f
                || (now.bounds.size - then.bounds.size).magnitude > 1e-4f)
                return false;
            float size = Mathf.Max(now.bounds.size.magnitude, 1e-3f);
            for (int k = 0; k < 16; k++)
            {
                // a millimeter or so: the group's own movement leaves rounding errors
                if (Mathf.Abs(now.toGroup[k] - then.toGroup[k]) > (k < 12 ? 1e-3f / size : 1e-3f))
                    return false;
            }
        }
        return true;
    }

    private static Fitted Describe(Led led, Matrix4x4 toGroup)
    {
        var result = new Fitted { renderer = led.renderer, material = led.material, twoSided = led.twoSided, tiles = led.tiles };
        Mesh mesh = MeshOf(led);
        if (mesh == null)
            return result;
        result.toGroup = toGroup * led.renderer.localToWorldMatrix;
        result.vertexCount = mesh.vertexCount;
        result.bounds = mesh.bounds;
        return result;
    }

    private static Mesh MeshOf(Led led)
    {
        var filter = led.renderer != null ? led.renderer.GetComponent<MeshFilter>() : null;
        return filter != null ? filter.sharedMesh : null;
    }

    // ---------------------------------------------------------------------
    //  Sharing out the tiles
    // ---------------------------------------------------------------------
    private struct Surface
    {
        public Vector3[] vertices; // in the space of the group
        public Vector2[] uvs;      // 0 to 1 over the part the mesh covers
        public int[] triangles;
        public Rect uv;            // that part
        public float width, height; // of the whole image, along the surface (m)
        public float area;         // in the space of the group
    }

    private Surface Read(Led led, Matrix4x4 toGroup)
    {
        var s = new Surface();
        Mesh mesh = MeshOf(led);
        if (mesh == null || (!mesh.isReadable && !Application.isEditor))
            return s;
        Vector2[] uvs = mesh.uv;
        Vector3[] vertices = mesh.vertices;
        if (vertices.Length == 0 || uvs.Length != vertices.Length)
            return s;
        bool part = led.renderer.sharedMaterials.Length > 1 && mesh.subMeshCount > 1;
        int[] triangles = part ? mesh.GetTriangles(Mathf.Min(led.material, mesh.subMeshCount - 1)) : mesh.triangles;
        if (triangles.Length < 3)
            return s;
        Vector2 lo = uvs[triangles[0]], hi = lo;
        foreach (int t in triangles)
        {
            lo = Vector2.Min(lo, uvs[t]);
            hi = Vector2.Max(hi, uvs[t]);
        }
        Vector2 size = hi - lo;
        if (size.x < 1e-6f || size.y < 1e-6f)
            return s;
        Matrix4x4 toWorld = led.renderer.localToWorldMatrix, m = toGroup * toWorld;
        bool mirrored = m.determinant < 0f;
        float uvArea = 0f;
        for (int i = 0; i + 2 < triangles.Length; i += 3)
        {
            int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
            Vector2 u1 = (uvs[b] - uvs[a]) / size, u2 = (uvs[c] - uvs[a]) / size;
            Vector3 e1 = vertices[b] - vertices[a], e2 = vertices[c] - vertices[a];
            s.area += Vector3.Cross(m.MultiplyVector(e1), m.MultiplyVector(e2)).magnitude * 0.5f;
            float det = u1.x * u2.y - u1.y * u2.x;
            if (Mathf.Abs(det) < 1e-12f)
                continue;
            // how far the surface reaches per unit of U and of V
            s.width += toWorld.MultiplyVector((e1 * u2.y - e2 * u1.y) / det).magnitude * Mathf.Abs(det);
            s.height += toWorld.MultiplyVector((e2 * u1.x - e1 * u2.x) / det).magnitude * Mathf.Abs(det);
            uvArea += Mathf.Abs(det);
            if (mirrored)
                (triangles[i + 1], triangles[i + 2]) = (c, b);
        }
        if (uvArea <= 0f)
            return s;
        s.width /= uvArea;
        s.height /= uvArea;
        for (int i = 0; i < vertices.Length; i++)
        {
            vertices[i] = m.MultiplyPoint3x4(vertices[i]);
            uvs[i] = (uvs[i] - lo) / size;
        }
        s.vertices = vertices;
        s.uvs = uvs;
        s.triangles = triangles;
        s.uv = new Rect(lo, size);
        return s;
    }

    /// <summary>
    /// Shares the tiles of a panel (tilesX x tilesY, of which the rows up to usableY are drawn) out over the LEDs and
    /// works out the points they give light from. Called by LedGiStage.FitPanelsToMeshes.
    /// </summary>
    internal void Fit(LedGiStage.Panel panel, int tilesX, int tilesY, int usableY)
    {
        int count = tilesX * tilesY * LedGiPanelSamples.PerTile;
        var positions = new Vector3[count];
        var areas = new Vector3[count];
        Matrix4x4 toGroup = transform.worldToLocalMatrix;
        cells.Clear();
        fitted.Clear();
        fittedTiles = new Vector2Int(tilesX, tilesY);
        problem = null;

        var surfaces = new Surface[leds.Count];
        for (int i = 0; i < leds.Count; i++)
        {
            surfaces[i] = Read(leds[i], toGroup);
            fitted.Add(Describe(leds[i], toGroup));
            if (surfaces[i].vertices == null)
                continue;
            cells.Add(new Cell { led = i, uv = surfaces[i].uv });
            if (leds[i].twoSided)
                cells.Add(new Cell { led = i, uv = surfaces[i].uv, back = true });
        }
        if (cells.Count > 0 && !Share(surfaces, tilesX, usableY))
        {
            problem = "The LEDs need more tiles than the " + tilesX * usableY + " of a panel (at least one for each side that gives light). Raise the stage's Setup > Tiles Per Panel, set fewer Tiles by hand, or split the group.";
            cells.Clear();
        }

        Vector3 lo = Vector3.positiveInfinity, hi = Vector3.negativeInfinity;
        foreach (Cell cell in cells)
        {
            Surface s = surfaces[cell.led];
            int[] triangles = s.triangles;
            if (cell.back)
            {
                triangles = (int[])triangles.Clone();
                for (int i = 0; i + 2 < triangles.Length; i += 3)
                    (triangles[i + 1], triangles[i + 2]) = (triangles[i + 2], triangles[i + 1]);
            }
            int w = cell.tiles.width, h = cell.tiles.height;
            float lit = 0f;
            if (LedGiPanelSamples.FromMesh(s.vertices, s.uvs, triangles, w, h, out Vector3[] p, out Vector3[] a))
            {
                for (int i = 0; i < p.Length; i++)
                {
                    int tile = i / LedGiPanelSamples.PerTile;
                    int to = ((cell.tiles.y + tile / w) * tilesX + cell.tiles.x + tile % w) * LedGiPanelSamples.PerTile + i % LedGiPanelSamples.PerTile;
                    positions[to] = p[i];
                    areas[to] = a[i];
                    lit += a[i].magnitude;
                    if (a[i].sqrMagnitude <= 0f)
                        continue;
                    lo = Vector3.Min(lo, p[i]);
                    hi = Vector3.Max(hi, p[i]);
                }
            }
            Fitted f = fitted[cell.led];
            f.lost = s.area > 0f ? Mathf.Clamp01(1f - lit / s.area) : 0f;
            fitted[cell.led] = f;
        }

        panel.samplePositions = positions;
        panel.sampleAreas = areas;
        panel.curved = true; // not one plane: every point lights what is in front of it
        panel.castShadows = false;
        panel.meshFit = true;
        panel.meshFacing = 1f;
        // The box around the LEDs, for what needs only a rough place (how far the fog is from the panel).
        Bounds b = lo.x <= hi.x ? new Bounds((lo + hi) * 0.5f, hi - lo) : new Bounds(Vector3.zero, Vector3.one * 1e-3f);
        panel.meshOrigin = b.min + new Vector3(0f, 0f, b.extents.z);
        panel.meshAxisX = new Vector3(Mathf.Max(b.size.x, 1e-3f), 0f, 0f);
        panel.meshAxisY = new Vector3(0f, Mathf.Max(b.size.y, 1e-3f), 0f);
        panel.meshAxisZ = new Vector3(0f, 0f, Mathf.Max(b.size.z, 1e-3f));
    }

    // Gives every cell its tiles: as many as fit, all LEDs with tiles of about the same size (m).
    private bool Share(Surface[] surfaces, int tilesX, int tilesY)
    {
        float area = 0f;
        foreach (Cell cell in cells)
            area += surfaces[cell.led].width * surfaces[cell.led].height;
        var sizes = new Vector2Int[cells.Count];
        var places = new Vector2Int[cells.Count];
        float tile = Mathf.Sqrt(Mathf.Max(area, 1e-12f) / (tilesX * tilesY));
        while (true)
        {
            bool smallest = true;
            for (int i = 0; i < sizes.Length; i++)
            {
                Surface s = surfaces[cells[i].led];
                Vector2Int own = leds[cells[i].led].tiles;
                sizes[i] = new Vector2Int(own.x > 0 ? own.x : Mathf.Clamp(Mathf.RoundToInt(s.width / tile), 1, tilesX),
                    own.y > 0 ? own.y : Mathf.Clamp(Mathf.RoundToInt(s.height / tile), 1, tilesY));
                smallest &= (own.x > 0 || sizes[i].x == 1) && (own.y > 0 || sizes[i].y == 1);
            }
            if (Pack(sizes, places, tilesX, tilesY))
                break;
            if (smallest)
                return false;
            tile *= 1.03f;
        }
        Grow(surfaces, sizes, places, tilesX, tilesY);
        for (int i = 0; i < sizes.Length; i++)
        {
            Cell cell = cells[i];
            cell.tiles = new RectInt(places[i], sizes[i]);
            cells[i] = cell;
        }
        return true;
    }

    // Hands out the tiles that are left over: one more at a time to the side whose tiles are the largest (m).
    private void Grow(Surface[] surfaces, Vector2Int[] sizes, Vector2Int[] places, int tilesX, int tilesY)
    {
        var full = new bool[sizes.Length * 2]; // U and V of every cell: set by hand, or no room for more
        for (int i = 0; i < sizes.Length; i++)
        {
            Vector2Int own = leds[cells[i].led].tiles;
            full[i * 2] = own.x > 0;
            full[i * 2 + 1] = own.y > 0;
        }
        var moved = new Vector2Int[places.Length];
        while (true)
        {
            int best = -1;
            float largest = 0f;
            for (int k = 0; k < full.Length; k++)
            {
                Surface s = surfaces[cells[k / 2].led];
                float tile = k % 2 == 0 ? s.width / sizes[k / 2].x : s.height / sizes[k / 2].y;
                if (full[k] || tile <= largest)
                    continue;
                best = k;
                largest = tile;
            }
            if (best < 0)
                return;
            Vector2Int before = sizes[best / 2];
            sizes[best / 2] += best % 2 == 0 ? Vector2Int.right : Vector2Int.up;
            if (Pack(sizes, moved, tilesX, tilesY))
                moved.CopyTo(places, 0);
            else
            {
                sizes[best / 2] = before;
                full[best] = true;
            }
        }
    }

    // Puts rectangles into a grid without overlaps, the tallest first, each as low as it fits.
    private static bool Pack(Vector2Int[] sizes, Vector2Int[] places, int width, int height)
    {
        var order = new int[sizes.Length];
        for (int i = 0; i < order.Length; i++)
            order[i] = i;
        Array.Sort(order, (a, b) => sizes[a].y != sizes[b].y ? sizes[b].y - sizes[a].y : sizes[a].x != sizes[b].x ? sizes[b].x - sizes[a].x : a - b);
        var filled = new int[width]; // rows taken in each column
        foreach (int i in order)
        {
            int bestX = -1, bestY = int.MaxValue;
            for (int x = 0; x + sizes[i].x <= width; x++)
            {
                int y = 0;
                for (int k = x; k < x + sizes[i].x; k++)
                    y = Mathf.Max(y, filled[k]);
                if (y < bestY)
                {
                    bestX = x;
                    bestY = y;
                }
            }
            if (bestX < 0 || bestY + sizes[i].y > height)
                return false;
            places[i] = new Vector2Int(bestX, bestY);
            for (int k = bestX; k < bestX + sizes[i].x; k++)
                filled[k] = bestY + sizes[i].y;
        }
        return true;
    }

    // ---------------------------------------------------------------------
    //  Images
    // ---------------------------------------------------------------------
    private static readonly int CellId = Shader.PropertyToID("_LedGiImageCell");
    private static readonly int UvId = Shader.PropertyToID("_LedGiImageUv");
    private static readonly int BrightnessId = Shader.PropertyToID("_LedGiImageBrightness");
    private static readonly int EmissionMapId = Shader.PropertyToID("_EmissionMap");
    private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    /// <summary>Draws the images of the LEDs into the tiles of the panel. block: pixels of the target per tile.</summary>
    internal void AppendImages(CommandBuffer c, LedGiStage owner, RenderTexture target, int pixelsPerTile, float gain)
    {
        c.SetRenderTarget(target);
        c.ClearRenderTarget(false, true, Color.clear);
        if (!isActiveAndEnabled)
            return;
        if (block == null)
            block = new MaterialPropertyBlock();
        foreach (Cell cell in cells)
        {
            if (cell.led >= leds.Count)
                continue;
            Led led = leds[cell.led];
            float brightness = led.brightness * gain;
            if (led.renderer == null || !led.renderer.enabled || !led.renderer.gameObject.activeInHierarchy || brightness <= 0f)
                continue; // switched off
            var pixels = new RectInt(cell.tiles.position * pixelsPerTile, cell.tiles.size * pixelsPerTile);
            led.renderer.GetSharedMaterials(materials);
            Material material = materials.Count > 0 ? materials[Mathf.Min(led.material, materials.Count - 1)] : null;
            led.renderer.GetPropertyBlock(block);
            if (led.image == null && material != null)
            {
                int pass = material.FindPass(ImagePass);
                if (pass >= 0)
                {
                    block.SetVector(CellId, new Vector4((float)pixels.x / target.width, (float)pixels.y / target.height,
                        (float)pixels.width / target.width, (float)pixels.height / target.height));
                    block.SetVector(UvId, new Vector4(cell.uv.x, cell.uv.y, cell.uv.width, cell.uv.height));
                    block.SetFloat(BrightnessId, brightness);
                    c.SetRenderTarget(target);
                    c.DrawProcedural(Matrix4x4.identity, material, pass, MeshTopology.Triangles, 6, 1, block);
                    continue;
                }
            }
            Texture image = led.image;
            Vector4 st = new Vector4(1f, 1f, 0f, 0f);
            Color color = Color.white;
            if (material != null)
                MaterialImage(owner, material, led.image != null, ref image, ref st, ref color);
            if (!LedGiStage.ImageReady(image))
                continue;
            st = new Vector4(cell.uv.width * st.x, cell.uv.height * st.y, cell.uv.x * st.x + st.z, cell.uv.y * st.y + st.w);
            owner.AppendImage(c, target, image, st, color * brightness, pixels);
        }
        block.Clear();
    }

    private static readonly List<Material> materials = new List<Material>();

    // What a material shows: its emission if it glows, otherwise its main texture times its main color (a plain color when
    // it has no texture). Values set on the renderer (a property block) come before those of the material.
    private void MaterialImage(LedGiStage owner, Material material, bool ownImage, ref Texture image, ref Vector4 st, ref Color color)
    {
        LedGiStage.MainTextureProperty main = owner.MainTextureOf(material);
        if (main.exists)
            st = block.HasVector(main.st) ? block.GetVector(main.st) : Transform(material, main.texture);
        if (ownImage)
            return;
        if (material.IsKeywordEnabled("_EMISSION") && material.HasProperty(EmissionColorId))
        {
            color = block.HasColor(EmissionColorId) ? block.GetColor(EmissionColorId) : material.GetColor(EmissionColorId); // HDR: linear
            if (block.HasTexture(EmissionMapId))
                image = block.GetTexture(EmissionMapId);
            else if (material.HasTexture(EmissionMapId))
                image = material.GetTexture(EmissionMapId);
            if (image == null)
                image = Texture2D.whiteTexture;
            return;
        }
        if (main.color != 0)
            color = (block.HasColor(main.color) ? block.GetColor(main.color) : material.GetColor(main.color)).linear;
        if (main.exists)
            image = block.HasTexture(main.texture) ? block.GetTexture(main.texture) : material.GetTexture(main.texture);
        if (image == null && main.color != 0)
            image = Texture2D.whiteTexture;
    }

    private static Vector4 Transform(Material material, int texture)
    {
        Vector2 scale = material.GetTextureScale(texture), offset = material.GetTextureOffset(texture);
        return new Vector4(scale.x, scale.y, offset.x, offset.y);
    }

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.3f, 0.8f, 1f, 0.8f);
        foreach (Led led in leds)
        {
            Mesh mesh = MeshOf(led);
            if (mesh == null)
                continue;
            Gizmos.matrix = led.renderer.localToWorldMatrix;
            Gizmos.DrawWireCube(mesh.bounds.center, mesh.bounds.size);
        }
    }
#endif
}
