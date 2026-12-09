using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Unity.Collections;
using Unity.Jobs;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Weight baking for LedGiStage and LedGiBars. The inspectors call it from their Re-bake Weights buttons; scripts can
/// call it after building or changing a scene.
/// </summary>
public static class LedGiBaker
{
    /// <summary>
    /// Path for a new baked asset of a component: next to its scene and named after it (prefix + scene name + suffix).
    /// In Assets when the scene has not been saved yet. Never the path of an existing asset.
    /// </summary>
    public static string NewAssetPath(GameObject owner, string prefix, string suffix)
    {
        UnityEngine.SceneManagement.Scene scene = owner.scene;
        string scenePath = scene.IsValid() ? scene.path : null;
        string folder = string.IsNullOrEmpty(scenePath) || !scenePath.StartsWith("Assets/")
            ? "Assets" : Path.GetDirectoryName(scenePath).Replace('\\', '/');
        string name = scene.IsValid() && !string.IsNullOrEmpty(scene.name) ? scene.name : owner.name;
        return AssetDatabase.GenerateUniqueAssetPath(folder + "/" + prefix + name + suffix + ".asset");
    }

    // ---------------------------------------------------------------------
    //  Weight baking (vector form factor per voxel x tile, with occlusion)
    // ---------------------------------------------------------------------
    /// <summary>Input and output of a bake. Several panels are allowed (tile indices run across all panels side by side).</summary>
    public sealed class Job
    {
        public Vector3 volumeMin;
        public Vector3 volumeSize;
        public Vector3Int volumeResolution;
        public int tilesX;
        public int tilesY;
        public int weightColumns = 1;
        public bool occlusion = true; // false: do not bake occlusion (shadows are left to the runtime shadow maps)
        public Vector3[] ledOrigins;
        public Vector3[] ledAxesX;
        public Vector3[] ledAxesY;
        public Vector3[] ledNormals;
        // The points every panel gives light from (LedGiPanelSamples, world space), panel after panel. Null: the panels
        // are the rectangles above.
        public Vector3[] samplePositions;
        public Vector3[] sampleAreas;
        // Per panel: not flat, so it has no plane to mirror the weights at. Null: all flat.
        public bool[] ledCurved;
        public Texture2D weights;
        public Texture3D geometricF;
        public Texture2D existingWeights;     // re-bake: overwrite this asset in place (keeps its GUID and references)
        public Texture3D existingGeometricF;  // re-bake: overwrite this asset in place when the resolution matches
        public bool writeGeometricF = true;
        // Voxels behind a panel get that panel's weights mirrored from the front side, so the interpolation stays correct
        // right up to the panel. The receiver cuts the light behind the panel plane itself. Every voxel behind the panel is
        // mirrored, not only the nearest ones: a step inside the volume would show as blocks behind the panel in the
        // merged-volume mode, where the cut is a low-resolution ratio.
        public bool mirrorBehindPanels;
        // Where the voxels lie. Null: every voxel has the same size.
        public LedGiVoxelGrid grid;
    }

    /// <summary>
    /// Re-bakes the weights for the stage's current layout (after moving panels, or changing the resolution or the tile counts).
    /// Overwrites the assigned weights asset in place. When none is assigned, creates one at createPath, or next to the
    /// scene (LedGi_SCENEWeights.asset) when no path is given.
    /// </summary>
    public static string Rebake(LedGiStage stage, string createPath = null)
    {
        stage.GetPanelSamples(out Vector3[] samplePositions, out Vector3[] sampleAreas);
        var job = new Job
        {
            volumeMin = stage.volumeMin, volumeSize = stage.volumeSize, volumeResolution = stage.VoxelResolution,
            tilesX = stage.tilesX, tilesY = stage.tilesY, weightColumns = stage.weightColumns, occlusion = false,
            ledOrigins = stage.panels.ConvertAll(p => p.origin).ToArray(),
            ledAxesX = stage.panels.ConvertAll(p => p.axisX).ToArray(),
            ledAxesY = stage.panels.ConvertAll(p => p.axisY).ToArray(),
            ledNormals = stage.panels.ConvertAll(p => p.normal).ToArray(),
            samplePositions = samplePositions, sampleAreas = sampleAreas,
            ledCurved = stage.panels.ConvertAll(p => p.curved).ToArray(),
            existingWeights = stage.weights != null && AssetDatabase.Contains(stage.weights) ? stage.weights : null,
            writeGeometricF = false,
            mirrorBehindPanels = true,
            grid = stage.Grid,
        };
        Physics.SyncTransforms();
        if (job.existingWeights == null && string.IsNullOrEmpty(createPath))
            createPath = NewAssetPath(stage.gameObject, "LedGi_", "Weights");
        string info = Bake(job, createPath);
        Undo.RecordObject(stage, "Re-bake LED GI Weights");
        stage.weights = job.weights;
        stage.MarkGridBaked();
        EditorUtility.SetDirty(stage);
        AssetDatabase.SaveAssets();
        stage.Rebuild();
        return info;
    }

