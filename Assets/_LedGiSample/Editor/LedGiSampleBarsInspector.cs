using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(LedGiSampleBars))]
public sealed class LedGiSampleBarsEditor : Editor
{
    private static readonly int[] PatternValues = { 0, 1, 2, 3, 6, 7, 8, 5, 9, 4 };
    private static readonly GUIContent[] PatternNames =
    {
        new GUIContent("White"), new GUIContent("Rainbow Drift"), new GUIContent("Running Pulses"),
        new GUIContent("Random Switching"), new GUIContent("Strobe"), new GUIContent("Red"), new GUIContent("Failing Neon"),
        new GUIContent("Strobe Sweep"), new GUIContent("Show (Strobe > Red > Neon > Sweep)"), new GUIContent("One Bar At A Time"),
    };
    private static readonly int[] ScreenValues = { 5, 4, 0, 1, 6 };
    private static readonly GUIContent[] ScreenNames =
    {
        new GUIContent("Waves"), new GUIContent("Plasma"), new GUIContent("Red / Blue"), new GUIContent("White"), new GUIContent("Black"),
    };
    private static readonly int[] ModeValues = { 0, 3 };
    private static readonly GUIContent[] ModeNames = { new GUIContent("Volume"), new GUIContent("LED Light Off") };

    private SerializedProperty P(string name)
    {
        return serializedObject.FindProperty(name);
    }

    public override bool RequiresConstantRepaint()
    {
        return Application.isPlaying;
    }

