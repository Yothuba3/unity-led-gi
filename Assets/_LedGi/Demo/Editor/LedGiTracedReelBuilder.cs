using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>Makes a copy of the demo reel scene with the traced shadows (LedGiTracedShadows) and the shots that test them. The original stays as it is.</summary>
public static class LedGiTracedReelBuilder
{
    public const string Scene = "Assets/_LedGi/Demo/Scenes/LedGiTracedReel.unity";

    [MenuItem("Tools/LedGi/Build Traced Shadow Reel")]
    public static void Build()
    {
        if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            Make();
    }

    public static void Make()
    {
        AssetDatabase.DeleteAsset(Scene);
        if (!AssetDatabase.CopyAsset("Assets/_LedGi/Demo/Scenes/LedGiShow.unity", Scene))
            throw new System.Exception("the demo reel scene could not be copied");
        var scene = EditorSceneManager.OpenScene(Scene);
        var area = Object.FindFirstObjectByType<LedGiArea>();
        for (int i = 9; i < area.panels.Count; i++)
            area.panels[i].castShadows = true; // the tilting panels: with shadow maps too, so that the two can be compared
        var go = new GameObject("Traced Shadows");
        var shadows = go.AddComponent<LedGiTracedShadows>();
        const string folder = LedGiPackage.Root + "/Shaders/";
        shadows.compute = AssetDatabase.LoadAssetAtPath<ComputeShader>(folder + "LedGiTracedShadows.compute");
        shadows.hardware = AssetDatabase.LoadAssetAtPath<ComputeShader>(folder + "LedGiTracedShadowsHardware.compute");
        shadows.voxelize = AssetDatabase.LoadAssetAtPath<Shader>(folder + "LedGiTracedVoxelize.shader");
        // The LEDs turn, so nothing can be baked: everything in the hall blocks by rays. Without the ray tracing hardware
        // only what is listed here casts shadows.
        shadows.building = true;
        shadows.directShare = 1f;
        shadows.voxel = 0.2f;
        foreach (string name in new[] { "Set", "Louvers", "Performers", "Balls", "Audience", "Flyers" })
        {
            GameObject caster = GameObject.Find(name);
            if (caster != null)
                shadows.movers.Add(caster);
        }
        var reel = go.AddComponent<LedGiTracedReel>();
        reel.area = area;
        reel.shadows = shadows;
        reel.bars = Object.FindFirstObjectByType<LedGiBars>();
        reel.shotCamera = Camera.main;
        reel.audience = GameObject.Find("Audience");
        reel.pillarMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/_LedGi/Demo/Materials/MatteGray.mat");
        EditorSceneManager.SaveScene(scene);
    }
}
