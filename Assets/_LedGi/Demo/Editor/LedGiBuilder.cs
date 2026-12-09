using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Scene generation for the demo scenes. The weights themselves are baked by LedGiBaker, in the package.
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
        vol.compute = LedGiPackage.LoadCompute();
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
        string bakeInfo = LedGiBaker.Rebake(vol, Root + "/Demo/Baked/LedGiWeights.asset");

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
    //  Weight baking of the demo scenes (the assets go to Demo/Baked)
    // ---------------------------------------------------------------------
    private static string Bake(LedGiBaker.Job job, string suffix)
    {
        return LedGiBaker.Bake(job, Root + "/Demo/Baked/LedGi" + suffix + "Weights.asset", Root + "/Demo/Baked/LedGi" + suffix + "GeoF.asset");
    }

    /// <summary>Re-bakes the weights and the geometric term for the legacy volume's current layout.</summary>
    public static string Rebake(LedGiVolume volume)
    {
        var job = new LedGiBaker.Job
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
        var job = new LedGiBaker.Job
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

    public static string OpenScene(string name)
    {
        if (EditorSceneManager.GetActiveScene().isDirty)
            return "active scene has unsaved changes; aborted";
        EditorSceneManager.OpenScene(Root + "/Demo/Scenes/" + name + ".unity", OpenSceneMode.Single);
        return "opened " + name;
    }
}