    /// <summary>
    /// Bakes the weights of a job. They are written into job.existingWeights when it is set, otherwise into a new asset
    /// at weightsPath. The geometric term (job.writeGeometricF) goes to geometricFPath, or next to the weights.
    /// </summary>
    public static string Bake(Job vol, string weightsPath, string geometricFPath = null)
    {
        Stopwatch sw = Stopwatch.StartNew();
        int nx = vol.volumeResolution.x, ny = vol.volumeResolution.y, nz = vol.volumeResolution.z;
        int panels = vol.ledOrigins.Length;
        int panelTx = vol.tilesX;
        int tx = panelTx * panels, ty = vol.tilesY;
        int tiles = tx * ty;
        int voxels = nx * ny * nz;
        const int sub = LedGiPanelSamples.Side;
        int raysPerTile = sub * sub;
        int raysPerVoxel = tiles * raysPerTile;

        Vector3 cell = new Vector3(vol.volumeSize.x / nx, vol.volumeSize.y / ny, vol.volumeSize.z / nz);

        // The points the light comes from: a few in every tile, each with the way it faces and the area it stands for.
        int perPanel = panelTx * ty * raysPerTile;
        Vector3[] sourcePositions = vol.samplePositions, sourceAreas = vol.sampleAreas;
        if (sourcePositions == null || sourceAreas == null || sourcePositions.Length != perPanel * panels || sourceAreas.Length != perPanel * panels)
        {
            sourcePositions = new Vector3[perPanel * panels];
            sourceAreas = new Vector3[perPanel * panels];
            for (int i = 0; i < panels; i++)
                LedGiPanelSamples.FromRectangle(vol.ledOrigins[i], vol.ledAxesX[i], vol.ledAxesY[i], vol.ledNormals[i], panelTx, ty, sourcePositions, sourceAreas, i * perPanel);
        }
        var samplePos = new Vector3[raysPerVoxel];
        var sampleNormal = new Vector3[tiles]; // of the panel's plane (mirror)
        var rayNormal = new Vector3[raysPerVoxel];
        var rayArea = new float[raysPerVoxel];
        var curved = new bool[tiles];
        for (int k = 0; k < tiles; k++)
        {
            int ti = k % tx, tj = k / tx;
            int panel = ti / panelTx;
            int localTi = ti % panelTx;
            sampleNormal[k] = vol.ledNormals[panel].normalized;
            curved[k] = vol.ledCurved != null && panel < vol.ledCurved.Length && vol.ledCurved[panel];
            for (int s = 0; s < raysPerTile; s++)
            {
                int source = panel * perPanel + (tj * panelTx + localTi) * raysPerTile + s;
                int r = k * raysPerTile + s;
                samplePos[r] = sourcePositions[source];
                rayArea[r] = sourceAreas[source].magnitude;
                rayNormal[r] = rayArea[r] > 0f ? sourceAreas[source] / rayArea[r] : sampleNormal[k];
            }
        }

        int columns = Mathf.Max(vol.weightColumns, 1);
        int weightRows = (voxels + columns - 1) / columns;
        var weights = new Color[tiles * columns * weightRows];
        var valid = new bool[voxels];
        long rayCount = 0;
        int sliceVoxels = nx * ny;
        var commands = new NativeArray<RaycastCommand>(sliceVoxels * raysPerVoxel, Allocator.TempJob);
        var hits = new NativeArray<RaycastHit>(sliceVoxels * raysPerVoxel, Allocator.TempJob);
        var centers = new Vector3[sliceVoxels];
        QueryParameters query = QueryParameters.Default;
        try
        {
            for (int z = 0; z < nz; z++)
            {
                for (int y = 0; y < ny; y++)
                {
                    for (int x = 0; x < nx; x++)
                    {
                        int local = x + y * nx;
                        Vector3 c = vol.grid != null ? vol.grid.Center(x, y, z)
                            : vol.volumeMin + new Vector3((x + 0.5f) * cell.x, (y + 0.5f) * cell.y, (z + 0.5f) * cell.z);
                        centers[local] = c;
                        valid[local + z * sliceVoxels] = !Physics.CheckSphere(c, 0.02f);
                        int baseIndex = local * raysPerVoxel;
                        for (int r = 0; r < raysPerVoxel; r++)
                        {
                            Vector3 d = samplePos[r] - c;
                            float dist = d.magnitude;
                            commands[baseIndex + r] = new RaycastCommand(c, d / dist, query, Mathf.Max(dist - 0.02f, 0.001f));
                        }
                    }
                }

                RaycastCommand.ScheduleBatch(commands, hits, 2048, 1).Complete();
                rayCount += commands.Length;

                for (int local = 0; local < sliceVoxels; local++)
                {
                    int voxel = local + z * sliceVoxels;
                    Vector3 c = centers[local];
                    int baseIndex = local * raysPerVoxel;
                    for (int k = 0; k < tiles; k++)
                    {
                        Vector3 f = Vector3.zero;
                        Vector3 from = c;
                        bool mirrored = false;
                        if (vol.mirrorBehindPanels && !curved[k]) // each point of a curved panel lights only what is in front of it
                        {
                            float side = Vector3.Dot(sampleNormal[k], c - vol.ledOrigins[(k % tx) / panelTx]);
                            if (side < 0f)
                            {
                                from = c - 2f * side * sampleNormal[k];
                                mirrored = true;
                            }
                        }
                        for (int s = 0; s < raysPerTile; s++)
                        {
                            int r = k * raysPerTile + s;
                            if (vol.occlusion && hits[baseIndex + r].collider != null)
                                continue;
                            Vector3 d = samplePos[r] - from;
                            float d2 = d.sqrMagnitude;
                            Vector3 w = d / Mathf.Sqrt(d2);
                            float cosL = Vector3.Dot(rayNormal[r], -w);
                            float subArea = rayArea[r];
                            if (cosL <= 0f || subArea <= 0f) // faces away, or the mesh does not cover this part of the tile
                                continue;
                            f += w * (subArea * cosL / (Mathf.PI * d2 + subArea));
                        }
                        // Mirror the direction back: the component along the panel normal passes through zero at the plane.
                        if (mirrored)
                            f -= 2f * Vector3.Dot(f, sampleNormal[k]) * sampleNormal[k];
                        weights[voxel * tiles + k] = new Color(f.x, f.y, f.z, f.magnitude);
                    }
                }
            }
        }
        finally
        {
            commands.Dispose();
            hits.Dispose();
        }

        // voxels inside an object are filled from their outside neighbors
        int filled = 0;
        for (int pass = 0; pass < 8; pass++)
        {
            var newlyValid = new List<int>();
            for (int z = 0; z < nz; z++)
            {
                for (int y = 0; y < ny; y++)
                {
                    for (int x = 0; x < nx; x++)
                    {
                        int voxel = x + y * nx + z * sliceVoxels;
                        if (valid[voxel])
                            continue;
                        int count = 0;
                        var neighbors = new int[6];
                        if (x > 0 && valid[voxel - 1]) neighbors[count++] = voxel - 1;
                        if (x < nx - 1 && valid[voxel + 1]) neighbors[count++] = voxel + 1;
                        if (y > 0 && valid[voxel - nx]) neighbors[count++] = voxel - nx;
                        if (y < ny - 1 && valid[voxel + nx]) neighbors[count++] = voxel + nx;
                        if (z > 0 && valid[voxel - sliceVoxels]) neighbors[count++] = voxel - sliceVoxels;
                        if (z < nz - 1 && valid[voxel + sliceVoxels]) neighbors[count++] = voxel + sliceVoxels;
                        if (count == 0)
                            continue;
                        for (int k = 0; k < tiles; k++)
                        {
                            Color sum = new Color(0f, 0f, 0f, 0f);
                            for (int n = 0; n < count; n++)
                                sum += weights[neighbors[n] * tiles + k];
                            weights[voxel * tiles + k] = sum / count;
                        }
                        newlyValid.Add(voxel);
                    }
                }
            }
            if (newlyValid.Count == 0)
                break;
            foreach (int v in newlyValid)
                valid[v] = true;
            filled += newlyValid.Count;
        }

        Texture2D weightTex = vol.existingWeights;
        if (weightTex != null)
        {
            if (weightTex.width != tiles * columns || weightTex.height != weightRows || weightTex.format != TextureFormat.RGBAHalf)
                weightTex.Reinitialize(tiles * columns, weightRows, TextureFormat.RGBAHalf, false);
            weightTex.SetPixels(weights);
            weightTex.Apply(false, false);
        }
        else
        {
            if (string.IsNullOrEmpty(weightsPath))
                weightsPath = AssetDatabase.GenerateUniqueAssetPath("Assets/LedGiWeights.asset");
            weightTex = new Texture2D(tiles * columns, weightRows, TextureFormat.RGBAHalf, false, true)
            {
                name = Path.GetFileNameWithoutExtension(weightsPath),
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            weightTex.SetPixels(weights);
            weightTex.Apply(false, false);
            AssetDatabase.CreateAsset(weightTex, weightsPath);
        }

        Texture3D geoTex = null;
        if (vol.writeGeometricF)
        {
            var geo = new Color[voxels];
            for (int voxel = 0; voxel < voxels; voxel++)
            {
                Color sum = new Color(0f, 0f, 0f, 0f);
                for (int k = 0; k < tiles; k++)
                    sum += weights[voxel * tiles + k];
                geo[voxel] = sum;
            }
            Texture3D old = vol.existingGeometricF;
            if (old != null && old.width == nx && old.height == ny && old.depth == nz && old.format == TextureFormat.RGBAHalf)
            {
                geoTex = old;
                geoTex.SetPixels(geo);
                geoTex.Apply(false, false);
                EditorUtility.SetDirty(geoTex);
            }
            else
            {
                geoTex = new Texture3D(nx, ny, nz, TextureFormat.RGBAHalf, false)
                {
                    name = "LedGiGeoF",
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                };
                geoTex.SetPixels(geo);
                geoTex.Apply(false, false);
                // A changed resolution cannot be written into the old asset, so replace the file at the same path.
                string geoPath = old != null ? AssetDatabase.GetAssetPath(old)
                    : !string.IsNullOrEmpty(geometricFPath) ? geometricFPath
                    : Path.ChangeExtension(AssetDatabase.GetAssetPath(weightTex), null) + "_GeoF.asset";
                AssetDatabase.CreateAsset(geoTex, geoPath);
            }
        }

        vol.weights = weightTex;
        vol.geometricF = geoTex;
        EditorUtility.SetDirty(weightTex);
        sw.Stop();

        long weightBytes = (long)tiles * voxels * 8;
        long volumeBytes = (long)voxels * 8 * 3;
        return "bake\tvoxels=" + voxels + " (" + nx + "x" + ny + "x" + nz + ")\ttiles=" + tiles + " (" + tx + "x" + ty + ")"
             + "\trays=" + rayCount + "\tinsideFilled=" + filled
             + "\tseconds=" + sw.Elapsed.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture)
             + "\tweightsMB=" + (weightBytes / 1048576.0).ToString("0.00", CultureInfo.InvariantCulture)
             + "\tvolumeMB=" + (volumeBytes / 1048576.0).ToString("0.00", CultureInfo.InvariantCulture);
    }

