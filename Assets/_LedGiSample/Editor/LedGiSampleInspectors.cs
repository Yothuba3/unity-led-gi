using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>Shared drawing helpers for the LED GI sample inspectors.</summary>
internal static class LedGiSampleInspectorUI
{
    private static GUIStyle titleStyle;
    private static GUIStyle statStyle;
    private static GUIStyle badgeStyle;

    public static readonly int[] StagePatternValues = { 0, 1, 2, 3, 4, 5, 6 };
    public static readonly GUIContent[] PatternNames =
    {
        new GUIContent("Red / Blue Split"), new GUIContent("White"), new GUIContent("Single Pixel"), new GUIContent("Sparse Dots"),
        new GUIContent("Color Plasma"), new GUIContent("Waves + Flash"),
        new GUIContent("Show Reel", "Five scenes of 4 seconds in a loop, on black and in cool colors: scan line, wipe to black, falling line, panel chase, swell."),
    };

    public static void Title(string title, bool ready, string notReadyReason)
    {
        if (titleStyle == null)
        {
            titleStyle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 13 };
            badgeStyle = new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleRight };
            statStyle = new GUIStyle(EditorStyles.miniLabel) { wordWrap = true, richText = true };
        }
        EditorGUILayout.Space(2f);
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Label(title, titleStyle);
            GUILayout.FlexibleSpace();
            Color prev = GUI.contentColor;
            GUI.contentColor = ready ? new Color(0.45f, 0.9f, 0.5f) : new Color(1f, 0.6f, 0.3f);
            GUILayout.Label(ready ? "\u25CF Running" : "\u25CF " + notReadyReason, badgeStyle);
            GUI.contentColor = prev;
        }
    }

    public static void Stats(params string[] lines)
    {
        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            foreach (string line in lines)
                GUILayout.Label(line, statStyle);
        }
    }

    public static bool Section(string key, string title, bool defaultOpen = true)
    {
        string k = "LedGiSample.Section." + key;
        bool open = SessionState.GetBool(k, defaultOpen);
        EditorGUILayout.Space(2f);
        bool now = EditorGUILayout.BeginFoldoutHeaderGroup(open, title);
        EditorGUILayout.EndFoldoutHeaderGroup();
        if (now != open)
            SessionState.SetBool(k, now);
        return now;
    }

    public static string Megabytes(long bytes)
    {
        return (bytes / (1024f * 1024f)).ToString("0.0") + " MB";
    }

    public static string CellSize(Vector3 size, Vector3Int res)
    {
        if (res.x <= 0 || res.y <= 0 || res.z <= 0)
            return "-";
        return (size.x / res.x).ToString("0.00") + " x " + (size.y / res.y).ToString("0.00") + " x " + (size.z / res.z).ToString("0.00") + " m";
    }

    /// <summary>Checks that the baked weights texture matches the current tile and voxel counts.</summary>
    /// <summary>Re-bakes the weights of a LedGiSampleStage or a LedGiSampleVolume, with a progress bar.</summary>
    public static void Rebake(MonoBehaviour component, bool syncPanels)
    {
        if (component == null)
            return;
        if (Application.isPlaying)
        {
            EditorUtility.DisplayDialog("LED Panel GI", "Exit play mode before baking the weights.", "OK");
            return;
        }
        EditorUtility.DisplayProgressBar("LED Panel GI", "Baking weights...", 0.5f);
        try
        {
            string info;
            if (component is LedGiSampleStage stage)
            {
                if (syncPanels)
                {
                    Undo.RecordObject(stage, "Sync LED Panels");
                    stage.SyncPanelsFromRenderers();
                }
                info = LedGiSampleBuilder.Rebake(stage);
            }
            else
                info = LedGiSampleBuilder.Rebake((LedGiSampleVolume)component);
            Debug.Log("LED Panel GI: " + info, component);
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(component.gameObject.scene);
        SceneView.RepaintAll();
    }

    public static string ValidateWeights(Texture2D weights, int tiles, int voxels, int columns)
    {
        if (weights == null)
            return "No weights texture assigned. Bake the weights first.";
        columns = Mathf.Max(columns, 1);
        int rows = (voxels + columns - 1) / columns;
        if (weights.width != tiles * columns || weights.height != rows)
            return "The weights texture is " + weights.width + " x " + weights.height + " but the current settings need "
                + (tiles * columns) + " x " + rows + " (tiles x columns, voxel rows). Re-bake the weights or restore the settings they were baked with.";
        return null;
    }

    public static void GizmoSection(SerializedProperty gizmos, Vector3Int resolution, bool hasShadows, bool bars = false)
    {
        EditorGUILayout.PropertyField(gizmos.FindPropertyRelative("onlyWhenSelected"));
        EditorGUILayout.Space(2f);
        EditorGUILayout.LabelField("Volume", EditorStyles.miniBoldLabel);
        EditorGUILayout.PropertyField(gizmos.FindPropertyRelative("volumeBounds"), new GUIContent("Bounds", gizmos.FindPropertyRelative("volumeBounds").tooltip));
        SerializedProperty voxels = gizmos.FindPropertyRelative("voxels");
        EditorGUILayout.PropertyField(voxels);
        if (voxels.enumValueIndex != (int)LedGiSampleGizmoSettings.VoxelMode.Off)
        {
            using (new EditorGUI.IndentLevelScope())
            {
                if (voxels.enumValueIndex == (int)LedGiSampleGizmoSettings.VoxelMode.Slice)
                {
                    SerializedProperty axis = gizmos.FindPropertyRelative("sliceAxis");
                    EditorGUILayout.PropertyField(axis);
                    SerializedProperty index = gizmos.FindPropertyRelative("sliceIndex");
                    int max = Mathf.Max(resolution[Mathf.Clamp(axis.enumValueIndex, 0, 2)] - 1, 0);
                    index.intValue = EditorGUILayout.IntSlider(new GUIContent("Slice Index", index.tooltip), Mathf.Min(index.intValue, max), 0, max);
                }
                else if (resolution.x * resolution.y * resolution.z > 30000)
                    EditorGUILayout.HelpBox("Drawing every voxel of a large volume slows the Scene view down. Use Slice instead.", MessageType.Warning);
                EditorGUILayout.PropertyField(gizmos.FindPropertyRelative("voxelSize"), new GUIContent("Marker Size", gizmos.FindPropertyRelative("voxelSize").tooltip));
                EditorGUILayout.PropertyField(gizmos.FindPropertyRelative("voxelIrradiance"), new GUIContent("Show Irradiance", gizmos.FindPropertyRelative("voxelIrradiance").tooltip));
            }
        }
        EditorGUILayout.Space(2f);
        EditorGUILayout.LabelField(bars ? "Bars" : "Panels", EditorStyles.miniBoldLabel);
        EditorGUILayout.PropertyField(gizmos.FindPropertyRelative("panelOutline"), new GUIContent("Outline", gizmos.FindPropertyRelative("panelOutline").tooltip));
        if (!bars)
            EditorGUILayout.PropertyField(gizmos.FindPropertyRelative("panelNormal"), new GUIContent("Normal", gizmos.FindPropertyRelative("panelNormal").tooltip));
        EditorGUILayout.PropertyField(gizmos.FindPropertyRelative("tileGrid"));
        EditorGUILayout.PropertyField(gizmos.FindPropertyRelative("tileColors"));
        if (hasShadows)
            EditorGUILayout.PropertyField(gizmos.FindPropertyRelative("shadowFrustum"));
        EditorGUILayout.Space(2f);
        EditorGUILayout.PropertyField(gizmos.FindPropertyRelative("exposure"), new GUIContent("Color Exposure", gizmos.FindPropertyRelative("exposure").tooltip));
    }

    public static void FrameBounds(Vector3 min, Vector3 size)
    {
        SceneView view = SceneView.lastActiveSceneView;
        if (view != null)
            view.Frame(new Bounds(min + size * 0.5f, size), false);
    }
}

