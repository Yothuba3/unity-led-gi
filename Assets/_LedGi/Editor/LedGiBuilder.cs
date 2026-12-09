using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Collections;
using Unity.Jobs;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Scene generation and weight baking for the LED panel GI sample.
/// </summary>
public static partial class LedGiBuilder
{
    private const string Root = "Assets/_LedGi";
    private const string ScenePath = Root + "/Demo/Scenes/LedGi.unity";

    /// <summary>Extra jobs registered by optional tooling (job name, output folder) => result text, or null if unknown.</summary>
    internal static Func<string, string, string> ExtraJobs;

    /// <summary>
    /// Runs a long job on the next editor update (so the caller returns immediately).
    /// When it finishes, writes the result followed by "# done" to outDir/job_NAME.txt.
    /// Jobs: build, build_set, build_arena, build_bars, build_show, open_small, open_set, open_arena, open_show.
    /// </summary>
    public static string Schedule(string job, string outDir)
    {
        EditorApplication.delayCall += () =>
        {
            string text;
            // Jobs may render the shadow mask and the fog themselves.
            LedGiStage.AutoCameraPasses = false;
            try
            {
                if (job == "build") text = Build();
                else if (job == "build_set") text = BuildSet();
                else if (job == "build_arena") text = BuildArena();
                else if (job == "build_bars") text = BuildBars();
                else if (job == "build_show") text = BuildShow();
                else if (job == "open_small") text = OpenScene("LedGi");
                else if (job == "open_set") text = OpenScene("LedGiSet");
                else if (job == "open_arena") text = OpenScene("LedGiArena");
                else if (job == "open_show") text = OpenScene("LedGiShow");
                else text = (ExtraJobs != null ? ExtraJobs(job, outDir) : null) ?? "unknown job";
            }
            catch (Exception e)
            {
                text = "# exception\n" + e;
            }
            finally
            {
                LedGiStage.AutoCameraPasses = true;
            }
            Directory.CreateDirectory(outDir);
            File.WriteAllText(Path.Combine(outDir, "job_" + job + ".txt"), text + "\n# done\n");
        };
        return "scheduled";
    }

    [MenuItem("Tools/LedGi/Build Scene And Bake")]
    private static void BuildMenu()
    {
        UnityEngine.Debug.Log(Build());
    }