    public override void OnInspectorGUI()
    {
        var bars = (LedGiSampleBars)target;
        serializedObject.Update();
        bool rebake = false;

        int segments = bars.SegmentCount;
        Vector3Int res = bars.volumeResolution;
        int voxels = res.x * res.y * res.z;
        string reason = bars.compute == null ? "No compute shader" : bars.weights == null ? "No weights" : bars.bars.Count == 0 ? "No bars"
            : !bars.isActiveAndEnabled ? "Disabled" : !bars.WeightsMatch ? "Weights out of date" : "Not initialized";
        LedGiSampleInspectorUI.Title("LED Bar GI (experiment)", bars.Ready, reason);
        LedGiSampleInspectorUI.Stats(
            "<b>Bars</b>  " + bars.bars.Count + "   <b>Segments</b>  " + segments + " (" + bars.segmentsPerBar + " per bar)",
            "<b>Voxels</b>  " + voxels.ToString("N0") + " (" + res.x + " x " + res.y + " x " + res.z + ", cell "
                + LedGiSampleInspectorUI.CellSize(bars.volumeSize, res) + ")",
            "<b>Weights</b>  " + LedGiSampleInspectorUI.Megabytes((long)voxels * bars.TileCount * 8)
                + "   <b>Per update</b>  " + ((long)voxels * bars.TileCount).ToString("N0") + " weight reads"
                + (bars.screen ? "   <b>Screen</b>  " + bars.screenTilesX + " x " + bars.screenTilesY + " tiles" : ""));

        if (!bars.WeightsMatch)
        {
            EditorGUILayout.HelpBox("The bars, the segment count or the volume resolution changed since the weights were baked, so the light is off. "
                + "Re-bake the weights (not possible in play mode) or restore the baked settings.", MessageType.Warning);
            using (new EditorGUI.DisabledScope(Application.isPlaying))
            {
                if (GUILayout.Button(new GUIContent("Re-bake Weights", "Bake the weights and rebuild the tube mesh for the current settings.")))
                    rebake = true;
            }
        }

        if (LedGiSampleInspectorUI.Section("bars.pattern", "Pattern"))
        {
            SerializedProperty pattern = P("patternMode");
            pattern.intValue = EditorGUILayout.IntPopup(new GUIContent("Pattern", pattern.tooltip), pattern.intValue, PatternNames, PatternValues);
            if (pattern.intValue == 6 || pattern.intValue == 9)
                EditorGUILayout.PropertyField(P("strobeBrightness"), new GUIContent("Strobe Brightness", P("strobeBrightness").tooltip));
            if (pattern.intValue == 5 || pattern.intValue == 9)
                EditorGUILayout.PropertyField(P("sweepSeconds"), new GUIContent("Sweep Seconds", P("sweepSeconds").tooltip));
            EditorGUILayout.PropertyField(P("patternTime"), new GUIContent("Time", P("patternTime").tooltip));
            EditorGUILayout.PropertyField(P("animate"), new GUIContent("Animate In Play Mode", P("animate").tooltip));
        }

        if (bars.screen && LedGiSampleInspectorUI.Section("bars.screen", "Screen"))
        {
            SerializedProperty sp = P("screenPattern");
            sp.intValue = EditorGUILayout.IntPopup(new GUIContent("Test Pattern", sp.tooltip), sp.intValue, ScreenNames, ScreenValues);
            EditorGUILayout.PropertyField(P("screenIntensity"), new GUIContent("Intensity", P("screenIntensity").tooltip));
        }

        if (LedGiSampleInspectorUI.Section("bars.lighting", "Lighting"))
        {
            SerializedProperty mode = P("debugMode");
            mode.intValue = EditorGUILayout.IntPopup(new GUIContent("Receiver Mode", mode.tooltip), mode.intValue, ModeNames, ModeValues);
            EditorGUILayout.PropertyField(P("intensity"));
            EditorGUILayout.PropertyField(P("normalBias"));
        }

        if (LedGiSampleInspectorUI.Section("bars.setup", "Setup (baked layout)", false))
        {
            if (Application.isPlaying)
                EditorGUILayout.HelpBox("These settings are baked into the weights. Exit play mode to change them.", MessageType.Info);
            using (new EditorGUI.DisabledScope(Application.isPlaying))
            {
                EditorGUILayout.PropertyField(P("addToStage"));
                EditorGUILayout.PropertyField(P("surfaceInsetCells"));
                EditorGUILayout.PropertyField(P("segmentsPerBar"));
                EditorGUILayout.PropertyField(P("barRadius"));
                EditorGUILayout.PropertyField(P("volumeMin"));
                EditorGUILayout.PropertyField(P("volumeSize"));
                EditorGUILayout.PropertyField(P("volumeResolution"));
                EditorGUILayout.PropertyField(P("bars"), true);
                EditorGUILayout.PropertyField(P("screen"));
                if (bars.screen)
                {
                    EditorGUILayout.PropertyField(P("screenOrigin"));
                    EditorGUILayout.PropertyField(P("screenAxisX"));
                    EditorGUILayout.PropertyField(P("screenAxisY"));
                    EditorGUILayout.PropertyField(P("screenNormal"));
                    EditorGUILayout.PropertyField(P("screenTilesX"));
                    EditorGUILayout.PropertyField(P("screenTilesY"));
                }
                EditorGUILayout.PropertyField(P("compute"));
                EditorGUILayout.PropertyField(P("weights"));
                if (GUILayout.Button(new GUIContent("Re-bake Weights", "Bake the weights and rebuild the tube mesh for the current settings.")))
                    rebake = true;
            }
        }

        if (LedGiSampleInspectorUI.Section("bars.gizmos", "Gizmos", false))
        {
            LedGiSampleInspectorUI.GizmoSection(P("gizmos"), res, false, true);
            if (GUILayout.Button("Frame Volume In Scene View"))
                LedGiSampleInspectorUI.FrameBounds(bars.volumeMin, bars.volumeSize);
        }

        if (serializedObject.ApplyModifiedProperties())
        {
            bars.UpdateNow();
            SceneView.RepaintAll();
        }

        if (rebake && !Application.isPlaying)
        {
            EditorUtility.DisplayProgressBar("LED Bar GI", "Baking weights...", 0.5f);
            try
            {
                Undo.RecordObject(bars, "Re-bake LED Bars");
                Debug.Log("LED Bar GI: " + LedGiSampleBuilder.RebakeBars(bars), bars);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(bars.gameObject.scene);
            SceneView.RepaintAll();
            GUIUtility.ExitGUI();
        }
    }
}