[CustomEditor(typeof(LedGiSampleStage))]
public sealed class LedGiSampleStageEditor : Editor
{
    private static readonly int[] ModeValues = { 7, 8 };
    private static readonly GUIContent[] ModeNames =
    {
        new GUIContent("Per-Panel Volumes + Screen-Space Shadow Mask"),
        new GUIContent("Merged Volume + Screen-Space Shadow Ratio"),
    };
    private static readonly int[] ShadowSizes = { 512, 1024, 2048, 4096 };
    private static readonly GUIContent[] ShadowSizeNames =
    {
        new GUIContent("512"), new GUIContent("1024"), new GUIContent("2048"), new GUIContent("4096"),
    };

    private SerializedProperty P(string name)
    {
        return serializedObject.FindProperty(name);
    }

    public override void OnInspectorGUI()
    {
        var stage = (LedGiSampleStage)target;
        serializedObject.Update();
        bool rebuild = false;
        int rebake = 0; // 1: bake the stored layout, 2: copy the layout from the panel renderers first

        int panelCount = stage.panels.Count;
        int tiles = stage.tilesX * stage.tilesY * panelCount;
        Vector3Int res = stage.volumeResolution;
        int voxels = res.x * res.y * res.z;
        string reason = stage.compute == null ? "No compute shader" : stage.weights == null ? "No weights" : panelCount == 0 ? "No panels"
            : !stage.isActiveAndEnabled ? "Disabled" : "Not initialized";
        LedGiSampleInspectorUI.Title("LED Panel GI", stage.Ready, reason);

        var stats = new List<string>
        {
            "<b>Panels</b>  " + panelCount + "   <b>Tiles</b>  " + tiles + " (" + stage.tilesX + " x " + stage.tilesY + " per panel)",
            "<b>Voxels</b>  " + voxels.ToString("N0") + " (" + res.x + " x " + res.y + " x " + res.z + ", cell "
                + LedGiSampleInspectorUI.CellSize(stage.volumeSize, res) + ")" + (stage.shadowed ? "  x " + panelCount + " volumes" : ""),
        };
        if (stage.weights != null)
            stats.Add("<b>Weights</b>  " + stage.weights.width + " x " + stage.weights.height + "  "
                + LedGiSampleInspectorUI.Megabytes(UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(stage.weights))
                + "   <b>Per update</b>  " + ((long)voxels * tiles).ToString("N0") + " weight reads");
        if (stage.shadowed)
            stats.Add("<b>Shadow maps</b>  " + panelCount + " x " + stage.shadowResolution + "\u00B2" + (stage.renderShadowMaps ? " (rendered every update)" : " (not updated)"));
        LedGiSampleInspectorUI.Stats(stats.ToArray());

        string problem = LedGiSampleInspectorUI.ValidateWeights(stage.weights, tiles, voxels, stage.weightColumns);
        if (problem != null)
            EditorGUILayout.HelpBox(problem, MessageType.Warning);
        if (panelCount > 4)
            EditorGUILayout.HelpBox("Shadow maps and per-panel brightness support up to 4 panels.", MessageType.Warning);
        if (!stage.PanelsMatchRenderers())
        {
            EditorGUILayout.HelpBox("A panel renderer has been moved, rotated or scaled. The light and the shadows still use the baked layout until the weights are re-baked.", MessageType.Warning);
            if (GUILayout.Button(new GUIContent("Sync Panels And Re-bake", "Copy the layout from the panel renderers, then bake the weights again.")))
                rebake = 2;
        }

        if (LedGiSampleInspectorUI.Section("stage.pattern", "Test Pattern"))
        {
            SerializedProperty pattern = P("patternMode");
            pattern.intValue = EditorGUILayout.IntPopup(new GUIContent("Pattern", pattern.tooltip), pattern.intValue,
                LedGiSampleInspectorUI.PatternNames, LedGiSampleInspectorUI.StagePatternValues);
            EditorGUILayout.PropertyField(P("patternTime"), new GUIContent("Time", P("patternTime").tooltip));
            EditorGUILayout.PropertyField(P("animate"), new GUIContent("Animate In Play Mode", P("animate").tooltip));
            // panels 0 to 3 are kept in panelGain, panels 4 to 7 in panelGainHigh
            for (int first = 0; first < Mathf.Min(panelCount, 8); first += 4)
            {
                SerializedProperty gain = P(first == 0 ? "panelGain" : "panelGainHigh");
                Vector4 g = gain.vector4Value;
                for (int i = first; i < Mathf.Min(panelCount, first + 4); i++)
                    g[i - first] = EditorGUILayout.Slider(new GUIContent("Panel " + i + " Brightness", gain.tooltip), g[i - first], 0f, 1f);
                gain.vector4Value = g;
            }
        }

        if (LedGiSampleInspectorUI.Section("stage.lighting", "Lighting"))
        {
            SerializedProperty mode = P("debugMode");
            mode.intValue = EditorGUILayout.IntPopup(new GUIContent("Receiver Mode", mode.tooltip), mode.intValue, ModeNames, ModeValues);
            if (!P("autoShadowMask").boolValue)
                EditorGUILayout.HelpBox("Auto Shadow Mask is off, so the mask must be rendered by calling LedGiSampleStage.RenderShadowMask before each camera.", MessageType.Info);
            EditorGUILayout.PropertyField(P("intensity"));
            EditorGUILayout.PropertyField(P("normalBias"));
            EditorGUILayout.PropertyField(P("smoothVolume"));
        }

        if (LedGiSampleInspectorUI.Section("stage.shadows", "Shadows"))
        {
            EditorGUI.BeginChangeCheck();
            EditorGUILayout.PropertyField(P("shadowed"), new GUIContent("Per-Panel Volumes", P("shadowed").tooltip));
            using (new EditorGUI.DisabledScope(!P("shadowed").boolValue))
            {
                SerializedProperty size = P("shadowResolution");
                size.intValue = EditorGUILayout.IntPopup(new GUIContent("Resolution", size.tooltip), size.intValue, ShadowSizeNames, ShadowSizes);
                rebuild |= EditorGUI.EndChangeCheck();
                EditorGUILayout.PropertyField(P("renderShadowMaps"), new GUIContent("Update Every Frame", P("renderShadowMaps").tooltip));
                EditorGUILayout.PropertyField(P("skinnedCasters"), new GUIContent("Skinned Mesh Casters", P("skinnedCasters").tooltip));
                EditorGUILayout.Slider(P("shadowFov"), 60f, 175f, new GUIContent("Field Of View", P("shadowFov").tooltip));
                EditorGUILayout.PropertyField(P("shadowPullBack"), new GUIContent("Pull Back", P("shadowPullBack").tooltip));
                EditorGUILayout.PropertyField(P("lightSize"), new GUIContent("Light Size", P("lightSize").tooltip));
                EditorGUILayout.PropertyField(P("shadowBias"), new GUIContent("Depth Bias", P("shadowBias").tooltip));
                EditorGUILayout.PropertyField(P("shadowNormalOffset"), new GUIContent("Normal Offset", P("shadowNormalOffset").tooltip));
                EditorGUILayout.IntSlider(P("searchTaps"), 1, 32, new GUIContent("Blocker Search Samples", P("searchTaps").tooltip));
                EditorGUILayout.IntSlider(P("filterTaps"), 1, 64, new GUIContent("Filter Samples", P("filterTaps").tooltip));
                EditorGUILayout.PropertyField(P("shadowSkipThreshold"), new GUIContent("Skip Below Brightness", P("shadowSkipThreshold").tooltip));
                EditorGUILayout.PropertyField(P("shadowFlipY"), new GUIContent("Flip Y", P("shadowFlipY").tooltip));
                EditorGUILayout.Space(2f);
                EditorGUILayout.LabelField("Screen-Space Mask", EditorStyles.miniBoldLabel);
                EditorGUILayout.PropertyField(P("autoShadowMask"), new GUIContent("Auto Render", P("autoShadowMask").tooltip));
                EditorGUILayout.IntSlider(P("shadowMaskDownscale"), 1, 4, new GUIContent("Downscale", P("shadowMaskDownscale").tooltip));
                EditorGUILayout.PropertyField(P("shadowMaskBlurRounds"), new GUIContent("Blur Rounds", P("shadowMaskBlurRounds").tooltip));
                EditorGUILayout.PropertyField(P("shadowMaskFlipY"), new GUIContent("Flip Y", P("shadowMaskFlipY").tooltip));
            }
        }

        if (LedGiSampleInspectorUI.Section("stage.fog", "Fog"))
        {
            EditorGUILayout.PropertyField(P("fog"), new GUIContent("Enabled", P("fog").tooltip));
            if (P("fog").boolValue && !P("shadowed").boolValue)
                EditorGUILayout.HelpBox("The fog needs per-panel volumes. Enable Shadows > Per-Panel Volumes.", MessageType.Warning);
            EditorGUILayout.PropertyField(P("fogDensity"), new GUIContent("Density", P("fogDensity").tooltip));
            EditorGUILayout.PropertyField(P("fogAttenuatesLight"), new GUIContent("Dim Light With Distance", P("fogAttenuatesLight").tooltip));
            EditorGUILayout.PropertyField(P("fogMaxDistance"), new GUIContent("Max Distance", P("fogMaxDistance").tooltip));
            EditorGUILayout.PropertyField(P("fogRegularLights"), new GUIContent("Point And Spot Lights", P("fogRegularLights").tooltip));
            using (new EditorGUI.DisabledScope(!P("fogRegularLights").boolValue))
            {
                EditorGUILayout.PropertyField(P("fogRegularLightIntensity"), new GUIContent("Light Brightness", P("fogRegularLightIntensity").tooltip));
                EditorGUILayout.PropertyField(P("fogSharpSpotBeams"), new GUIContent("Sharp Spot Beams", P("fogSharpSpotBeams").tooltip));
                using (new EditorGUI.DisabledScope(!P("fogSharpSpotBeams").boolValue))
                {
                    EditorGUI.indentLevel++;
                    EditorGUILayout.PropertyField(P("fogBeamShadows"), new GUIContent("Beam Shadows", P("fogBeamShadows").tooltip));
                    using (new EditorGUI.DisabledScope(!P("fogBeamShadows").boolValue))
                        EditorGUILayout.IntSlider(P("fogBeamShadowDownscale"), 1, 4, new GUIContent("Shadow Downscale", P("fogBeamShadowDownscale").tooltip));
                    EditorGUILayout.PropertyField(P("fogBeamCookies"), new GUIContent("Beam Cookies", P("fogBeamCookies").tooltip));
                    EditorGUILayout.IntSlider(P("fogBeamReferenceSteps"), 0, 128, new GUIContent("Reference Ray March", P("fogBeamReferenceSteps").tooltip));
                    EditorGUI.indentLevel--;
                }
            }
            EditorGUILayout.PropertyField(P("fogFroxelResolution"), new GUIContent("Grid Size", P("fogFroxelResolution").tooltip));
        }

        if (LedGiSampleInspectorUI.Section("stage.setup", "Setup (baked layout)", false))
        {
            EditorGUILayout.HelpBox("These values describe the layout the weights were baked for. Changing the resolution, the tile counts or the panels requires a re-bake.", MessageType.None);
            EditorGUI.BeginChangeCheck();
            EditorGUILayout.PropertyField(P("compute"));
            EditorGUILayout.PropertyField(P("weights"));
            EditorGUILayout.PropertyField(P("weightColumns"));
            EditorGUILayout.Space(4f);
            EditorGUILayout.PropertyField(P("volumeMin"), new GUIContent("Volume Min", P("volumeMin").tooltip));
            EditorGUILayout.PropertyField(P("volumeSize"), new GUIContent("Volume Size", P("volumeSize").tooltip));
            EditorGUILayout.PropertyField(P("volumeResolution"), new GUIContent("Volume Resolution", P("volumeResolution").tooltip));
            EditorGUILayout.Space(4f);
            EditorGUILayout.PropertyField(P("tilesX"), new GUIContent("Tiles X", P("tilesX").tooltip));
            EditorGUILayout.PropertyField(P("tilesY"), new GUIContent("Tiles Y", P("tilesY").tooltip));
            EditorGUILayout.PropertyField(P("panels"), true);
            rebuild |= EditorGUI.EndChangeCheck();
            EditorGUILayout.Space(2f);
            if (GUILayout.Button(new GUIContent("Re-bake Weights", "Bake the weights again for the layout above and overwrite the weights asset.")))
                rebake = 1;
        }

        if (LedGiSampleInspectorUI.Section("stage.gizmos", "Gizmos"))
            LedGiSampleInspectorUI.GizmoSection(P("gizmos"), res, stage.shadowed);

        bool changed = serializedObject.ApplyModifiedProperties();

        EditorGUILayout.Space(6f);
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button(new GUIContent("Rebuild Resources", "Release and re-create the render textures and buffers.")))
                rebuild = true;
            if (GUILayout.Button(new GUIContent("Frame Volume", "Frame the irradiance volume in the Scene view.")))
                LedGiSampleInspectorUI.FrameBounds(stage.volumeMin, stage.volumeSize);
        }

        if (rebuild && stage.isActiveAndEnabled)
            stage.Rebuild();
        else if (changed && stage.isActiveAndEnabled)
            stage.UpdateNow();
        if (rebuild || changed)
            SceneView.RepaintAll();

        if (rebake != 0)
        {
            bool sync = rebake == 2;
            EditorApplication.delayCall += () => LedGiSampleInspectorUI.Rebake(stage, sync);
            GUIUtility.ExitGUI();
        }
    }
}

