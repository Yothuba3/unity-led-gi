using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Set scene: stage pieces that block the LED light (shadow maps) and fog lit by the LED (light shafts).
/// </summary>
public static partial class LedGiSampleBuilder
{
    private static Material SetMaterial(string name)
    {
        return AssetDatabase.LoadAssetAtPath<Material>(Root + "/Materials/" + name + ".mat");
    }

    private static GameObject SetBox(GameObject parent, string name, Vector3 position, Vector3 scale, Material material)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(parent.transform);
        go.transform.localPosition = position;
        go.transform.localScale = scale;
        UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
        go.GetComponent<MeshRenderer>().sharedMaterial = material;
        return go;
    }

    public static string BuildSet()
    {
        if (EditorSceneManager.GetActiveScene().isDirty)
            return "active scene has unsaved changes; aborted";

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var rootGo = new GameObject("LedGiSampleStage");
        var stage = rootGo.AddComponent<LedGiSampleStage>();
        stage.enabled = false;
        stage.compute = AssetDatabase.LoadAssetAtPath<ComputeShader>(Root + "/Shaders/LedGiSample.compute");
        stage.volumeMin = new Vector3(-10f, 0f, -9f);
        stage.volumeSize = new Vector3(20f, 6f, 15f);
        stage.volumeResolution = new Vector3Int(40, 12, 30);
        stage.weightColumns = 16;
        stage.shadowed = true;
        stage.debugMode = 7;
        stage.patternMode = 4;
        stage.patternTime = 1.5f;

        Material ledMat = AssetDatabase.LoadAssetAtPath<Material>(Root + "/Materials/Led.mat");
        float[] angles = { 35f, 0f, -35f };
        Vector3[] innerEnds = { new Vector3(-2.3f, 0.5f, 5f), new Vector3(2f, 0.5f, 5f), new Vector3(2.3f, 0.5f, 5f) };
        for (int i = 0; i < 3; i++)
        {
            float rad = angles[i] * Mathf.Deg2Rad;
            Vector3 dirX = new Vector3(Mathf.Cos(rad), 0f, Mathf.Sin(rad));
            Vector3 normal = new Vector3(Mathf.Sin(rad), 0f, -Mathf.Cos(rad));
            Vector3 axisX = dirX * 4f;
            Vector3 axisY = new Vector3(0f, 3f, 0f);
            Vector3 origin = (i == 2) ? innerEnds[i] : innerEnds[i] - axisX;

            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "LED_" + i;
            quad.transform.SetParent(rootGo.transform);
            quad.transform.position = origin + axisX * 0.5f + axisY * 0.5f;
            quad.transform.rotation = Quaternion.LookRotation(-normal, Vector3.up);
            quad.transform.localScale = new Vector3(4f, 3f, 1f);
            UnityEngine.Object.DestroyImmediate(quad.GetComponent<Collider>());
            quad.GetComponent<MeshRenderer>().sharedMaterial = ledMat;
            stage.panels.Add(new LedGiSampleStage.Panel
            {
                origin = origin, axisX = axisX, axisY = axisY, normal = normal, renderer = quad.GetComponent<MeshRenderer>(),
            });
        }

        Material gray = SetMaterial("MatteGray"), white = SetMaterial("MatteWhite"), dark = SetMaterial("MatteDark");
        SetBox(rootGo, "Floor", new Vector3(0f, -0.05f, -1.5f), new Vector3(20f, 0.1f, 15f), gray);

        // Stage set. None of it is baked (the shadow maps make the shadows).
        var set = new GameObject("Set");
        set.transform.SetParent(rootGo.transform);

        // Slatted screen in front of the centre panel (slides left and right in play mode)
        var louver = new GameObject("Louver");
        louver.transform.SetParent(set.transform);
        louver.transform.localPosition = new Vector3(0f, 0f, 3.4f);
        for (int i = 0; i < 7; i++)
            SetBox(louver, "Slat", new Vector3(-1.5f + i * 0.5f, 1.9f, 0f), new Vector3(0.14f, 3.8f, 0.08f), dark);
        SetBox(louver, "Rail", new Vector3(0f, 3.85f, 0f), new Vector3(3.4f, 0.12f, 0.12f), dark);

        // Left: a wall with windows
        var wall = new GameObject("WindowWall");
        wall.transform.SetParent(set.transform);
        wall.transform.SetLocalPositionAndRotation(new Vector3(-4.2f, 0f, 1.6f), Quaternion.Euler(0f, 35f, 0f));
        SetBox(wall, "Bottom", new Vector3(0f, 0.5f, 0f), new Vector3(3f, 1f, 0.12f), white);
        SetBox(wall, "Top", new Vector3(0f, 2.9f, 0f), new Vector3(3f, 0.8f, 0.12f), white);
        SetBox(wall, "Left", new Vector3(-1.25f, 1.75f, 0f), new Vector3(0.5f, 1.5f, 0.12f), white);
        SetBox(wall, "Mid", new Vector3(0f, 1.75f, 0f), new Vector3(0.3f, 1.5f, 0.12f), white);
        SetBox(wall, "Right", new Vector3(1.25f, 1.75f, 0f), new Vector3(0.5f, 1.5f, 0.12f), white);

        // Right: two pillars and a beam
        SetBox(set, "PillarA", new Vector3(3.4f, 2f, 2.2f), new Vector3(0.35f, 4f, 0.35f), white);
        SetBox(set, "PillarB", new Vector3(5.2f, 2f, 0.6f), new Vector3(0.35f, 4f, 0.35f), white);
        SetBox(set, "Beam", new Vector3(4.3f, 4.1f, 1.4f), new Vector3(0.3f, 0.3f, 3.2f), white).transform.localRotation =
            Quaternion.Euler(0f, -48.4f, 0f);

        // Centre: risers
        SetBox(set, "RiserLow", new Vector3(0f, 0.15f, 0.6f), new Vector3(4f, 0.3f, 2.4f), gray);
        SetBox(set, "RiserHigh", new Vector3(0f, 0.45f, 1.1f), new Vector3(2.4f, 0.3f, 1.2f), gray);

        // Receivers for reference (person-sized capsules and spheres)
        Material[] mats = { white, SetMaterial("WhiteGloss"), SetMaterial("MetalRough"), SetMaterial("Gold") };
        var objects = new GameObject("Objects");
        objects.transform.SetParent(rootGo.transform);
        Vector3[] spots =
        {
            new Vector3(-1.2f, 0f, -0.2f), new Vector3(0.9f, 0f, -1.4f), new Vector3(-5.6f, 0f, -0.8f), new Vector3(-3.4f, 0f, -2.2f),
            new Vector3(3.6f, 0f, -1.2f), new Vector3(6.0f, 0f, -1.8f), new Vector3(1.8f, 0f, -3.6f), new Vector3(-1.8f, 0f, -4.0f),
        };
        for (int i = 0; i < spots.Length; i++)
        {
            if (i % 2 == 0)
                MakePrimitive(objects, "Person", PrimitiveType.Capsule, spots[i] + new Vector3(0f, 0.85f, 0f),
                    new Vector3(0.45f, 0.85f, 0.45f), mats[i % mats.Length]);
            else
                MakePrimitive(objects, "Ball", PrimitiveType.Sphere, spots[i] + new Vector3(0f, 0.5f, 0f), Vector3.one, mats[i % mats.Length]);
        }
        foreach (Collider c in objects.GetComponentsInChildren<Collider>())
            UnityEngine.Object.DestroyImmediate(c);

        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.01f, 0.01f, 0.01f);
        RenderSettings.skybox = null;
        RenderSettings.reflectionIntensity = 0f;

        var camGo = new GameObject("Camera");
        camGo.tag = "MainCamera";
        var cam = camGo.AddComponent<Camera>();
        cam.transform.position = new Vector3(0f, 3.4f, -10.5f);
        cam.transform.LookAt(new Vector3(0f, 1.3f, 1f));
        cam.fieldOfView = 50f;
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
        string bakeInfo = Bake(job, "Set");
        stage.weights = job.weights;

        stage.enabled = true;
        EditorSceneManager.SaveScene(scene, Root + "/Scenes/LedGiSampleSet.unity");
        AssetDatabase.SaveAssets();
        return "built set\n" + bakeInfo;
    }
}
