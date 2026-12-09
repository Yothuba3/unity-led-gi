using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Builds the sample that ships inside the package (Samples~/BasicStage, imported from the Package Manager window).
/// Unity does not import a folder whose name ends in "~", so the sample lives in the demo project
/// (Assets/_LedGi/Demo/Sample/BasicStage), where its scene can be opened and edited, and is copied into the package.
/// Build makes the materials and the scene again and copies; Copy Sample To Package only copies (after editing by hand).
/// The image and the shader graph are not made here: they are files of the sample folder.
/// </summary>
public static class LedGiSampleBuilder
{
    private const string PackageFolder = "Packages/com.yothuba3.led-gi/Samples~/BasicStage";
    private const string Work = "Assets/_LedGi/Demo/Sample/BasicStage";
    private const string ImagePath = Work + "/LedGiSampleImage.png";
    private const string GraphPath = Work + "/LedGiSampleLit.shadergraph";
    private const string ScenePath = Work + "/LedGiBasicStage.unity";

    [MenuItem("Tools/LedGi/Build Package Sample (Basic Stage)")]
    public static void Build()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        // --- 1. the folder in the demo project (taken from the package if it is not there yet)
        if (!Directory.Exists(Work))
        {
            Directory.CreateDirectory(Work);
            CopyFolder(PackageFolder, Work);
        }
        AssetDatabase.Refresh();

        var importer = (TextureImporter)AssetImporter.GetAtPath(ImagePath);
        importer.sRGBTexture = true;
        importer.mipmapEnabled = true;
        importer.npotScale = TextureImporterNPOTScale.None; // keep 16:9
        importer.wrapMode = TextureWrapMode.Repeat;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();
        var image = AssetDatabase.LoadAssetAtPath<Texture2D>(ImagePath);
        var graph = AssetDatabase.LoadAssetAtPath<Shader>(GraphPath);

        // --- 2. materials
        Shader surface = Shader.Find("LedGi/Surface");
        Material led = Mat("Led", Shader.Find("LedGi/Led"));
        led.SetTexture("_BaseMap", null);
        led.SetTextureScale("_BaseMap", Vector2.one);
        led.SetTextureOffset("_BaseMap", Vector2.zero);
        EditorUtility.SetDirty(led);
        Material tiledLed = Mat("LedMaterialImage", Shader.Find("LedGi/Led"));
        tiledLed.SetTexture("_BaseMap", image);
        tiledLed.SetTextureScale("_BaseMap", new Vector2(2f, 1f));
        tiledLed.SetTextureOffset("_BaseMap", Vector2.zero);
        EditorUtility.SetDirty(tiledLed);
        Material floorMat = Surface("Floor", surface, new Color(0.6f, 0.6f, 0.62f), 0f, 0.75f);
        Material matte = Surface("Matte", surface, new Color(0.9f, 0.9f, 0.9f), 0f, 0.2f);
        Material glossy = Surface("Glossy", surface, new Color(0.9f, 0.9f, 0.9f), 0f, 0.85f);
        Material metal = Surface("Metal", surface, new Color(0.9f, 0.9f, 0.92f), 1f, 0.8f);
        Material graphLit = Surface("ShaderGraphLit", graph, new Color(0.9f, 0.9f, 0.9f), 0f, 0.6f);
        AssetDatabase.SaveAssets();

        // --- 3. scene
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        // No light but the LED panels: the Shader Graph material is a URP Lit one, which would add the sky otherwise.
        RenderSettings.skybox = null;
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = Color.black;
        RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
        RenderSettings.reflectionIntensity = 0f;
        RenderSettings.fog = false;

        var cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
        Camera cam = cameraObject.AddComponent<Camera>();
        cam.transform.position = new Vector3(5.2f, 3f, -4.2f);
        cam.transform.LookAt(new Vector3(-0.6f, 0.8f, 1.4f));
        cam.fieldOfView = 40f;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.black;
        cam.allowHDR = true;
        cameraObject.AddComponent<AudioListener>();

