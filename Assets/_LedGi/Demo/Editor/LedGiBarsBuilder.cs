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
        comp.compute = LedGiPackage.LoadCompute();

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
        LedGiBaker.FillBarsMesh(comp, mesh);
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

        string bakeInfo = LedGiBaker.BakeBars(comp, Root + "/Demo/Baked/LedGiBarsWeights.asset");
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
        LedGiBaker.FillBarsMesh(comp, mesh);
        if (newMesh)
            AssetDatabase.CreateAsset(mesh, meshPath);
        else
            EditorUtility.SetDirty(mesh);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(Root + "/Demo/Materials/Bars_Tube.mat");

        string weightsPath = Root + "/Demo/Baked/" + sceneName + "BarsWeights.asset";
        comp.weights = AssetDatabase.LoadAssetAtPath<Texture2D>(weightsPath);
        string info = LedGiBaker.BakeBars(comp, weightsPath);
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
        return LedGiBaker.RebakeBars(comp);
    }

}
