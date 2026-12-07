using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Arena-sized test scene: a 70 x 22 x 100 m box with a stage, three LED panels, tiered stands and an audience.
/// The audience uses the same person shape as the set scene, merged into a few meshes so that
/// thousands of people do not become thousands of draw calls in every shadow map.
/// </summary>
public static partial class LedGiSampleBuilder
{
    private const float ArenaHalfWidth = 35f;   // x: -35 .. 35
    private const float ArenaHalfDepth = 50f;   // z: -50 .. 50 (the stage is at +z)
    private const float ArenaHeight = 22f;
    private const int ArenaPeoplePerMesh = 600;

    public static string BuildArena()
    {
        if (EditorSceneManager.GetActiveScene().isDirty)
            return "active scene has unsaved changes; aborted";

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var rootGo = new GameObject("LedGiSampleStage");
        var stage = rootGo.AddComponent<LedGiSampleStage>();
        stage.enabled = false;
        stage.compute = AssetDatabase.LoadAssetAtPath<ComputeShader>(Root + "/Shaders/LedGiSample.compute");
        stage.volumeMin = new Vector3(-ArenaHalfWidth, 0f, -ArenaHalfDepth);
        stage.volumeSize = new Vector3(ArenaHalfWidth * 2f, ArenaHeight, ArenaHalfDepth * 2f);
        stage.volumeResolution = new Vector3Int(35, 11, 50); // 2 m cells
        stage.tilesX = 12;
        stage.tilesY = 7;
        stage.weightColumns = 16;
        stage.shadowed = true;
        stage.debugMode = 7;
        stage.patternMode = 4;
        stage.patternTime = 1.5f;
        stage.shadowResolution = 4096;
        stage.fogMaxDistance = 150f;
        stage.fogSteps = 48;
        stage.fogDensity = 0.01f;

        // LED panels behind the stage: a 24 x 10 m centre panel and two 10 x 10 m wings turned 30 degrees inwards.
        Material ledMat = AssetDatabase.LoadAssetAtPath<Material>(Root + "/Materials/Led.mat");
        const float ledBottom = 3f, ledZ = 46f, ledHeight = 10f;
        float[] angles = { 30f, 0f, -30f };
        float[] widths = { 10f, 24f, 10f };
        Vector3[] innerEnds = { new Vector3(-12.5f, ledBottom, ledZ), new Vector3(12f, ledBottom, ledZ), new Vector3(12.5f, ledBottom, ledZ) };
        for (int i = 0; i < 3; i++)
        {
            float rad = angles[i] * Mathf.Deg2Rad;
            Vector3 dirX = new Vector3(Mathf.Cos(rad), 0f, Mathf.Sin(rad));
            Vector3 normal = new Vector3(Mathf.Sin(rad), 0f, -Mathf.Cos(rad));
            Vector3 axisX = dirX * widths[i];
            Vector3 axisY = new Vector3(0f, ledHeight, 0f);
            Vector3 origin = (i == 2) ? innerEnds[i] : innerEnds[i] - axisX;

            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "LED_" + i;
            quad.transform.SetParent(rootGo.transform);
            quad.transform.position = origin + axisX * 0.5f + axisY * 0.5f;
            quad.transform.rotation = Quaternion.LookRotation(-normal, Vector3.up);
            quad.transform.localScale = new Vector3(widths[i], ledHeight, 1f);
            Object.DestroyImmediate(quad.GetComponent<Collider>());
            quad.GetComponent<MeshRenderer>().sharedMaterial = ledMat;
            stage.panels.Add(new LedGiSampleStage.Panel
            {
                origin = origin, axisX = axisX, axisY = axisY, normal = normal, renderer = quad.GetComponent<MeshRenderer>(),
            });
        }

        Material gray = SetMaterial("MatteGray"), white = SetMaterial("MatteWhite"), dark = SetMaterial("MatteDark");

        // The box. Every slab sits just outside the volume.
        var box = new GameObject("Arena");
        box.transform.SetParent(rootGo.transform);
        const float wall = 0.5f;
        float w = ArenaHalfWidth * 2f, d = ArenaHalfDepth * 2f;
        SetBox(box, "Floor", new Vector3(0f, -wall * 0.5f, 0f), new Vector3(w, wall, d), gray);
        SetBox(box, "Ceiling", new Vector3(0f, ArenaHeight + wall * 0.5f, 0f), new Vector3(w, wall, d), dark);
        SetBox(box, "WallLeft", new Vector3(-ArenaHalfWidth - wall * 0.5f, ArenaHeight * 0.5f, 0f), new Vector3(wall, ArenaHeight, d), gray);
        SetBox(box, "WallRight", new Vector3(ArenaHalfWidth + wall * 0.5f, ArenaHeight * 0.5f, 0f), new Vector3(wall, ArenaHeight, d), gray);
        SetBox(box, "WallBack", new Vector3(0f, ArenaHeight * 0.5f, -ArenaHalfDepth - wall * 0.5f), new Vector3(w, ArenaHeight, wall), gray);
        SetBox(box, "WallStage", new Vector3(0f, ArenaHeight * 0.5f, ArenaHalfDepth + wall * 0.5f), new Vector3(w, ArenaHeight, wall), dark);

        // Stage with a runway and a truss frame above it.
        var stageSet = new GameObject("Stage");
        stageSet.transform.SetParent(rootGo.transform);
        const float stageTop = 1.5f;
        SetBox(stageSet, "Deck", new Vector3(0f, stageTop * 0.5f, 40f), new Vector3(34f, stageTop, 14f), dark);
        SetBox(stageSet, "Runway", new Vector3(0f, stageTop * 0.5f, 27f), new Vector3(4f, stageTop, 12f), dark);
        SetBox(stageSet, "CentreStage", new Vector3(0f, stageTop * 0.5f, 19f), new Vector3(8f, stageTop, 6f), dark);
        SetBox(stageSet, "TrussLeft", new Vector3(-17.5f, 8f, 34f), new Vector3(0.6f, 16f, 0.6f), dark);
        SetBox(stageSet, "TrussRight", new Vector3(17.5f, 8f, 34f), new Vector3(0.6f, 16f, 0.6f), dark);
        SetBox(stageSet, "TrussTop", new Vector3(0f, 16.3f, 34f), new Vector3(35.6f, 0.6f, 0.6f), dark);
        for (int i = 0; i < 5; i++)
            SetBox(stageSet, "Riser", new Vector3(-10f + i * 5f, stageTop + 0.4f, 43f), new Vector3(3f, 0.8f, 2.4f), gray);

        // Tiered stands along both sides and at the back.
        var stands = new GameObject("Stands");
        stands.transform.SetParent(rootGo.transform);
        const float tierDepth = 1.3f, tierRise = 0.75f, standBase = 1.5f;
        const int sideTiers = 10, backTiers = 13;
        const float floorHalfWidth = ArenaHalfWidth - sideTiers * tierDepth;   // 22 m
        const float floorBack = -ArenaHalfDepth + backTiers * tierDepth;       // -33.1 m
        const float sideFront = 30f;                                           // side stands end here (towards the stage)
        var seats = new List<Vector3>();
        for (int t = 0; t < sideTiers; t++)
        {
            float top = standBase + t * tierRise;
            float x = floorHalfWidth + (t + 0.5f) * tierDepth;
            float zMid = (sideFront - ArenaHalfDepth) * 0.5f, zLen = sideFront + ArenaHalfDepth;
            SetBox(stands, "SideTierL", new Vector3(-x, top * 0.5f, zMid), new Vector3(tierDepth, top, zLen), gray);
            SetBox(stands, "SideTierR", new Vector3(x, top * 0.5f, zMid), new Vector3(tierDepth, top, zLen), gray);
            for (float z = floorBack + 0.4f; z < sideFront - 0.4f; z += 0.8f)
            {
                seats.Add(new Vector3(-x, top, z));
                seats.Add(new Vector3(x, top, z));
            }
        }
        for (int t = 0; t < backTiers; t++)
        {
            float top = standBase + t * tierRise;
            float z = floorBack - (t + 0.5f) * tierDepth;
            SetBox(stands, "BackTier", new Vector3(0f, top * 0.5f, z), new Vector3(floorHalfWidth * 2f, top, tierDepth), gray);
            for (float x = -floorHalfWidth + 0.4f; x < floorHalfWidth - 0.4f; x += 0.8f)
                seats.Add(new Vector3(x, top, z));
        }

        // Standing audience on the floor, leaving the runway and the centre stage clear.
        var floorSpots = new List<Vector3>();
        var random = new System.Random(12345);
        for (float z = floorBack + 1.5f; z < 31.5f; z += 1.0f)
        {
            for (float x = -floorHalfWidth + 1.2f; x < floorHalfWidth - 1.2f; x += 0.9f)
            {
                bool runway = Mathf.Abs(x) < 3.2f && z > 20f;
                bool centre = Mathf.Abs(x) < 5.2f && z > 15f && z < 23f;
                if (runway || centre)
                    continue;
                floorSpots.Add(new Vector3(x + ((float)random.NextDouble() - 0.5f) * 0.4f, 0f, z + ((float)random.NextDouble() - 0.5f) * 0.4f));
            }
        }

        // A few people on the stage as individual objects, so they can be moved by hand.
        var performers = new GameObject("Performers");
        performers.transform.SetParent(rootGo.transform);
        Vector3[] performerSpots =
        {
            new Vector3(0f, stageTop, 19f), new Vector3(-2.5f, stageTop, 37f), new Vector3(2.5f, stageTop, 37f),
            new Vector3(-7f, stageTop, 39f), new Vector3(7f, stageTop, 39f),
        };
        foreach (Vector3 spot in performerSpots)
            MakePrimitive(performers, "Person", PrimitiveType.Capsule, spot + new Vector3(0f, 0.85f, 0f), new Vector3(0.45f, 0.85f, 0.45f), white);
        foreach (Collider c in performers.GetComponentsInChildren<Collider>())
            Object.DestroyImmediate(c);

        // Audience: merged meshes, split by material and by a fixed number of people.
        const string crowdPath = Root + "/Baked/LedGiSampleArenaCrowd.asset";
        AssetDatabase.DeleteAsset(crowdPath);
        var crowd = new GameObject("Audience");
        crowd.transform.SetParent(rootGo.transform);
        Material[] crowdMats = { white, gray, dark };
        var groups = new List<Vector3>[crowdMats.Length];
        for (int i = 0; i < groups.Length; i++)
            groups[i] = new List<Vector3>();
        foreach (Vector3 p in floorSpots)
            groups[random.Next(crowdMats.Length)].Add(p);
        foreach (Vector3 p in seats)
            groups[random.Next(crowdMats.Length)].Add(p);

        ArenaPersonMesh(out Vector3[] personVertices, out Vector3[] personNormals, out int[] personTriangles);
        int people = 0, meshCount = 0;
        Object mainAsset = null;
        for (int g = 0; g < groups.Length; g++)
        {
            for (int start = 0; start < groups[g].Count; start += ArenaPeoplePerMesh)
            {
                int count = Mathf.Min(ArenaPeoplePerMesh, groups[g].Count - start);
                var vertices = new Vector3[count * personVertices.Length];
                var normals = new Vector3[vertices.Length];
                var triangles = new int[count * personTriangles.Length];
                for (int n = 0; n < count; n++)
                {
                    Vector3 offset = groups[g][start + n];
                    float height = 0.92f + (float)random.NextDouble() * 0.16f; // 1.56 .. 1.84 m
                    int v0 = n * personVertices.Length;
                    for (int v = 0; v < personVertices.Length; v++)
                    {
                        Vector3 p = personVertices[v];
                        vertices[v0 + v] = offset + new Vector3(p.x, p.y * height, p.z);
                        normals[v0 + v] = personNormals[v];
                    }
                    int t0 = n * personTriangles.Length;
                    for (int t = 0; t < personTriangles.Length; t++)
                        triangles[t0 + t] = v0 + personTriangles[t];
                }
                var mesh = new Mesh { name = "Crowd_" + crowdMats[g].name + "_" + (start / ArenaPeoplePerMesh) };
                mesh.indexFormat = vertices.Length > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
                mesh.vertices = vertices;
                mesh.normals = normals;
                mesh.triangles = triangles;
                mesh.RecalculateBounds();
                if (mainAsset == null)
                {
                    AssetDatabase.CreateAsset(mesh, crowdPath);
                    mainAsset = mesh;
                }
                else
                    AssetDatabase.AddObjectToAsset(mesh, crowdPath);

                var go = new GameObject(mesh.name);
                go.transform.SetParent(crowd.transform);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                go.AddComponent<MeshRenderer>().sharedMaterial = crowdMats[g];
                people += count;
                meshCount++;
            }
        }

        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.01f, 0.01f, 0.01f);
        RenderSettings.skybox = null;
        RenderSettings.reflectionIntensity = 0f;