    // ---------------------------------------------------------------------
    //  Scene generation
    // ---------------------------------------------------------------------
    public static string Build()
    {
        if (EditorSceneManager.GetActiveScene().isDirty)
            return "active scene has unsaved changes; aborted";

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        Directory.CreateDirectory(Root + "/Demo/Materials");

        // One panel, lit through LedGiStage (receiver mode 7: per-panel volume x screen-space shadow mask).
        var rootGo = new GameObject("LedGi");
        var vol = rootGo.AddComponent<LedGiStage>();
        vol.enabled = false;
        vol.compute = AssetDatabase.LoadAssetAtPath<ComputeShader>(Root + "/Shaders/LedGi.compute");
        vol.volumeMin = new Vector3(-6f, 0f, -4f);
        vol.volumeSize = new Vector3(12f, 6f, 8f);
        vol.volumeResolution = new Vector3Int(24, 12, 16);
        vol.weightColumns = 16;
        vol.patternMode = 4;
        vol.debugMode = 7;
        vol.lightSize = 4f;
        Vector3 ledOrigin = new Vector3(-4f, 0.5f, 4f), ledAxisX = new Vector3(8f, 0f, 0f), ledAxisY = new Vector3(0f, 4.5f, 0f);

        // LED panel (emits towards -Z)
        var led = GameObject.CreatePrimitive(PrimitiveType.Quad);
        led.name = "LED";
        led.transform.SetParent(rootGo.transform);
        led.transform.position = ledOrigin + ledAxisX * 0.5f + ledAxisY * 0.5f;
        led.transform.localScale = new Vector3(ledAxisX.magnitude, ledAxisY.magnitude, 1f);
        UnityEngine.Object.DestroyImmediate(led.GetComponent<Collider>());
        string ledMatPath = Root + "/Demo/Materials/Led.mat";
        var ledMat = AssetDatabase.LoadAssetAtPath<Material>(ledMatPath);
        if (ledMat == null)
        {
            ledMat = new Material(Shader.Find("LedGi/Led"));
            AssetDatabase.CreateAsset(ledMat, ledMatPath);
        }
        led.GetComponent<MeshRenderer>().sharedMaterial = ledMat;
        vol.panels.Add(new LedGiStage.Panel
        {
            origin = ledOrigin, axisX = ledAxisX, axisY = ledAxisY, normal = Vector3.back, renderer = led.GetComponent<MeshRenderer>(),
        });

        Material matteGray = MakeMaterial("MatteGray", new Color(0.5f, 0.5f, 0.5f), 0f, 0.2f);
        Material blackGloss = MakeMaterial("BlackGloss", new Color(0.03f, 0.03f, 0.03f), 0f, 0.75f);
        Material matteWhite = MakeMaterial("MatteWhite", new Color(0.85f, 0.85f, 0.85f), 0f, 0.2f);
        Material darkMatte = MakeMaterial("MatteDark", new Color(0.2f, 0.2f, 0.2f), 0f, 0.2f);
        Material whiteGloss = MakeMaterial("WhiteGloss", new Color(0.8f, 0.8f, 0.8f), 0f, 0.8f);
        Material metalRough = MakeMaterial("MetalRough", new Color(0.9f, 0.9f, 0.9f), 1f, 0.4f);
        Material metalSmooth = MakeMaterial("MetalSmooth", new Color(0.9f, 0.9f, 0.9f), 1f, 0.8f);
        Material gold = MakeMaterial("Gold", new Color(1f, 0.77f, 0.34f), 1f, 0.6f);

        // Floor: matte gray near the LED, glossy black in front
        MakePrimitive(rootGo, "Floor_Matte", PrimitiveType.Cube, new Vector3(0f, -0.05f, 1.25f), new Vector3(12f, 0.1f, 5.5f), matteGray);
        MakePrimitive(rootGo, "Floor_BlackGloss", PrimitiveType.Cube, new Vector3(0f, -0.05f, -2.75f), new Vector3(12f, 0.1f, 2.5f), blackGloss);

        // Occluder
        MakePrimitive(rootGo, "Occluder", PrimitiveType.Cube, new Vector3(-2.3f, 1.2f, 2.6f), new Vector3(1.6f, 2.4f, 0.6f), matteGray);

        // Spheres with different materials
        Material[] sphereMats = { matteWhite, darkMatte, blackGloss, whiteGloss, metalRough, metalSmooth, gold };
        for (int i = 0; i < sphereMats.Length; i++)
        {
            float x = -3.6f + i * 1.2f;
            MakePrimitive(rootGo, "Sphere_" + sphereMats[i].name, PrimitiveType.Sphere, new Vector3(x, 0.45f, 0.3f),
                Vector3.one * 0.9f, sphereMats[i]);
        }

        // Capsules standing in for characters
        MakePrimitive(rootGo, "Capsule_Near", PrimitiveType.Capsule, new Vector3(1.6f, 0.9f, 2.4f), new Vector3(0.6f, 0.9f, 0.6f), matteWhite);
        MakePrimitive(rootGo, "Capsule_Far", PrimitiveType.Capsule, new Vector3(2.8f, 0.9f, -1.6f), new Vector3(0.6f, 0.9f, 0.6f), matteWhite);

        var camGo = new GameObject("Camera");
        camGo.tag = "MainCamera";
        var cam = camGo.AddComponent<Camera>();
        cam.transform.position = new Vector3(0f, 3.6f, -8.6f);
        cam.transform.LookAt(new Vector3(0f, 1.3f, 1.0f));
        cam.fieldOfView = 44f;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.black;
        cam.allowHDR = true;

        vol.weights = AssetDatabase.LoadAssetAtPath<Texture2D>(Root + "/Demo/Baked/LedGiWeights.asset");
        string bakeInfo = Rebake(vol);

        vol.enabled = true;
        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        return "built " + ScenePath + "\n" + bakeInfo;
    }

    private static Material MakeMaterial(string name, Color color, float metallic, float smoothness)
    {
        var mat = new Material(Shader.Find("LedGi/Surface")) { name = name };
        mat.SetColor("_BaseColor", color);
        mat.SetFloat("_Metallic", metallic);
        mat.SetFloat("_Smoothness", smoothness);
        AssetDatabase.CreateAsset(mat, Root + "/Demo/Materials/" + name + ".mat");
        return mat;
    }