        Primitive("Floor", PrimitiveType.Cube, new Vector3(0f, -0.05f, 0f), Vector3.zero, new Vector3(12f, 0.1f, 8f), floorMat);
        Primitive("Sphere", PrimitiveType.Sphere, new Vector3(-2.3f, 0.5f, 0.2f), Vector3.zero, Vector3.one, matte);
        Primitive("Capsule", PrimitiveType.Capsule, new Vector3(-0.9f, 1f, 1.3f), Vector3.zero, Vector3.one, glossy);
        Primitive("Box", PrimitiveType.Cube, new Vector3(0.5f, 0.6f, 0f), new Vector3(0f, 28f, 0f), new Vector3(0.9f, 1.2f, 0.9f), matte);
        Primitive("Metal Sphere", PrimitiveType.Sphere, new Vector3(1.9f, 0.5f, -0.5f), Vector3.zero, Vector3.one, metal);
        Primitive("Pillar", PrimitiveType.Cube, new Vector3(2.6f, 1.4f, 1.9f), Vector3.zero, new Vector3(0.25f, 2.8f, 0.25f), matte);
        Primitive("Sphere (Shader Graph)", PrimitiveType.Sphere, new Vector3(3.4f, 0.5f, 0.3f), Vector3.zero, Vector3.one, graphLit);
        Primitive("Capsule (Shader Graph)", PrimitiveType.Capsule, new Vector3(-3.6f, 1f, -0.8f), Vector3.zero, Vector3.one, graphLit);

        // The panels: a stage image, the test pattern, and a tiled image from a material.
        GameObject wall = Primitive("LED Wall (image)", PrimitiveType.Quad, new Vector3(0f, 1.9f, 3.2f), Vector3.zero, new Vector3(6f, 3.375f, 1f), led);
        GameObject side = Primitive("LED Side Panel (test pattern)", PrimitiveType.Quad, new Vector3(-4.7f, 1.3f, 1.2f), new Vector3(0f, -62f, 0f), new Vector3(2f, 2f, 1f), led);

        GameObject tiled = Primitive("LED Small Panel (material image, tiling 2 x 1)", PrimitiveType.Quad,
            new Vector3(0.6f, 0.4f, -2f), new Vector3(60f, 0f, 0f), new Vector3(1.4f, 0.7875f, 1f), tiledLed);

        var stageObject = new GameObject("LED Stage");
        LedGiStage stage = ObjectFactory.AddComponent<LedGiStage>(stageObject); // a new stage: compute shader, volume, Panels Follow Renderers
        stage.panels.Add(new LedGiStage.Panel { renderer = wall.GetComponent<MeshRenderer>(), image = image });
        stage.panels.Add(new LedGiStage.Panel { renderer = side.GetComponent<MeshRenderer>(), shadowResolution = 1024 });
        stage.panels.Add(new LedGiStage.Panel { renderer = tiled.GetComponent<MeshRenderer>(), shadowResolution = 1024 });
        stage.patternMode = 5;
        stage.patternTime = 5.2f;
        stage.intensity = 6f;
        stage.fog = true;
        stage.fogDensity = 0.008f;
        stage.FitPanelsToMeshes();
        stage.Rebuild();
        stage.UpdateNow();
        EditorUtility.SetDirty(stage);

        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();

        CopyToPackage();
    }

    [MenuItem("Tools/LedGi/Copy Sample To Package")]
    public static void CopyToPackage()
    {
        AssetDatabase.SaveAssets();
        if (Directory.Exists(PackageFolder))
            Directory.Delete(PackageFolder, true);
        CopyFolder(Work, PackageFolder);
        Debug.Log("LedGi sample copied: " + Work + " -> " + PackageFolder);
    }

    private static Material Mat(string name, Shader shader)
    {
        string path = Work + "/" + name + ".mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, path);
        }
        else
        {
            material.shader = shader;
        }
        return material;
    }

    private static Material Surface(string name, Shader shader, Color color, float metallic, float smoothness)
    {
        Material material = Mat(name, shader);
        material.SetColor("_BaseColor", color);
        material.SetFloat("_Metallic", metallic);
        material.SetFloat("_Smoothness", smoothness);
        EditorUtility.SetDirty(material);
        return material;
    }

    private static GameObject Primitive(string name, PrimitiveType type, Vector3 position, Vector3 euler, Vector3 scale, Material material)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        go.transform.SetPositionAndRotation(position, Quaternion.Euler(euler));
        go.transform.localScale = scale;
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.GetComponent<MeshRenderer>().sharedMaterial = material;
        return go;
    }

    private static void CopyFolder(string from, string to)
    {
        if (!Directory.Exists(from))
            return;
        Directory.CreateDirectory(to);
        foreach (string file in Directory.GetFiles(from))
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)), true);
        foreach (string dir in Directory.GetDirectories(from))
            CopyFolder(dir, Path.Combine(to, Path.GetFileName(dir)));
    }
}
