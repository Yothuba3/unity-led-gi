using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>Inspector of LedGiBars. Same layout as the LedGiStage inspector (see LedGiInspectorUI).</summary>
[CustomEditor(typeof(LedGiBars))]
public sealed class LedGiBarsEditor : Editor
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
        var bars = (LedGiBars)target;
        serializedObject.Update();
        bool rebake = false;

        int barCount = bars.bars.Count;
        int tiles = bars.TileCount;
        Vector3Int res = bars.VoxelResolution;
        int voxels = res.x * res.y * res.z;
        string reason = bars.compute == null ? "No compute shader" : bars.weights == null ? "No weights" : barCount == 0 ? "No bars"
            : !bars.isActiveAndEnabled ? "Disabled" : !bars.WeightsMatch ? "Weights out of date" : "Not initialized";
        LedGiInspectorUI.Title("LED Bar GI", bars.Ready, reason);

        var stats = new List<string>
        {
            "<b>Bars</b>  " + barCount + "   <b>Segments</b>  " + bars.SegmentCount + " (" + bars.segmentsPerBar + " per bar)",
            LedGiInspectorUI.VoxelStat(bars.volumeSize, res),
            LedGiInspectorUI.WeightStat(bars.weights, voxels, tiles),
        };
        if (bars.screen)
            stats.Add("<b>Screen</b>  " + bars.screenTilesX + " x " + bars.screenTilesY + " tiles");
        LedGiInspectorUI.Stats(stats.ToArray());

        bool assigned = LedGiInspectorUI.ComputeWarning(P("compute"));
        string problem = LedGiInspectorUI.ValidateWeights(bars.weights, tiles, voxels, bars.weightColumns);
        if (problem != null && LedGiInspectorUI.Warning(problem, LedGiInspectorUI.RebakeLabel, LedGiInspectorUI.RebakeTip, !Application.isPlaying))
            rebake = true;
        if (problem == null && !bars.GridMatchesBake
            && LedGiInspectorUI.Warning("The voxel layout of the stage has changed since the weights were baked, so the light of the bars is computed for the old voxel positions. Re-bake the weights.",
                LedGiInspectorUI.RebakeLabel, LedGiInspectorUI.RebakeTip, !Application.isPlaying))
            rebake = true;
        int zeroBars = 0;
        foreach (LedGiBars.Bar bar in bars.bars)
        {
            if (LedGiInspectorUI.IsZero(bar.end - bar.start))
                zeroBars++;
        }
        if (zeroBars > 0)
            LedGiInspectorUI.Warning(zeroBars + (zeroBars == 1 ? " bar has" : " bars have") + " the same start and end point, so it gives no light. Set Start and End in Setup.");
        if (bars.screen && (LedGiInspectorUI.IsZero(bars.screenAxisX) || LedGiInspectorUI.IsZero(bars.screenAxisY) || LedGiInspectorUI.IsZero(bars.screenNormal)))
            LedGiInspectorUI.Warning("The screen has a zero-length edge or normal, so it gives no light. Set Axis X, Axis Y and Normal in Setup.");

        LedGiStage own = bars.Stage;
        if (bars.Ready && own != null && own != LedGiStage.MainStage && own.isActiveAndEnabled && LedGiStage.LitStages.Count > 1 && !bars.FitsStage)
            LedGiInspectorUI.Warning("The bars give no light: they belong to the stage \"" + own.name + "\", which is not the main stage, and their volume differs from the stage's. Set Min, Size and Resolution (Setup) to the stage's values and bake again.");

        if (LedGiInspectorUI.Section("bars.pattern", "Pattern"))
        {
            SerializedProperty pattern = P("patternMode");
            LedGiInspectorUI.Popup(pattern, "Pattern", PatternNames, PatternValues);
            if (pattern.intValue == 6 || pattern.intValue == 9)
                LedGiInspectorUI.Field(P("strobeBrightness"));
            if (pattern.intValue == 5 || pattern.intValue == 9)
                LedGiInspectorUI.Field(P("sweepSeconds"));
            LedGiInspectorUI.Field(P("patternTime"), "Time");
            LedGiInspectorUI.Field(P("animate"), "Animate In Play Mode");
            if (bars.screen)
            {
                LedGiInspectorUI.Group("Screen");
                LedGiInspectorUI.Popup(P("screenPattern"), "Pattern", ScreenNames, ScreenValues);
            }
        }

        if (LedGiInspectorUI.Section("bars.lighting", "Lighting"))
        {
            LedGiInspectorUI.Popup(P("debugMode"), "Receiver Mode", ModeNames, ModeValues);
            LedGiInspectorUI.Field(P("intensity"));
            if (bars.screen)
                LedGiInspectorUI.Field(P("screenIntensity"));
            LedGiInspectorUI.Field(P("normalBias"));
        }

        if (LedGiInspectorUI.Section("bars.setup", "Setup (baked layout)", false))
        {
            LedGiInspectorUI.SetupHeader();
            using (new EditorGUI.DisabledScope(Application.isPlaying))
            {
                LedGiInspectorUI.Group("Assets");
                LedGiInspectorUI.Field(P("compute"));
                LedGiInspectorUI.Field(P("weights"));
                using (new EditorGUI.DisabledScope(true)) // chosen by the bake for the bars
                    LedGiInspectorUI.Field(P("weightColumns"));

                LedGiInspectorUI.Group("Volume");
                LedGiInspectorUI.Field(P("volumeMin"), "Min");
                LedGiInspectorUI.Field(P("volumeSize"), "Size");
                LedGiInspectorUI.Field(P("volumeResolution"), "Resolution");
                LedGiInspectorUI.Field(P("surfaceInsetCells"));
                LedGiInspectorUI.Field(P("addToStage"));

                LedGiInspectorUI.Group("Bars");
                LedGiInspectorUI.Field(P("segmentsPerBar"));
                LedGiInspectorUI.Field(P("barRadius"));
                LedGiInspectorUI.Field(P("bars"));

                LedGiInspectorUI.Group("Screen");
                LedGiInspectorUI.Field(P("screen"), "Enabled");
                using (new EditorGUI.DisabledScope(!P("screen").boolValue))
                {
                    LedGiInspectorUI.Field(P("screenTilesX"), "Tiles X");
                    LedGiInspectorUI.Field(P("screenTilesY"), "Tiles Y");
                    LedGiInspectorUI.Field(P("screenOrigin"), "Origin");
                    LedGiInspectorUI.Field(P("screenAxisX"), "Axis X");
                    LedGiInspectorUI.Field(P("screenAxisY"), "Axis Y");
                    LedGiInspectorUI.Field(P("screenNormal"), "Normal");
                }
            }
        }

        if (LedGiInspectorUI.Section("bars.gizmos", "Gizmos", false))
            LedGiInspectorUI.GizmoSection(P("gizmos"), res, false, true);

        bool changed = serializedObject.ApplyModifiedProperties();

        LedGiInspectorUI.Actions(out bool rebakeButton, out bool rebuild, bars.volumeMin, bars.volumeSize);
        rebake |= rebakeButton;
        rebuild |= assigned;

        if (rebuild && bars.isActiveAndEnabled)
            bars.Rebuild();
        else if (changed && bars.isActiveAndEnabled)
            bars.UpdateNow();
        if (rebuild || changed)
            SceneView.RepaintAll();

        if (rebake)
        {
            EditorApplication.delayCall += () => LedGiInspectorUI.Rebake(bars, false);
            GUIUtility.ExitGUI();
        }
    }
}
