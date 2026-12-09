using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Experiment: a corridor lit by LED bars scattered over the floor, walls and ceiling (no shadows, one merged volume).
/// </summary>
public static partial class LedGiBuilder
{
    private const float BarsWidth = 4f, BarsHeight = 3f, BarsLength = 24f, BarsCell = 0.25f, BarLength = 1.2f;

    private static Material BarsMaterial(string name, Color color, float metallic, float smoothness)
    {
        string path = Root + "/Demo/Materials/" + name + ".mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(Shader.Find("LedGi/Surface")) { name = name };
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.SetColor("_BaseColor", color);
        mat.SetFloat("_Metallic", metallic);
        mat.SetFloat("_Smoothness", smoothness);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    public static string BuildBars()
    {
        if (EditorSceneManager.GetActiveScene().isDirty)
            return "active scene has unsaved changes; aborted";
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        var rootGo = new GameObject("LedGiBars");
        var comp = rootGo.AddComponent<LedGiBars>();
        comp.enabled = false;
        comp.compute = AssetDatabase.LoadAssetAtPath<ComputeShader>(Root + "/Shaders/LedGi.compute");

        float w = BarsWidth, h = BarsHeight, len = BarsLength;
        Material floor = BarsMaterial("Bars_Floor", new Color(0.12f, 0.12f, 0.13f), 0f, 0.7f);
        Material wall = BarsMaterial("Bars_Wall", new Color(0.55f, 0.55f, 0.55f), 0f, 0.25f);
        Material ceiling = BarsMaterial("Bars_Ceiling", new Color(0.35f, 0.35f, 0.35f), 0f, 0.2f);
        SetBox(rootGo, "Floor", new Vector3(0f, -0.05f, len * 0.5f), new Vector3(w + 0.2f, 0.1f, len + 0.2f), floor);
        SetBox(rootGo, "Ceiling", new Vector3(0f, h + 0.05f, len * 0.5f), new Vector3(w + 0.2f, 0.1f, len + 0.2f), ceiling);
        SetBox(rootGo, "Wall_L", new Vector3(-w * 0.5f - 0.05f, h * 0.5f, len * 0.5f), new Vector3(0.1f, h, len + 0.2f), wall);
        SetBox(rootGo, "Wall_R", new Vector3(w * 0.5f + 0.05f, h * 0.5f, len * 0.5f), new Vector3(0.1f, h, len + 0.2f), wall);
        SetBox(rootGo, "Wall_Far", new Vector3(0f, h * 0.5f, len + 0.05f), new Vector3(w, h, 0.1f), wall);
        SetBox(rootGo, "Wall_Near", new Vector3(0f, h * 0.5f, -0.05f), new Vector3(w, h, 0.1f), wall);

        // Bars: lying on the floor, leaning against a wall, standing, fixed to the walls and to the ceiling.
        const int count = 40;
        float r = comp.barRadius;
        var rng = new System.Random(7);
        float Rand(float a, float b) => a + (float)rng.NextDouble() * (b - a);
        int[] kinds = new int[count];
        for (int i = 0; i < count; i++)
            kinds[i] = i % 10 < 3 ? 0 : (i % 10 < 4 ? 1 : (i % 10 < 5 ? 2 : (i % 10 < 8 ? 3 : 4)));
        for (int i = count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (kinds[i], kinds[j]) = (kinds[j], kinds[i]);
        }
        for (int i = 0; i < count; i++)
        {
            float z = 1.2f + (len - 2.4f) * (i + Rand(0.1f, 0.9f)) / count;
            float side = rng.Next(2) == 0 ? -1f : 1f;
            Vector3 a, b;
            if (kinds[i] == 0)
            {
                // lying on the floor
                float yaw = Rand(0f, Mathf.PI);
                var dir = new Vector3(Mathf.Cos(yaw), 0f, Mathf.Sin(yaw)) * (BarLength * 0.5f);
                var c = new Vector3(Rand(-1.2f, 1.2f), r + 0.005f, z);
                a = c - dir;
                b = c + dir;
            }
            else if (kinds[i] == 1)
            {
                // leaning against a wall
                float lean = Rand(0.25f, 0.45f);
                float along = Rand(-0.25f, 0.25f);
                float rise = Mathf.Sqrt(BarLength * BarLength - lean * lean - along * along);
                a = new Vector3(side * (w * 0.5f - r - lean), r, z - along * 0.5f);
                b = new Vector3(side * (w * 0.5f - r), rise, z + along * 0.5f);
            }
            else if (kinds[i] == 2)
            {
                // standing upright
                float x = Rand(-1.4f, 1.4f);
                a = new Vector3(x, 0.02f, z);
                b = new Vector3(x, 0.02f + BarLength, z);
            }
            else if (kinds[i] == 3)
            {
                // on a wall, at any angle
                float angle = Rand(0f, Mathf.PI);
                var dir = new Vector3(0f, Mathf.Sin(angle), Mathf.Cos(angle)) * (BarLength * 0.5f);
                var c = new Vector3(side * (w * 0.5f - r - 0.01f), Rand(0.8f, 2.3f), z);
                a = c - dir;
                b = c + dir;
            }
            else
            {
                // on the ceiling
                float yaw = Rand(0f, Mathf.PI);
                var dir = new Vector3(Mathf.Cos(yaw), 0f, Mathf.Sin(yaw)) * (BarLength * 0.5f);
                var c = new Vector3(Rand(-1.2f, 1.2f), h - r - 0.01f, z);
                a = c - dir;
                b = c + dir;
            }
            comp.bars.Add(new LedGiBars.Bar { start = a, end = b });
        }

        // The volume is half a cell larger than the corridor, so the outermost voxel centers lie on the surfaces.
        comp.volumeMin = new Vector3(-w * 0.5f - BarsCell * 0.5f, -BarsCell * 0.5f, -BarsCell * 0.5f);
        comp.volumeResolution = new Vector3Int(Mathf.RoundToInt(w / BarsCell) + 1, Mathf.RoundToInt(h / BarsCell) + 1,
            Mathf.RoundToInt(len / BarsCell) + 1);
        comp.volumeSize = (Vector3)comp.volumeResolution * BarsCell;

        var barsGo = new GameObject("Bars");
        barsGo.transform.SetParent(rootGo.transform);
        var mesh = new Mesh { name = "LedGiBarsMesh" };
        FillBarsMesh(comp, mesh);
        AssetDatabase.CreateAsset(mesh, Root + "/Demo/Baked/LedGiBarsMesh.asset");
        barsGo.AddComponent<MeshFilter>().sharedMesh = mesh;
        string barMatPath = Root + "/Demo/Materials/Bars_Tube.mat";
        var barMat = AssetDatabase.LoadAssetAtPath<Material>(barMatPath);
        if (barMat == null)
        {
            barMat = new Material(Shader.Find("LedGi/Bar"));
            AssetDatabase.CreateAsset(barMat, barMatPath);
        }
        barsGo.AddComponent<MeshRenderer>().sharedMaterial = barMat;

        var camGo = new GameObject("Camera");
        camGo.tag = "MainCamera";
        var cam = camGo.AddComponent<Camera>();
        cam.transform.position = new Vector3(0.2f, 1.55f, 0.5f);
        cam.transform.LookAt(new Vector3(0f, 1.3f, 12f));
        cam.fieldOfView = 62f;
        cam.nearClipPlane = 0.05f;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.black;
        cam.allowHDR = true;

        string bakeInfo = BakeBars(comp);
        comp.enabled = true;
        EditorSceneManager.SaveScene(scene, Root + "/Demo/Scenes/LedGiBars.unity");
        AssetDatabase.SaveAssets();
        return "built bars scene\tbars=" + comp.bars.Count + "\tsegments=" + comp.SegmentCount + "\n" + bakeInfo;
    }

    /// <summary>
    /// Adds LED bars to the open arena scene (the one with an LedGiStage): drops from the truss, bars under the
    /// ceiling, strips along the side stands and along the runway. The bars get their own volume with the stage's bounds.
    /// </summary>
    public static string AddArenaBars()
    {
        var stage = Object.FindFirstObjectByType<LedGiStage>();
        if (stage == null)
            return "no LedGiStage in the open scene";
        LedGiBars comp = BeginStageBars(stage);
        comp.segmentsPerBar = 24;
        comp.barRadius = 0.04f;
        comp.intensity = 120f;
        comp.patternMode = 2;

        void Add(Vector3 a, Vector3 b) => comp.bars.Add(new LedGiBars.Bar { start = a, end = b });
        // drops hanging from the truss above the stage front, in a zigzag of lengths
        for (int i = 0; i < 13; i++)
        {
            float x = -16.5f + i * 2.75f;
            float length = 3f + 1.5f * (i % 3);
            Add(new Vector3(x, 15.9f, 33.6f), new Vector3(x, 15.9f - length, 33.6f));
        }
        // bars under the ceiling above the audience, alternately angled
        for (int row = 0; row < 5; row++)
        {
            float z = -26f + row * 12f;
            for (int col = 0; col < 4; col++)
            {
                float x = -18f + col * 12f;
                float yaw = ((row + col) % 2 == 0 ? 25f : -25f) * Mathf.Deg2Rad;
                var half = new Vector3(Mathf.Cos(yaw), 0f, Mathf.Sin(yaw)) * 4f;
                var c = new Vector3(x, 19f, z);
                Add(c - half, c + half);
            }
        }
        // strips along the front edge of the side stands
        for (int i = 0; i < 8; i++)
        {
            float z0 = -32.5f + i * 7.8f;
            Add(new Vector3(-21.8f, 1.75f, z0), new Vector3(-21.8f, 1.75f, z0 + 7f));
            Add(new Vector3(21.8f, 1.75f, z0), new Vector3(21.8f, 1.75f, z0 + 7f));
        }
        // strips along both sides of the runway
        for (int i = 0; i < 2; i++)
        {
            float z0 = 21.2f + i * 6f;
            Add(new Vector3(-2.15f, 1.62f, z0), new Vector3(-2.15f, 1.62f, z0 + 5.6f));
            Add(new Vector3(2.15f, 1.62f, z0), new Vector3(2.15f, 1.62f, z0 + 5.6f));
        }

        return "added arena bars\t" + FinishStageBars(comp);
    }

    /// <summary>
    /// Starts a set of LED bars that light the stage's merged volume: a "LedBars" child of the stage (an existing one is
    /// replaced) with the stage's bounds. Add the bars, then call FinishStageBars. The scene must have been saved once,
    /// because the baked assets are named after it.
    /// </summary>
    private static LedGiBars BeginStageBars(LedGiStage stage)
    {
        Transform existing = stage.transform.Find("LedBars");
        if (existing != null)
            Object.DestroyImmediate(existing.gameObject);

        var go = new GameObject("LedBars");
        go.transform.SetParent(stage.transform, false);
        var comp = go.AddComponent<LedGiBars>();
        comp.enabled = false;
        comp.compute = stage.compute;
        comp.addToStage = true;
        comp.surfaceInsetCells = 0f;
        comp.volumeMin = stage.volumeMin;
        comp.volumeSize = stage.volumeSize;
        comp.volumeResolution = stage.volumeResolution;
        return comp;
    }

    /// <summary>Builds the tube mesh of the bars started with BeginStageBars, bakes their weights and enables them.</summary>
    private static string FinishStageBars(LedGiBars comp)
    {
        GameObject go = comp.gameObject;
        string sceneName = go.scene.name;
        string meshPath = Root + "/Demo/Baked/" + sceneName + "BarsMesh.asset";
        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
        bool newMesh = mesh == null;
        if (newMesh)
            mesh = new Mesh();
        mesh.name = sceneName + "BarsMesh";
        FillBarsMesh(comp, mesh);
        if (newMesh)
            AssetDatabase.CreateAsset(mesh, meshPath);
        else
            EditorUtility.SetDirty(mesh);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(Root + "/Demo/Materials/Bars_Tube.mat");

        comp.weights = AssetDatabase.LoadAssetAtPath<Texture2D>(Root + "/Demo/Baked/" + sceneName + "BarsWeights.asset");
        string info = BakeBars(comp);
        comp.enabled = true;
        EditorSceneManager.MarkSceneDirty(go.scene);
        return "bars=" + comp.bars.Count + "\tsegments=" + comp.SegmentCount + "\n" + info;
    }

    /// <summary>Adds an LED screen on the far wall of the corridor (or moves the existing one there) and re-bakes.</summary>
    public static string AddBarsScreen(LedGiBars comp)
    {
        const float width = 3.2f, height = 1.8f;
        Vector3 max = comp.volumeMin + comp.volumeSize;
        float cellZ = comp.volumeSize.z / comp.volumeResolution.z;
        // just in front of the far wall (the wall is half a cell inside the volume)
        float z = max.z - cellZ * 0.5f - 0.005f;
        float cx = comp.volumeMin.x + comp.volumeSize.x * 0.5f;
        float cy = comp.volumeMin.y + comp.volumeSize.y * 0.5f;
        comp.screen = true;
        comp.screenOrigin = new Vector3(cx - width * 0.5f, cy - height * 0.5f, z);
        comp.screenAxisX = new Vector3(width, 0f, 0f);
        comp.screenAxisY = new Vector3(0f, height, 0f);
        comp.screenNormal = Vector3.back;

        Transform existing = comp.transform.Find("Screen");
        GameObject quad = existing != null ? existing.gameObject : GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.name = "Screen";
        quad.transform.SetParent(comp.transform);
        quad.transform.SetPositionAndRotation(comp.screenOrigin + comp.screenAxisX * 0.5f + comp.screenAxisY * 0.5f, Quaternion.identity);
        quad.transform.localScale = new Vector3(width, height, 1f);
        var collider = quad.GetComponent<Collider>();
        if (collider != null)
            Object.DestroyImmediate(collider);
        quad.GetComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(Root + "/Demo/Materials/Led.mat");
        return RebakeBars(comp);
    }

    /// <summary>Re-bakes the weights and rebuilds the tube mesh for the current bars and segment count.</summary>
    public static string RebakeBars(LedGiBars comp)
    {
        foreach (MeshFilter filter in comp.GetComponentsInChildren<MeshFilter>())
        {
            if (filter.sharedMesh != null && filter.sharedMesh.name.EndsWith("BarsMesh"))
            {
                FillBarsMesh(comp, filter.sharedMesh);
                EditorUtility.SetDirty(filter.sharedMesh);
            }
        }
        string info = BakeBars(comp);
        EditorUtility.SetDirty(comp);
        comp.Rebuild();
        return info;
    }

    // One prism per segment; uv.x carries the segment index.
    private static void FillBarsMesh(LedGiBars comp, Mesh mesh)
    {
        const int sides = 8;
        var vertices = new List<Vector3>();
        var uvs = new List<Vector2>();
        var indices = new List<int>();
        int segments = comp.segmentsPerBar;
        for (int b = 0; b < comp.bars.Count; b++)
        {
            Vector3 a = comp.bars[b].start;
            Vector3 d = comp.bars[b].end - a;
            Vector3 axis = d.normalized;
            Vector3 u = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 v = Vector3.Cross(axis, u);
            for (int s = 0; s < segments; s++)
            {
                int baseIndex = vertices.Count;
                var uv = new Vector2(b * segments + s, 0f);
                for (int end = 0; end < 2; end++)
                {
                    Vector3 c = a + d * ((s + end) / (float)segments);
                    for (int i = 0; i < sides; i++)
                    {
                        float ang = i * Mathf.PI * 2f / sides;
                        vertices.Add(c + (u * Mathf.Cos(ang) + v * Mathf.Sin(ang)) * comp.barRadius);
                        uvs.Add(uv);
                    }
                }
                for (int i = 0; i < sides; i++)
                {
                    int i0 = baseIndex + i, i1 = baseIndex + (i + 1) % sides;
                    indices.Add(i0); indices.Add(i0 + sides); indices.Add(i1);
                    indices.Add(i1); indices.Add(i0 + sides); indices.Add(i1 + sides);
                }
                // caps (drawn on every segment; only the two at the bar ends are visible)
                for (int i = 1; i < sides - 1; i++)
                {
                    indices.Add(baseIndex); indices.Add(baseIndex + i); indices.Add(baseIndex + i + 1);
                    indices.Add(baseIndex + sides); indices.Add(baseIndex + sides + i + 1); indices.Add(baseIndex + sides + i);
                }
            }
        }
        mesh.Clear();
        mesh.indexFormat = vertices.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        mesh.SetVertices(vertices);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(indices, 0);
        mesh.RecalculateBounds();
    }

    /// <summary>
    /// Weights for thin diffuse tubes: per sub-length dl the tube shows the area 2 r dl sin(theta) towards a receiver,
    /// where theta is the angle between the tube and the direction to the receiver. No occlusion.
    /// Each voxel averages 2x2x2 points (clamped to the inside of the corridor), because bars sit closer to the
    /// surfaces than one voxel.
    /// </summary>
    public static string BakeBars(LedGiBars comp)
    {
        var sw = Stopwatch.StartNew();
        int nx = comp.VoxelResolution.x, ny = comp.VoxelResolution.y, nz = comp.VoxelResolution.z;
        int voxels = nx * ny * nz;
        int segments = comp.segmentsPerBar;
        int barTiles = comp.SegmentCount;
        int tiles = comp.TileCount;
        int tileColumns = comp.TileColumns, barColumns = comp.BarColumns;
        if (barTiles == 0 || tiles > 16384)
            return "bake_bars\tnothing baked: " + tiles + " tiles (1 to 16384 supported)";
        comp.weightColumns = Mathf.Max(1, 16384 / tiles);
        int columns = comp.weightColumns;
        int rows = (voxels + columns - 1) / columns;
        Vector3 cell = new Vector3(comp.volumeSize.x / nx, comp.volumeSize.y / ny, comp.volumeSize.z / nz);
        Vector3 min = comp.volumeMin;
        // The room surfaces lie surfaceInsetCells inside the volume (half a cell in the corridor scene, see BuildBars).
        Vector3 insideMin = min + cell * comp.surfaceInsetCells + Vector3.one * 0.02f;
        Vector3 insideMax = min + comp.volumeSize - cell * comp.surfaceInsetCells - Vector3.one * 0.02f;
        const int sub = 4; // sub-samples along one segment
        float radius = comp.barRadius;
        // Added to a stage whose voxels are denser near the panels: the same voxel positions, so the volumes line up.
        LedGiVoxelGrid grid = comp.StageGrid();

        // kind 0: unused (padding of the tile layout), 1: bar segment, 2: screen tile (sampleAxis holds its normal)
        var kind = new byte[tiles];
        var samplePos = new Vector3[tiles * sub];
        var sampleAxis = new Vector3[tiles];
        var sampleArea = new float[tiles];
        for (int b = 0; b < comp.bars.Count; b++)
        {
            Vector3 a = comp.bars[b].start;
            Vector3 d = comp.bars[b].end - a;
            for (int s = 0; s < segments; s++)
            {
                int index = b * segments + s;
                int k = index / barColumns * tileColumns + index % barColumns;
                kind[k] = 1;
                sampleAxis[k] = d.normalized;
                sampleArea[k] = 2f * radius * d.magnitude / (segments * sub);
                for (int i = 0; i < sub; i++)
                    samplePos[k * sub + i] = a + d * ((s + (i + 0.5f) / sub) / segments);
            }
        }

        if (comp.screen)
        {
            int tx = comp.screenTilesX, ty = comp.screenTilesY;
            for (int j = 0; j < ty; j++)
            {
                for (int i = 0; i < tx; i++)
                {
                    int k = j * tileColumns + barColumns + i;
                    kind[k] = 2;
                    sampleAxis[k] = comp.screenNormal.normalized;
                    sampleArea[k] = comp.screenAxisX.magnitude / (tx * 2) * (comp.screenAxisY.magnitude / (ty * 2));
                    for (int n = 0; n < sub; n++)
                        samplePos[k * sub + n] = comp.screenOrigin + comp.screenAxisX * ((i + 0.25f + 0.5f * (n & 1)) / tx)
                                               + comp.screenAxisY * ((j + 0.25f + 0.5f * (n >> 1)) / ty);
                }
            }
        }

        var data = new Color[tiles * columns * rows];
        Parallel.For(0, voxels, voxel =>
        {
            int x = voxel % nx, y = voxel / nx % ny, z = voxel / (nx * ny);
            int px = (voxel % columns) * tiles, py = voxel / columns;
            for (int k = 0; k < tiles; k++)
            {
                if (kind[k] == 0)
                    continue;
                Vector3 f = Vector3.zero;
                float magnitude = 0f;
                for (int j = 0; j < 8; j++)
                {
                    float fx = 0.25f + 0.5f * (j & 1), fy = 0.25f + 0.5f * ((j >> 1) & 1), fz = 0.25f + 0.5f * ((j >> 2) & 1);
                    var p = grid != null
                        ? new Vector3(Mathf.Lerp(grid.edges[x].x, grid.edges[x + 1].x, fx),
                                      Mathf.Lerp(grid.edges[y].y, grid.edges[y + 1].y, fy),
                                      Mathf.Lerp(grid.edges[z].z, grid.edges[z + 1].z, fz))
                        : new Vector3(min.x + (x + fx) * cell.x, min.y + (y + fy) * cell.y, min.z + (z + fz) * cell.z);
                    p = Vector3.Max(insideMin, Vector3.Min(insideMax, p));
                    Vector3 fj = Vector3.zero;
                    for (int i = 0; i < sub; i++)
                    {
                        Vector3 d = samplePos[k * sub + i] - p;
                        float d2 = d.sqrMagnitude;
                        Vector3 dir = d / Mathf.Sqrt(d2);
                        // a tube shows its side (sin), a screen tile its face (cos, front side only)
                        float facing = kind[k] == 1 ? Vector3.Cross(sampleAxis[k], dir).magnitude
                                                    : Mathf.Max(-Vector3.Dot(sampleAxis[k], dir), 0f);
                        fj += dir * (sampleArea[k] * facing / (Mathf.PI * d2 + sampleArea[k]));
                    }
                    f += fj;
                    magnitude += fj.magnitude;
                }
                f /= 8f;
                data[py * (tiles * columns) + px + k] = new Color(f.x, f.y, f.z, magnitude / 8f);
            }
        });

        // Overwrite the existing asset in place so that references to it stay valid.
        string weightsPath = comp.weights != null && AssetDatabase.Contains(comp.weights)
            ? AssetDatabase.GetAssetPath(comp.weights) : Root + "/Demo/Baked/" + comp.gameObject.scene.name + "BarsWeights.asset";
        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(weightsPath);
        if (tex != null)
        {
            if (tex.width != tiles * columns || tex.height != rows || tex.format != TextureFormat.RGBAHalf)
                tex.Reinitialize(tiles * columns, rows, TextureFormat.RGBAHalf, false);
            tex.SetPixels(data);
            tex.Apply(false, false);
            EditorUtility.SetDirty(tex);
        }
        else
        {
            tex = new Texture2D(tiles * columns, rows, TextureFormat.RGBAHalf, false, true)
            {
                name = System.IO.Path.GetFileNameWithoutExtension(weightsPath), filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp,
            };
            tex.SetPixels(data);
            tex.Apply(false, false);
            AssetDatabase.CreateAsset(tex, weightsPath);
        }
        comp.weights = tex;
        comp.MarkGridBaked();
        sw.Stop();
        return "bake_bars\tvoxels=" + voxels + " (" + nx + "x" + ny + "x" + nz + ")\tsegments=" + barTiles + "\ttiles=" + tiles
             + "\ttexture=" + tex.width + "x" + tex.height
             + "\tseconds=" + sw.Elapsed.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture)
             + "\tweightsMB=" + ((long)tiles * voxels * 8 / 1048576.0).ToString("0.00", CultureInfo.InvariantCulture);
    }
}