    // ---------------------------------------------------------------------
    //  LED bars
    // ---------------------------------------------------------------------
    /// <summary>
    /// Re-bakes the weights and rebuilds the tube mesh for the current bars and segment count. The tube mesh is every
    /// mesh under the component whose name ends with "BarsMesh" (see FillBarsMesh).
    /// </summary>
    public static string RebakeBars(LedGiBars comp, string createPath = null)
    {
        foreach (MeshFilter filter in comp.GetComponentsInChildren<MeshFilter>())
        {
            if (filter.sharedMesh != null && filter.sharedMesh.name.EndsWith("BarsMesh"))
            {
                FillBarsMesh(comp, filter.sharedMesh);
                EditorUtility.SetDirty(filter.sharedMesh);
            }
        }
        string info = BakeBars(comp, createPath);
        EditorUtility.SetDirty(comp);
        comp.Rebuild();
        return info;
    }

    /// <summary>
    /// Fills a mesh with the tubes of the bars, to be drawn with the LedGi/Bar shader: one prism per segment, and uv.x
    /// carries the segment index.
    /// </summary>
    public static void FillBarsMesh(LedGiBars comp, Mesh mesh)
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
    /// Overwrites the assigned weights asset in place. When none is assigned, writes to createPath (an asset already
    /// there is reused), or to a new asset next to the scene (SCENEBarsWeights.asset) when no path is given.
    /// </summary>
    public static string BakeBars(LedGiBars comp, string createPath = null)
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
        // The room surfaces lie surfaceInsetCells inside the volume (half a cell in the corridor demo scene).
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
        string weightsPath = comp.weights != null && AssetDatabase.Contains(comp.weights) ? AssetDatabase.GetAssetPath(comp.weights)
            : !string.IsNullOrEmpty(createPath) ? createPath : NewAssetPath(comp.gameObject, "", "BarsWeights");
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
                name = Path.GetFileNameWithoutExtension(weightsPath), filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp,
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
