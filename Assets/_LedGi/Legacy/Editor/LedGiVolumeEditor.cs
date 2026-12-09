using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>Inspector of the legacy LedGiVolume (a memo, see LedGiVolume.cs). Drawn with the package's LedGiInspectorUI.</summary>
[CustomEditor(typeof(LedGiVolume))]
public sealed class LedGiVolumeEditor : Editor
{
    private static readonly int[] ModeValues = { 0, 1, 2, 3 };
    private static readonly GUIContent[] ModeNames =
    {
        new GUIContent("Volume"), new GUIContent("Representative Point (comparison)"),
        new GUIContent("All Tiles Per Pixel, No Occlusion (reference)"), new GUIContent("LED Light Off"),
    };

    private SerializedProperty P(string name)
    {
        return serializedObject.FindProperty(name);
    }

    public override void OnInspectorGUI()
    {
        var vol = (LedGiVolume)target;
        serializedObject.Update();
        bool rebuild = false;

        int tiles = vol.tilesX * vol.tilesY;
        Vector3Int res = vol.volumeResolution;
        int voxels = res.x * res.y * res.z;
        string reason = vol.compute == null ? "No compute shader" : vol.weights == null ? "No weights" : !vol.isActiveAndEnabled ? "Disabled" : "Not initialized";
        LedGiInspectorUI.Title("LED Panel GI (single panel)", vol.Ready, reason);

        var stats = new List<string>
        {
            "<b>Tiles</b>  " + tiles + " (" + vol.tilesX + " x " + vol.tilesY + ")",
            "<b>Voxels</b>  " + voxels.ToString("N0") + " (" + res.x + " x " + res.y + " x " + res.z + ", cell "
                + LedGiInspectorUI.CellSize(vol.volumeSize, res) + ")",
        };
        if (vol.weights != null)
            stats.Add("<b>Weights</b>  " + vol.weights.width + " x " + vol.weights.height + "  "
                + LedGiInspectorUI.Megabytes(UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(vol.weights))
                + "   <b>Per update</b>  " + ((long)voxels * tiles).ToString("N0") + " weight reads");
        LedGiInspectorUI.Stats(stats.ToArray());

        string problem = LedGiInspectorUI.ValidateWeights(vol.weights, tiles, voxels, vol.weightColumns);
        if (problem != null)
            EditorGUILayout.HelpBox(problem, MessageType.Warning);

        if (LedGiInspectorUI.Section("volume.pattern", "Test Pattern"))
        {
            SerializedProperty pattern = P("patternMode");
            pattern.intValue = EditorGUILayout.IntPopup(new GUIContent("Pattern", pattern.tooltip), pattern.intValue,
                LedGiInspectorUI.PatternNames, LedGiInspectorUI.StagePatternValues);
            if (pattern.intValue == 2)
                EditorGUILayout.PropertyField(P("litPixel"), new GUIContent("Lit Pixel", P("litPixel").tooltip));
            if (pattern.intValue == 3)
                EditorGUILayout.PropertyField(P("starDensity"), new GUIContent("Dot Density", P("starDensity").tooltip));
            EditorGUILayout.PropertyField(P("patternTime"), new GUIContent("Time", P("patternTime").tooltip));
            EditorGUILayout.PropertyField(P("animate"), new GUIContent("Animate In Play Mode", P("animate").tooltip));
        }

        if (LedGiInspectorUI.Section("volume.lighting", "Lighting"))
        {
            SerializedProperty mode = P("debugMode");
            EditorGUILayout.HelpBox("Legacy component, kept as a memo. The shaders no longer have its receiver modes (see Legacy/LedGiLegacyModes.hlsl), so it does not light the scene. Use LedGiStage instead.", MessageType.Warning);
            EditorGUILayout.PropertyField(mode);
            EditorGUILayout.PropertyField(P("intensity"));
            EditorGUILayout.PropertyField(P("normalBias"));
        }

        if (LedGiInspectorUI.Section("volume.setup", "Setup (baked layout)", false))
        {
            EditorGUILayout.HelpBox("These values describe the layout the weights were baked for. Changing the resolution, the tile counts or the panel requires a re-bake.", MessageType.None);
            EditorGUI.BeginChangeCheck();
            EditorGUILayout.PropertyField(P("compute"));
            EditorGUILayout.PropertyField(P("weights"));
            EditorGUILayout.PropertyField(P("weightColumns"));
            EditorGUILayout.PropertyField(P("geometricF"), new GUIContent("Geometric F", P("geometricF").tooltip));
            EditorGUILayout.Space(4f);
            EditorGUILayout.PropertyField(P("volumeMin"), new GUIContent("Volume Min", P("volumeMin").tooltip));
            EditorGUILayout.PropertyField(P("volumeSize"), new GUIContent("Volume Size", P("volumeSize").tooltip));
            EditorGUILayout.PropertyField(P("volumeResolution"), new GUIContent("Volume Resolution", P("volumeResolution").tooltip));
            EditorGUILayout.Space(4f);
            EditorGUILayout.PropertyField(P("ledOrigin"), new GUIContent("Panel Origin", P("ledOrigin").tooltip));
            EditorGUILayout.PropertyField(P("ledAxisX"), new GUIContent("Panel Axis X", P("ledAxisX").tooltip));
            EditorGUILayout.PropertyField(P("ledAxisY"), new GUIContent("Panel Axis Y", P("ledAxisY").tooltip));
            EditorGUILayout.PropertyField(P("ledNormal"), new GUIContent("Panel Normal", P("ledNormal").tooltip));
            EditorGUILayout.PropertyField(P("tilesX"), new GUIContent("Tiles X", P("tilesX").tooltip));
            EditorGUILayout.PropertyField(P("tilesY"), new GUIContent("Tiles Y", P("tilesY").tooltip));
            rebuild |= EditorGUI.EndChangeCheck();
        }

        if (LedGiInspectorUI.Section("volume.gizmos", "Gizmos"))
            LedGiInspectorUI.GizmoSection(P("gizmos"), res, false);

        bool changed = serializedObject.ApplyModifiedProperties();

        EditorGUILayout.Space(6f);
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button(new GUIContent("Rebuild Resources", "Release and re-create the render textures and buffers.")))
                rebuild = true;
            if (GUILayout.Button(new GUIContent("Frame Volume", "Frame the irradiance volume in the Scene view.")))
                LedGiInspectorUI.FrameBounds(vol.volumeMin, vol.volumeSize);
        }

        if (rebuild && vol.isActiveAndEnabled)
            vol.Rebuild();
        else if (changed && vol.isActiveAndEnabled)
            vol.UpdateNow();
        if (rebuild || changed)
            SceneView.RepaintAll();

        EditorGUILayout.Space(2f);
        if (GUILayout.Button(new GUIContent("Re-bake Weights", "Bake the weights again for the layout in Setup and overwrite the weights asset.")))
        {
            EditorApplication.delayCall += () => Rebake(vol);
            GUIUtility.ExitGUI();
        }
    }

    private static void Rebake(LedGiVolume vol)
    {
        if (vol == null)
            return;
        if (Application.isPlaying)
        {
            EditorUtility.DisplayDialog("LED GI", "Exit play mode before baking the weights.", "OK");
            return;
        }
        EditorUtility.DisplayProgressBar("LED GI", "Baking weights...", 0.5f);
        try
        {
            Debug.Log("LED GI: " + LedGiBuilder.Rebake(vol), vol);
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(vol.gameObject.scene);
        SceneView.RepaintAll();
    }
}