    private static void MakePrimitive(GameObject parent, string name, PrimitiveType type, Vector3 position,
                                      Vector3 scale, Material material)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        go.transform.SetParent(parent.transform);
        go.transform.position = position;
        go.transform.localScale = scale;
        go.GetComponent<MeshRenderer>().sharedMaterial = material;
    }

    // ---------------------------------------------------------------------
    //  Weight baking (vector form factor per voxel x tile, with occlusion)
    // ---------------------------------------------------------------------
    /// <summary>Input and output of a bake. Several panels are allowed (tile indices run across all panels side by side).</summary>
    private sealed class BakeJob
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
    /// Overwrites the assigned weights asset in place, or creates one next to the scene name when none is assigned.
    /// </summary>
    public static string Rebake(LedGiStage stage)
    {
        stage.GetPanelSamples(out Vector3[] samplePositions, out Vector3[] sampleAreas);
        var job = new BakeJob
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
        string info = Bake(job, RebakeSuffix(stage.gameObject));
        Undo.RecordObject(stage, "Re-bake LED GI Weights");
        stage.weights = job.weights;
        stage.MarkGridBaked();
        EditorUtility.SetDirty(stage);
        AssetDatabase.SaveAssets();
        stage.Rebuild();
        return info;
    }

    /// <summary>Re-bakes the weights and the geometric term for the volume's current layout.</summary>
    public static string Rebake(LedGiVolume volume)
    {
        var job = new BakeJob
        {
            volumeMin = volume.volumeMin, volumeSize = volume.volumeSize, volumeResolution = volume.volumeResolution,
            tilesX = volume.tilesX, tilesY = volume.tilesY, weightColumns = volume.weightColumns,
            ledOrigins = new[] { volume.ledOrigin }, ledAxesX = new[] { volume.ledAxisX },
            ledAxesY = new[] { volume.ledAxisY }, ledNormals = new[] { volume.ledNormal },
            existingWeights = volume.weights != null && AssetDatabase.Contains(volume.weights) ? volume.weights : null,
            existingGeometricF = volume.geometricF != null && AssetDatabase.Contains(volume.geometricF) ? volume.geometricF : null,
        };
        Physics.SyncTransforms();
        string info = Bake(job, RebakeSuffix(volume.gameObject));
        Undo.RecordObject(volume, "Re-bake LED GI Weights");
        volume.weights = job.weights;
        volume.geometricF = job.geometricF;
        EditorUtility.SetDirty(volume);
        AssetDatabase.SaveAssets();
        volume.Rebuild();
        return info;
    }

    private static string RebakeSuffix(GameObject go)
    {
        string name = go.scene.IsValid() && !string.IsNullOrEmpty(go.scene.name) ? go.scene.name : go.name;
        return "_" + name;
    }

    private static string Bake(LedGiVolume target, string suffix)
    {
        var job = new BakeJob
        {
            volumeMin = target.volumeMin,
            volumeSize = target.volumeSize,
            volumeResolution = target.volumeResolution,
            tilesX = target.tilesX,
            tilesY = target.tilesY,
            weightColumns = target.weightColumns,
            ledOrigins = new[] { target.ledOrigin },
            ledAxesX = new[] { target.ledAxisX },
            ledAxesY = new[] { target.ledAxisY },
            ledNormals = new[] { target.ledNormal },
        };
        string info = Bake(job, suffix);
        target.weights = job.weights;
        target.geometricF = job.geometricF;
        return info;
    }

    private static string Bake(BakeJob vol, string suffix)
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
            weightTex = new Texture2D(tiles * columns, weightRows, TextureFormat.RGBAHalf, false, true)
            {
                name = "LedGi" + suffix + "Weights",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            weightTex.SetPixels(weights);
            weightTex.Apply(false, false);
            AssetDatabase.CreateAsset(weightTex, Root + "/Demo/Baked/LedGi" + suffix + "Weights.asset");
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
                string geoPath = old != null ? AssetDatabase.GetAssetPath(old) : Root + "/Demo/Baked/LedGi" + suffix + "GeoF.asset";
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

    public static string OpenScene(string name)
    {
        if (EditorSceneManager.GetActiveScene().isDirty)
            return "active scene has unsaved changes; aborted";
        EditorSceneManager.OpenScene(Root + "/Demo/Scenes/" + name + ".unity", OpenSceneMode.Single);
        return "opened " + name;
    }
}
