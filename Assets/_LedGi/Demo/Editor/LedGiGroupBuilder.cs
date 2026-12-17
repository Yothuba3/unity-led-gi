using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Builds the panel group demo: two rooms with 60 LEDs in two groups. The LEDs on the walls stay where they are, with the
/// shadows of the static set baked into their light; the ring under the ceiling turns, and its light follows.
/// </summary>
public static class LedGiGroupBuilder
{
    private const string ScenePath = "Assets/_LedGi/Demo/Scenes/LedGiGroup.unity";
    private const string WeightsPath = "Assets/_LedGi/Demo/Baked/LedGiGroupWeights.asset";
    private const string MaterialFolder = "Assets/_LedGi/Demo/Materials/Group";

    private static Material wall, dark;
    private static Transform set;

    [MenuItem("Tools/LedGi/Build Panel Group Demo")]
    public static void Build()
    {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;
        if (!AssetDatabase.IsValidFolder(MaterialFolder))
            AssetDatabase.CreateFolder("Assets/_LedGi/Demo/Materials", "Group");
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        RenderSettings.skybox = null;
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = Color.black;
        RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
        RenderSettings.reflectionIntensity = 0f;

        wall = Mat("Wall", "LedGi/Surface");
        wall.SetColor("_BaseColor", new Color(0.75f, 0.75f, 0.75f));
        wall.SetFloat("_Smoothness", 0.25f);
        dark = Mat("Dark", "LedGi/Surface");
        dark.SetColor("_BaseColor", new Color(0.45f, 0.45f, 0.47f));
        dark.SetFloat("_Smoothness", 0.5f);

        // --- the set: 16 x 5 x 10 m, parted at x = 2 with a doorway
        set = new GameObject("Set (static)").transform;
        const float t = 0.6f;
        Box("Floor", new Vector3(0f, -t / 2f, 0f), new Vector3(16f + 2f * t, t, 10f + 2f * t), dark);
        Box("Ceiling", new Vector3(0f, 5f + t / 2f, 0f), new Vector3(16f + 2f * t, t, 10f + 2f * t), wall);
        Box("Wall Left", new Vector3(-8f - t / 2f, 2.5f, 0f), new Vector3(t, 5f, 10f), wall);
        Box("Wall Right", new Vector3(8f + t / 2f, 2.5f, 0f), new Vector3(t, 5f, 10f), wall);
        Box("Wall Back", new Vector3(0f, 2.5f, 5f + t / 2f), new Vector3(16f, 5f, t), wall);
        Box("Wall Front", new Vector3(0f, 2.5f, -5f - t / 2f), new Vector3(16f, 5f, t), wall);
        Box("Partition", new Vector3(2f, 2.5f, 1.5f), new Vector3(t, 5f, 7f), wall);
        Box("Lintel", new Vector3(2f, 4f, -3.5f), new Vector3(t, 2f, 3f), wall);
        Box("Pillar A", new Vector3(-5f, 2.5f, 1.6f), new Vector3(0.5f, 5f, 0.5f), wall);
        Box("Pillar B", new Vector3(-1f, 2.5f, 1.6f), new Vector3(0.5f, 5f, 0.5f), wall);
        Box("Bench", new Vector3(-3f, 0.25f, -1.6f), new Vector3(2.4f, 0.5f, 0.6f), wall);
        Box("Plinth", new Vector3(5.2f, 0.5f, 0.5f), new Vector3(0.9f, 1f, 0.9f), wall);

        // --- the stage
        var stageObject = new GameObject("LED Stage");
        LedGiStage stage = ObjectFactory.AddComponent<LedGiStage>(stageObject);
        stage.volumeMin = new Vector3(-8.5f, -0.5f, -5.5f);
        stage.volumeSize = new Vector3(17f, 6f, 11f);
        stage.volumeResolution = new Vector3Int(28, 10, 18);
        stage.tilesX = 20;
        stage.tilesY = 11;
        stage.intensity = 11f;
        stage.debugMode = 8;
        stage.lightSize = 2f;

        // --- 40 LEDs on the walls, each with its own size and image
        var walls = new GameObject("LED Walls (group, stays)");
        var random = new System.Random(7);
        float Next(float lo, float hi) => lo + (hi - lo) * (float)random.NextDouble();
        var taken = new List<Rect>();
        int made = 0;
        for (int tries = 0; made < 26 && tries < 4000; tries++) // on the back wall of the large room
        {
            var size = new Vector2(Next(0.35f, 1.5f), Next(0.3f, 1.1f));
            var at = new Vector2(Next(-7.8f, 1.5f - size.x), Next(0.5f, 4.6f - size.y));
            if (!Free(taken, new Rect(at, size)))
                continue;
            Led(walls.transform, made, new Vector3(at.x + size.x / 2f, at.y + size.y / 2f, 4.95f), 0f, size, made % 3, 0.02f + 0.1f * made);
            made++;
        }
        for (int i = 0; i < 6; i++) // a row of tall ones on the left wall
            Led(walls.transform, made++, new Vector3(-7.95f, 2f, -3.6f + i * 1.2f), -90f, new Vector2(0.35f, 2.8f), 1, i / 6f);
        for (int i = 0; i < 8; i++) // in the small room
            Led(walls.transform, made++, new Vector3(7.95f, 1.2f + 1.4f * (i % 2), -3.5f + 1.1f * (i / 2) * 2f), 90f, new Vector2(1.6f, 1.1f), 2, i * 0.37f);
        LedGiPanelGroup still = Group(walls, stage, false);

        // --- a ring of 20 LEDs under the ceiling that turns
        var ring = new GameObject("LED Ring (group, moves)");
        ring.transform.position = new Vector3(-3f, 3.3f, -1.6f);
        for (int i = 0; i < 20; i++)
        {
            float angle = i * 18f;
            Vector3 outwards = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
            GameObject led = Led(ring.transform, made + i, ring.transform.position + outwards * 1.5f + Vector3.up * (0.15f * (i % 2)), angle + 180f, new Vector2(0.42f, 0.7f), 1, i / 10f);
            led.transform.Rotate(-40f, 0f, 0f); // down towards the floor
        }
        LedGiPanelGroup turning = Group(ring, stage, true);
        ring.AddComponent<LedGiGroupSpin>();

        // --- camera
        var cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
        Camera cam = cameraObject.AddComponent<Camera>();
        cam.transform.position = new Vector3(0.9f, 2.1f, -4.7f);
        cam.transform.LookAt(new Vector3(-3.6f, 1.7f, 2.5f));
        cam.fieldOfView = 68f;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.black;
        cam.allowHDR = true;
        cam.nearClipPlane = 0.05f;

        still.Apply();
        turning.Apply();
        EditorSceneManager.SaveScene(scene, ScenePath);
        stage.weights = AssetDatabase.LoadAssetAtPath<Texture2D>(WeightsPath);
        Debug.Log("LedGi panel group demo: " + LedGiBaker.Rebake(stage, WeightsPath) + "\t" + still.Problem + turning.Problem);
        EditorUtility.SetDirty(stage);
        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
    }

