using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Suiro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Builds the Suiro gallery lit by LED Panel GI: takes the scene of Tools > Suiro > Create Walkthrough (made here when
/// there is none), gives the building the Suiro/LED GI Lit shader, and adds one LedGiArea per room whose only panel is a
/// LedGiPanelGroup with all the LED surfaces of the room. The building is marked static and its shadows are baked into
/// the light, so the walls keep it in and it leaves through the openings only. The result is written to
/// Assets/_LedGi/Suiro/Generated (not in the repository: the weights are large).
/// </summary>
public static class SuiroLedGiBuilder
{
    private const string SourceRoot = "Assets/Suiro/Generated";
    private const string Output = "Assets/_LedGi/Suiro/Generated";
    private const string ScenePath = Output + "/SuiroLedGi.unity";
    private const string PlayerFolder = "Builds/Suiro";
    private static readonly string[] Receivers = { "Marble", "Oak", "Concrete", "Steel", "Joint", "Brass", "Alloy", "Slate", "Chalk" };

    /// <summary>Settings of one room. The volume is the box around the room, made longer where a passage leaves it.</summary>
    private sealed class Room
    {
        public string prefix;              // of the group in the Suiro scene
        public float voxel;                // m
        public int tilesX, tilesY;         // 240 / tilesX must be a whole number n, and tilesY * n at most 135 (LedGi.compute)
        public Vector3 reachMin, reachMax; // into the passages (m)
    }

    private const float Reach = 5f;

    private static readonly Room[] Rooms =
    {
        new Room { prefix = "01", voxel = 0.5f, tilesX = 24, tilesY = 8, reachMin = new Vector3(0, 0, Reach), reachMax = new Vector3(0, 0, Reach) },
        new Room { prefix = "02", voxel = 0.75f, tilesX = 20, tilesY = 8, reachMin = new Vector3(0, 0, Reach), reachMax = new Vector3(Reach, 0, 0) },
        new Room { prefix = "03", voxel = 0.7f, tilesX = 24, tilesY = 8, reachMin = new Vector3(Reach, 0, Reach) },
        new Room { prefix = "04", voxel = 0.6f, tilesX = 24, tilesY = 6, reachMin = new Vector3(Reach, 0, Reach), reachMax = new Vector3(0, 0, Reach) },
        new Room { prefix = "05", voxel = 0.6f, tilesX = 16, tilesY = 9, reachMin = new Vector3(0, 0, Reach), reachMax = new Vector3(0, 0, Reach) },
        new Room { prefix = "06", voxel = 0.7f, tilesX = 20, tilesY = 8, reachMin = new Vector3(Reach, 0, 0), reachMax = new Vector3(0, 0, Reach) },
        new Room { prefix = "07", voxel = 0.6f, tilesX = 16, tilesY = 7, reachMax = new Vector3(Reach, 0, Reach) },
        new Room { prefix = "08", voxel = 0.8f, tilesX = 24, tilesY = 9, reachMin = new Vector3(0, 0, Reach), reachMax = new Vector3(0, 0, Reach) },
    };

    [MenuItem("Tools/LedGi/Build Suiro Gallery (LED GI)")]
    private static void BuildMenu()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;
        try { Debug.Log(Build()); }
        finally { EditorUtility.ClearProgressBar(); }
    }

    /// <summary>For -batchmode -executeMethod.</summary>
    public static void BuildBatch() => Debug.Log(Build());

    public static string Build()
    {
        var log = new StringBuilder("Suiro LED GI\n");
        string source = SourceScene();
        Directory.CreateDirectory(Output + "/Materials");
        Directory.CreateDirectory(Output + "/Weights");
        AssetDatabase.Refresh();
        var scene = EditorSceneManager.OpenScene(source, OpenSceneMode.Single);
        if (!EditorSceneManager.SaveScene(scene, ScenePath))
            throw new IOException("Could not save " + ScenePath);

        ReplaceMaterials();

        var root = new GameObject("LED GI");
        var gallery = root.AddComponent<SuiroLedGi>();
        MarkStatic();
        try
        {
            for (int i = 0; i < Rooms.Length; i++)
            {
                EditorUtility.DisplayProgressBar("Suiro LED GI", "Baking room " + Rooms[i].prefix, (float)i / Rooms.Length);
                log.AppendLine(AddRoom(gallery, Rooms[i]));
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
        root.AddComponent<SuiroShow>();
        AddTracedShadows(gallery);
        gallery.UpdateNow();
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        return log.ToString();
    }

    [MenuItem("Tools/LedGi/Add Traced Shadows to Suiro")]
    private static void AddTracedShadowsMenu()
    {
        var gallery = UnityEngine.Object.FindFirstObjectByType<SuiroLedGi>();
        if (gallery == null)
        {
            Debug.LogError("Open " + ScenePath + " first (Tools > LedGi > Build Suiro Gallery (LED GI) makes it).");
            return;
        }
        AddTracedShadows(gallery);
        EditorSceneManager.MarkSceneDirty(gallery.gameObject.scene);
    }

    /// <summary>For -batchmode -executeMethod: adds the shadows and the walking people to the scene that was built before.</summary>
    public static void AddTracedShadowsBatch()
    {
        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        AddTracedShadowsMenu();
        EditorSceneManager.SaveOpenScenes();
        AssetDatabase.SaveAssets();
    }

    // Shadows of moving objects (LedGiTracedShadows), and people who cast them.
    private static void AddTracedShadows(SuiroLedGi gallery)
    {
        const string folder = LedGiPackage.Root + "/Shaders/";
        GameObjectUtility.RemoveMonoBehavioursWithMissingScript(gallery.gameObject); // a scene made with scripts that are gone
        string path = Output + "/Materials/Walker.mat";
        if (!gallery.TryGetComponent(out LedGiTracedShadows shadows))
            shadows = gallery.gameObject.AddComponent<LedGiTracedShadows>();
        if (!gallery.TryGetComponent(out SuiroShadowControls _))
            gallery.gameObject.AddComponent<SuiroShadowControls>();
        shadows.compute = AssetDatabase.LoadAssetAtPath<ComputeShader>(folder + "LedGiTracedShadows.compute");
        shadows.hardware = AssetDatabase.LoadAssetAtPath<ComputeShader>(folder + "LedGiTracedShadowsHardware.compute");
        shadows.voxelize = AssetDatabase.LoadAssetAtPath<Shader>(folder + "LedGiTracedVoxelize.shader");
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(Shader.Find("Suiro/LED GI Lit"));
            AssetDatabase.CreateAsset(material, path);
        }
        material.SetColor("_BaseColor", new Color(0.55f, 0.52f, 0.5f));
        EditorUtility.SetDirty(material);
        if (!gallery.TryGetComponent(out SuiroWalkers walkers))
            walkers = gallery.gameObject.AddComponent<SuiroWalkers>();
        walkers.material = material;
        walkers.perRoom = 10;
        if (!gallery.TryGetComponent(out SuiroStats stats))
            stats = gallery.gameObject.AddComponent<SuiroStats>();
        stats.shaders = new[] { Shader.Find("Hidden/LedGi/Fog"), Shader.Find("Hidden/LedGi/Depth") };
        EditorUtility.SetDirty(gallery.gameObject);
    }

    /// <summary>Makes Builds/Suiro/SuiroLedGi.exe from the scene that was built before. Also for -batchmode -executeMethod.</summary>
    [MenuItem("Tools/LedGi/Build Suiro Player")]
    public static void BuildPlayer()
    {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;
        AddTracedShadowsBatch();
        bool timing = PlayerSettings.enableFrameTimingStats;
        PlayerSettings.enableFrameTimingStats = true; // the GPU time in SuiroStats
        try
        {
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath }, locationPathName = PlayerFolder + "/SuiroLedGi.exe", target = BuildTarget.StandaloneWindows64,
            });
            Debug.Log("Suiro player: " + report.summary.result + ", " + report.summary.totalErrors + " errors, " + report.summary.totalSize / 1000000 + " MB, " + report.summary.outputPath);
            if (Application.isBatchMode && report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
                EditorApplication.Exit(1);
        }
        finally
        {
            PlayerSettings.enableFrameTimingStats = timing;
            AssetDatabase.SaveAssets();
        }
    }

    // The newest scene made by the Suiro builder.
    private static string SourceScene()
    {
        string Newest() => !Directory.Exists(SourceRoot) ? null
            : Directory.GetFiles(SourceRoot, "Suiro.unity", SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()?.Replace('\\', '/');
        string path = Newest();
        if (path != null)
            return path;
        EditorApplication.ExecuteMenuItem("Tools/Suiro/Create Walkthrough");
        return Newest() ?? throw new InvalidOperationException("Tools > Suiro > Create Walkthrough made no scene. See the Console.");
    }

    private static void ReplaceMaterials()
    {
        Shader shader = Shader.Find("Suiro/LED GI Lit");
        var made = new Dictionary<Material, Material>();
        foreach (MeshRenderer renderer in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
        {
            Material from = renderer.sharedMaterial;
            if (from == null || Array.IndexOf(Receivers, from.name) < 0)
                continue;
            if (!made.TryGetValue(from, out Material to))
            {
                string path = Output + "/Materials/" + from.name + ".mat";
                to = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (to == null)
                {
                    to = new Material(shader);
                    AssetDatabase.CreateAsset(to, path);
                }
                to.shader = shader;
                to.SetTexture("_BaseMap", from.GetTexture("_BaseMap"));
                to.SetTexture("_BumpMap", from.GetTexture("_BumpMap"));
                to.SetColor("_BaseColor", from.GetColor("_BaseColor"));
                to.SetFloat("_Metallic", from.GetFloat("_Metallic"));
                to.SetFloat("_Smoothness", from.GetFloat("_Smoothness"));
                EditorUtility.SetDirty(to);
                made.Add(from, to);
            }
            renderer.sharedMaterial = to;
        }
    }

    // Everything opaque blocks the light. The veils cast no shadows and let it through.
    private static void MarkStatic()
    {
        foreach (MeshRenderer r in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            GameObjectUtility.SetStaticEditorFlags(r.gameObject, GameObjectUtility.GetStaticEditorFlags(r.gameObject) | StaticEditorFlags.ContributeGI);
    }

    private static string AddRoom(SuiroLedGi gallery, Room room)
    {
        GameObject building = gallery.gameObject.scene.GetRootGameObjects().First(g => g.name.StartsWith(room.prefix + " "));
        Bounds bounds = default;
        foreach (MeshRenderer r in building.GetComponentsInChildren<MeshRenderer>())
        {
            if (bounds.size == Vector3.zero) bounds = r.bounds;
            else bounds.Encapsulate(r.bounds);
        }
        // The floor is at y = 0: with the volume starting there, no voxel below it takes part.
        Vector3 min = Vector3.Max(bounds.min, new Vector3(-1e9f, 0f, -1e9f)) - room.reachMin, max = bounds.max + room.reachMax;

        var holder = new GameObject("LED Area " + building.name);
        holder.transform.SetParent(gallery.transform, false);
        holder.SetActive(false); // nothing updates until all is in place
        var area = holder.AddComponent<LedGiArea>();
        area.compute = LedGiPackage.LoadCompute();
        area.panelsFollowRenderers = false;
        area.volumeMin = min;
        area.volumeSize = max - min;
        area.volumeResolution = Vector3Int.CeilToInt(area.volumeSize / room.voxel);
        area.tilesX = room.tilesX;
        area.tilesY = room.tilesY;
        area.normalBias = room.voxel * 0.5f;
        area.fadeMin = room.reachMin * 0.5f; // the volumes of two rooms overlap in the passage between them
        area.fadeMax = room.reachMax * 0.5f;
        area.alwaysEndAtVolume = true;       // also while it is the only one switched on
        area.debugMode = 8;                  // one merged volume
        area.renderShadowMaps = false;       // the shadows are in the weights
        area.autoShadowMask = false;
        area.intensity = gallery.brightness;
        area.animate = false;

        var group = holder.AddComponent<LedGiPanelGroup>();
        group.area = area;
        group.moves = false;
        group.leds.Clear();
        // The veils are seen, and give light, on both sides.
        foreach (SuiroDisplay display in building.GetComponentsInChildren<SuiroDisplay>())
            group.leds.Add(new LedGiPanelGroup.Led { renderer = display.Renderer, twoSided = display.media == "Medusa" });
        if (!group.Apply())
            throw new InvalidOperationException(building.name + ": " + group.Problem);

        string path = Output + "/Weights/Suiro" + room.prefix + "Weights.asset";
        area.weights = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        string info = LedGiBaker.Rebake(area, path);
        holder.SetActive(true);
        gallery.areas.Add(area);
        return building.name + "\t" + group.leds.Count + " LEDs\t" + info;
    }
}