        // Camera at the top of the back stand, looking at the stage.
        var camGo = new GameObject("Camera");
        camGo.tag = "MainCamera";
        var cam = camGo.AddComponent<Camera>();
        cam.transform.position = new Vector3(0f, 12.5f, -47f);
        cam.transform.LookAt(new Vector3(0f, 5f, 40f));
        cam.fieldOfView = 50f;
        cam.farClipPlane = 300f;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.black;
        cam.allowHDR = true;

        var job = new BakeJob
        {
            volumeMin = stage.volumeMin, volumeSize = stage.volumeSize, volumeResolution = stage.volumeResolution,
            tilesX = stage.tilesX, tilesY = stage.tilesY, weightColumns = stage.weightColumns, occlusion = false,
            mirrorBehindPanels = true, writeGeometricF = false,
            ledOrigins = stage.panels.ConvertAll(p => p.origin).ToArray(),
            ledAxesX = stage.panels.ConvertAll(p => p.axisX).ToArray(),
            ledAxesY = stage.panels.ConvertAll(p => p.axisY).ToArray(),
            ledNormals = stage.panels.ConvertAll(p => p.normal).ToArray(),
        };
        string bakeInfo = Bake(job, "Arena");
        stage.weights = job.weights;

        stage.enabled = true;
        EditorSceneManager.SaveScene(scene, Root + "/Scenes/LedGiSampleArena.unity");
        AssetDatabase.SaveAssets();
        return "built arena: people=" + people + " (floor " + floorSpots.Count + ", seats " + seats.Count + ") crowd meshes=" + meshCount + "\n" + bakeInfo;
    }

    /// <summary>
    /// Low-polygon version of the set scene's Person (a capsule 0.45 m wide and 1.7 m tall, feet at y = 0).
    /// 8 sides and 2 rings per cap, so that thousands of them stay light.
    /// </summary>
    private static void ArenaPersonMesh(out Vector3[] vertices, out Vector3[] normals, out int[] triangles)
    {
        const int sides = 8, capRings = 2;
        const float radius = 0.225f, height = 1.7f;
        var v = new List<Vector3>();
        var n = new List<Vector3>();
        var t = new List<int>();

        // Rings from the bottom cap to the top cap. Each entry: (elevation angle, centre height).
        var rings = new List<(float angle, float centre)>();
        for (int r = 1; r <= capRings; r++)
            rings.Add((-90f + 90f * r / capRings, radius));
        for (int r = 0; r < capRings; r++)
            rings.Add((90f * r / capRings, height - radius));

        v.Add(Vector3.zero);
        n.Add(Vector3.down);
        foreach ((float angle, float centre) in rings)
        {
            float rad = angle * Mathf.Deg2Rad;
            for (int s = 0; s < sides; s++)
            {
                float a = s * Mathf.PI * 2f / sides;
                var dir = new Vector3(Mathf.Cos(rad) * Mathf.Cos(a), Mathf.Sin(rad), Mathf.Cos(rad) * Mathf.Sin(a));
                v.Add(new Vector3(0f, centre, 0f) + dir * radius);
                n.Add(dir);
            }
        }
        int top = v.Count;
        v.Add(new Vector3(0f, height, 0f));
        n.Add(Vector3.up);

        for (int s = 0; s < sides; s++)
        {
            int next = (s + 1) % sides;
            t.Add(0); t.Add(1 + s); t.Add(1 + next);
            for (int r = 0; r < rings.Count - 1; r++)
            {
                int a = 1 + r * sides + s, b = 1 + r * sides + next, c = a + sides, e = b + sides;
                t.Add(a); t.Add(c); t.Add(b);
                t.Add(b); t.Add(c); t.Add(e);
            }
            int last = 1 + (rings.Count - 1) * sides;
            t.Add(top); t.Add(last + next); t.Add(last + s);
        }
        vertices = v.ToArray();
        normals = n.ToArray();
        triangles = t.ToArray();
    }
}