    private static bool Free(List<Rect> taken, Rect place)
    {
        var wide = new Rect(place.x - 0.12f, place.y - 0.12f, place.width + 0.24f, place.height + 0.24f);
        foreach (Rect other in taken)
        {
            if (other.Overlaps(wide))
                return false;
        }
        taken.Add(place);
        return true;
    }

    private static LedGiPanelGroup Group(GameObject owner, LedGiStage stage, bool moves)
    {
        var group = owner.AddComponent<LedGiPanelGroup>();
        group.stage = stage;
        group.moves = moves;
        group.AddChildren();
        return group;
    }

    private static GameObject Led(Transform parent, int index, Vector3 position, float yaw, Vector2 size, int kind, float phase)
    {
        Material material = Mat("Led" + index.ToString("00"), "LedGi/Demo/Group Pattern");
        float hue = Mathf.Repeat(0.55f + index * 0.137f, 1f);
        material.SetColor("_ColorA", Color.HSVToRGB(hue, 0.85f, 1f));
        material.SetColor("_ColorB", Color.HSVToRGB(Mathf.Repeat(hue + 0.4f, 1f), 0.85f, 1f));
        material.SetFloat("_Kind", kind);
        material.SetFloat("_Phase", phase);
        material.SetFloat("_Speed", kind == 2 ? 0.5f : 0.22f);
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = "LED " + index.ToString("00");
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
        go.transform.localScale = new Vector3(size.x, size.y, 1f);
        go.transform.SetParent(parent, true);
        go.GetComponent<MeshRenderer>().sharedMaterial = material;
        return go;
    }

    private static void Box(string name, Vector3 position, Vector3 size, Material material)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.position = position;
        go.transform.localScale = size;
        go.transform.SetParent(set, true);
        go.GetComponent<MeshRenderer>().sharedMaterial = material;
        go.isStatic = true;
    }

    private static Material Mat(string name, string shader)
    {
        string path = MaterialFolder + "/" + name + ".mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(Shader.Find(shader));
            AssetDatabase.CreateAsset(material, path);
        }
        EditorUtility.SetDirty(material);
        return material;
    }
}