[CustomEditor(typeof(LedGiSampleVolume))]
public sealed class LedGiSampleVolumeEditor : Editor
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
        var vol = (LedGiSampleVolume)target;
        serializedObject.Update();
        bool rebuild = false;

        int tiles = vol.tilesX * vol.tilesY;
        Vector3Int res = vol.volumeResolution;
        int voxels = res.x * res.y * res.z;
        string reason = vol.compute == null ? "No compute shader" : vol.weights == null ? "No weights" : !vol.isActiveAndEnabled ? "Disabled" : "Not initialized";
        LedGiSampleInspectorUI.Title("LED Panel GI (single panel)", vol.Ready, reason);

        var stats = new List<string>
        {
            "<b>Tiles</b>  " + tiles + " (" + vol.tilesX + " x " + vol.tilesY + ")",
            "<b>Voxels</b>  " + voxels.ToString("N0") + " (" + res.x + " x " + res.y + " x " + res.z + ", cell "
                + LedGiSampleInspectorUI.CellSize(vol.volumeSize, res) + ")",
        };
        if (vol.weights != null)
            stats.Add("<b>Weights</b>  " + vol.weights.width + " x " + vol.weights.height + "  "
                + LedGiSampleInspectorUI.Megabytes(UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(vol.weights))
                + "   <b>Per update</b>  " + ((long)voxels * tiles).ToString("N0") + " weight reads");
        LedGiSampleInspectorUI.Stats(stats.ToArray());

        string problem = LedGiSampleInspectorUI.ValidateWeights(vol.weights, tiles, voxels, vol.weightColumns);
        if (problem != null)
            EditorGUILayout.HelpBox(problem, MessageType.Warning);

        if (LedGiSampleInspectorUI.Section("volume.pattern", "Test Pattern"))
        {
            SerializedProperty pattern = P("patternMode");
            pattern.intValue = EditorGUILayout.IntPopup(new GUIContent("Pattern", pattern.tooltip), pattern.intValue,
                LedGiSampleInspectorUI.PatternNames, LedGiSampleInspectorUI.StagePatternValues);
            if (pattern.intValue == 2)
                EditorGUILayout.PropertyField(P("litPixel"), new GUIContent("Lit Pixel", P("litPixel").tooltip));
            if (pattern.intValue == 3)
                EditorGUILayout.PropertyField(P("starDensity"), new GUIContent("Dot Density", P("starDensity").tooltip));
            EditorGUILayout.PropertyField(P("patternTime"), new GUIContent("Time", P("patternTime").tooltip));
            EditorGUILayout.PropertyField(P("animate"), new GUIContent("Animate In Play Mode", P("animate").tooltip));
        }

        if (LedGiSampleInspectorUI.Section("volume.lighting", "Lighting"))
        {
            SerializedProperty mode = P("debugMode");
            EditorGUILayout.HelpBox("Legacy component, kept as a memo. The shaders no longer have its receiver modes (see Legacy/LedGiSampleLegacyModes.hlsl), so it does not light the scene. Use LedGiSampleStage instead.", MessageType.Warning);
            EditorGUILayout.PropertyField(mode);
            EditorGUILayout.PropertyField(P("intensity"));
            EditorGUILayout.PropertyField(P("normalBias"));
        }

        if (LedGiSampleInspectorUI.Section("volume.setup", "Setup (baked layout)", false))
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

        if (LedGiSampleInspectorUI.Section("volume.gizmos", "Gizmos"))
            LedGiSampleInspectorUI.GizmoSection(P("gizmos"), res, false);

        bool changed = serializedObject.ApplyModifiedProperties();

        EditorGUILayout.Space(6f);
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button(new GUIContent("Rebuild Resources", "Release and re-create the render textures and buffers.")))
                rebuild = true;
            if (GUILayout.Button(new GUIContent("Frame Volume", "Frame the irradiance volume in the Scene view.")))
                LedGiSampleInspectorUI.FrameBounds(vol.volumeMin, vol.volumeSize);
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
            EditorApplication.delayCall += () => LedGiSampleInspectorUI.Rebake(vol, false);
            GUIUtility.ExitGUI();
        }
    }
}
