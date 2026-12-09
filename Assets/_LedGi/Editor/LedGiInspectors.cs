using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>Shared drawing helpers for the LED GI inspectors, so that every component has the same layout.</summary>
/// <remarks>
/// Layout of an inspector, top to bottom: title with a status badge, statistics, warnings (each with the button that fixes it),
/// sections (Pattern, Lighting, ..., Setup, Gizmos), then one row of actions (Re-bake Weights, Rebuild Resources, Frame Volume).
/// </remarks>
internal static class LedGiInspectorUI
{
    public const string RebakeLabel = "Re-bake Weights";
    public const string RebakeTip = "Bake the weights again for the layout in Setup and overwrite the weights asset. Not possible in play mode.";
    public const string SetupNote = "These values describe the layout the weights were baked for. Changing them requires a re-bake.";
    public const string SetupLockedNote = "These values are baked into the weights. Exit play mode to change them.";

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
            GUILayout.Label(ready ? "● Running" : "● " + notReadyReason, badgeStyle);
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

    public static string VoxelStat(Vector3 size, Vector3Int res, string suffix = "")
    {
        return "<b>Voxels</b>  " + ((long)res.x * res.y * res.z).ToString("N0") + " (" + res.x + " x " + res.y + " x " + res.z + ", cell "
            + CellSize(size, res) + ")" + suffix;
    }

    public static string WeightStat(Texture2D weights, long voxels, long tiles)
    {
        string size = weights == null ? "none"
            : weights.width + " x " + weights.height + "  " + Megabytes(UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(weights));
        return "<b>Weights</b>  " + size + "   <b>Per update</b>  " + (voxels * tiles).ToString("N0") + " weight reads";
    }

    public static bool Section(string key, string title, bool defaultOpen = true)
    {
        string k = "LedGi.Section." + key;
        bool open = SessionState.GetBool(k, defaultOpen);
        EditorGUILayout.Space(2f);
        bool now = EditorGUILayout.BeginFoldoutHeaderGroup(open, title);
        EditorGUILayout.EndFoldoutHeaderGroup();
        if (now != open)
            SessionState.SetBool(k, now);
        return now;
    }

    /// <summary>Small heading for a group of fields inside a section.</summary>
    public static void Group(string title)
    {
        EditorGUILayout.Space(4f);
        EditorGUILayout.LabelField(title, EditorStyles.miniBoldLabel);
    }

    /// <summary>A field with its tooltip. The range comes from the attributes on the field, so every inspector limits it the same way.</summary>
    public static void Field(SerializedProperty property, string label = null)
    {
        EditorGUILayout.PropertyField(property, new GUIContent(label ?? property.displayName, property.tooltip), true);
    }

    /// <summary>An integer field shown as a list of named choices.</summary>
    public static void Popup(SerializedProperty property, string label, GUIContent[] names, int[] values)
    {
        EditorGUI.BeginChangeCheck();
        int value = EditorGUILayout.IntPopup(new GUIContent(label, property.tooltip), property.intValue, names, values);
        if (EditorGUI.EndChangeCheck())
            property.intValue = value;
    }

    /// <summary>A warning with the button that fixes it. Returns true when the button was pressed.</summary>
    public static bool Warning(string message, string button = null, string buttonTip = null, bool enabled = true)
    {
        EditorGUILayout.HelpBox(message, MessageType.Warning);
        if (button == null)
            return false;
        using (new EditorGUI.DisabledScope(!enabled))
            return GUILayout.Button(new GUIContent(button, buttonTip));
    }

    /// <summary>Note at the top of the Setup section. The fields below it are locked in play mode.</summary>
    public static void SetupHeader()
    {
        EditorGUILayout.HelpBox(Application.isPlaying ? SetupLockedNote : SetupNote, Application.isPlaying ? MessageType.Info : MessageType.None);
    }

    /// <summary>The row of actions at the bottom of an inspector.</summary>
    public static void Actions(out bool rebake, out bool rebuild, Vector3 volumeMin, Vector3 volumeSize)
    {
        EditorGUILayout.Space(6f);
        using (new EditorGUILayout.HorizontalScope())
        {
            using (new EditorGUI.DisabledScope(Application.isPlaying))
                rebake = GUILayout.Button(new GUIContent(RebakeLabel, RebakeTip));
            rebuild = GUILayout.Button(new GUIContent("Rebuild Resources", "Release and re-create the render textures and buffers."));
            if (GUILayout.Button(new GUIContent("Frame Volume", "Frame the irradiance volume in the Scene view.")))
                FrameBounds(volumeMin, volumeSize);
        }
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

    public static bool IsZero(Vector3 v)
    {
        return v.sqrMagnitude < 1e-8f;
    }

    /// <summary>Re-bakes the weights of a LedGiStage, a LedGiBars or a LedGiVolume, with a progress bar.</summary>
    public static void Rebake(MonoBehaviour component, bool syncPanels)
    {
        if (component == null)
            return;
        if (Application.isPlaying)
        {
            EditorUtility.DisplayDialog("LED GI", "Exit play mode before baking the weights.", "OK");
            return;
        }
        EditorUtility.DisplayProgressBar("LED GI", "Baking weights...", 0.5f);
        try
        {
            string info;
            if (component is LedGiStage stage)
            {
                if (syncPanels)
                {
                    Undo.RecordObject(stage, "Sync LED Panels");
                    stage.SyncPanelsFromRenderers();
                }
                info = LedGiBuilder.Rebake(stage);
            }
            else if (component is LedGiBars bars)
            {
                Undo.RecordObject(bars, "Re-bake LED Bars");
                info = LedGiBuilder.RebakeBars(bars);
            }
            else
                info = LedGiBuilder.Rebake((LedGiVolume)component);
            Debug.Log("LED GI: " + info, component);
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(component.gameObject.scene);
        SceneView.RepaintAll();
    }

    /// <summary>Checks that the baked weights texture matches the current tile and voxel counts. Returns null when it does.</summary>
    public static string ValidateWeights(Texture2D weights, int tiles, int voxels, int columns)
    {
        if (weights == null)
            return "No weights texture assigned. Bake the weights first.";
        columns = Mathf.Max(columns, 1);
        int rows = (voxels + columns - 1) / columns;
        if (weights.width != tiles * columns || weights.height != rows)
            return "The weights texture is " + weights.width + " x " + weights.height + " but the current settings need "
                + (tiles * columns) + " x " + rows + ", so the light is not updated. Re-bake the weights or restore the settings they were baked with.";
        return null;
    }

    public static void GizmoSection(SerializedProperty gizmos, Vector3Int resolution, bool hasShadows, bool bars = false)
    {
        Field(gizmos.FindPropertyRelative("onlyWhenSelected"));
        Group("Volume");
        Field(gizmos.FindPropertyRelative("volumeBounds"), "Bounds");
        SerializedProperty voxels = gizmos.FindPropertyRelative("voxels");
        Field(voxels);
        if (voxels.enumValueIndex != (int)LedGiGizmoSettings.VoxelMode.Off)
        {
            using (new EditorGUI.IndentLevelScope())
            {
                if (voxels.enumValueIndex == (int)LedGiGizmoSettings.VoxelMode.Slice)
                {
                    SerializedProperty axis = gizmos.FindPropertyRelative("sliceAxis");
                    Field(axis);
                    SerializedProperty index = gizmos.FindPropertyRelative("sliceIndex");
                    int max = Mathf.Max(resolution[Mathf.Clamp(axis.enumValueIndex, 0, 2)] - 1, 0);
                    index.intValue = EditorGUILayout.IntSlider(new GUIContent("Slice Index", index.tooltip), Mathf.Clamp(index.intValue, 0, max), 0, max);
                }
                else if ((long)resolution.x * resolution.y * resolution.z > 30000)
                    EditorGUILayout.HelpBox("Drawing every voxel of a large volume slows the Scene view down. Use Slice instead.", MessageType.Warning);
                Field(gizmos.FindPropertyRelative("voxelSize"), "Marker Size");
                Field(gizmos.FindPropertyRelative("voxelIrradiance"), "Show Irradiance");
            }
        }
        Group(bars ? "Bars" : "Panels");
        Field(gizmos.FindPropertyRelative("panelOutline"), "Outline");
        if (!bars)
            Field(gizmos.FindPropertyRelative("panelNormal"), "Normal");
        Field(gizmos.FindPropertyRelative("tileGrid"));
        Field(gizmos.FindPropertyRelative("tileColors"));
        if (hasShadows)
            Field(gizmos.FindPropertyRelative("shadowFrustum"));
        EditorGUILayout.Space(2f);
        Field(gizmos.FindPropertyRelative("exposure"), "Color Exposure");
    }

    public static void FrameBounds(Vector3 min, Vector3 size)
    {
        SceneView view = SceneView.lastActiveSceneView;
        if (view != null)
            view.Frame(new Bounds(min + size * 0.5f, size), false);
    }
}

[CustomEditor(typeof(LedGiStage))]
public sealed class LedGiStageEditor : Editor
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

    public override bool RequiresConstantRepaint()
    {
        return Application.isPlaying;
    }

    private static readonly int[] PanelShadowSizes = { 0, 512, 1024, 2048, 4096 };
    private static readonly GUIContent[] PanelShadowSizeNames =
    {
        new GUIContent("Stage"), new GUIContent("512"), new GUIContent("1024"), new GUIContent("2048"), new GUIContent("4096"),
    };

    private static GUIContent Head(string text, string tip)
    {
        return new GUIContent(text, tip);
    }

    /// <summary>
    /// One row per panel of the stage, with everything that is set per panel. Returns true when the render textures
    /// have to be made again (a panel added, removed, or its shadows changed).
    /// </summary>
    private bool PanelTable(LedGiStage stage, bool adaptive)
    {
        SerializedProperty list = P("panels");
        bool rebuild = false;
        bool playing = Application.isPlaying;
        GUILayoutOption index = GUILayout.Width(16f), shape = GUILayout.Width(70f), shadows = GUILayout.Width(52f), map = GUILayout.Width(62f), moving = GUILayout.Width(46f);
        GUILayoutOption slider = GUILayout.Width(adaptive ? 84f : 118f), button = GUILayout.Width(20f);

        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Label("#", EditorStyles.miniLabel, index);
            GUILayout.Label(Head("LED Renderer", "Renderer that shows the panel's image. With Setup > Panels Follow Renderers the panel is wherever this renderer is."), EditorStyles.miniLabel, GUILayout.MinWidth(60f));
            GUILayout.Label(Head("Shape", "Read from the renderer's mesh (its UVs 0 to 1 are the image). Rectangle: a quad. Flat Mesh: a flat mesh that is not a plain rectangle; only the part it covers gives light. Curved: a mesh that is not flat (a bent wall, a ring, a dome); it lights from its surface and casts no shadows."), EditorStyles.miniLabel, shape);
            GUILayout.Label(Head("Shadows", "Objects block this panel's light (on surfaces and in the fog). Costs one volume and one shadow map. Off: the panel shares its volumes (two in all) with every other panel without shadows."), EditorStyles.miniLabel, shadows);
            GUILayout.Label(Head("Map Size", "Resolution of this panel's shadow map. Stage: the resolution in Shadows > Shadow Maps. Drawing the maps is the main cost of a panel that casts shadows, so a small panel can use a smaller one."), EditorStyles.miniLabel, map);
            GUILayout.Label(Head("Moving", "For a panel that moves (needs Setup > Panels Follow Renderers): its light is worked out every frame from where the panel is, instead of from weights that are worked out again whenever it moves. For the voxels far from the panel its tiles are merged into fewer patches (a rectangle: Setup > Moving Panel Detail)."), EditorStyles.miniLabel, moving);
            GUILayout.Label(Head("Brightness", "Brightness of this panel's image (0 to 1)."), EditorStyles.miniLabel, slider);
            if (adaptive)
                GUILayout.Label(Head("Voxel Detail", "Voxel Layout = Denser Near Panels: how much the voxels shrink near this panel (0: not at all, 1: by the full Density Near Panels). Changing it requires re-baking the weights."), EditorStyles.miniLabel, slider);
            GUILayout.Space(24f);
        }

        int remove = -1;
        for (int i = 0; i < list.arraySize; i++)
        {
            SerializedProperty panel = list.GetArrayElementAtIndex(i);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(i.ToString(), EditorStyles.miniLabel, index);
                EditorGUI.BeginChangeCheck();
                using (new EditorGUI.DisabledScope(playing))
                    EditorGUILayout.PropertyField(panel.FindPropertyRelative("renderer"), GUIContent.none, GUILayout.MinWidth(60f));
                bool flat = !panel.FindPropertyRelative("curved").boolValue;
                GUILayout.Label(!flat ? "Curved" : panel.FindPropertyRelative("samplePositions").arraySize > 0 ? "Flat Mesh" : "Rectangle", EditorStyles.miniLabel, shape);
                SerializedProperty cast = panel.FindPropertyRelative("castShadows");
                using (new EditorGUI.DisabledScope(!flat))
                    EditorGUILayout.PropertyField(cast, GUIContent.none, shadows);
                using (new EditorGUI.DisabledScope(!cast.boolValue || !flat))
                {
                    SerializedProperty size = panel.FindPropertyRelative("shadowResolution");
                    int value = EditorGUILayout.IntPopup(size.intValue, PanelShadowSizeNames, PanelShadowSizes, map);
                    if (value != size.intValue)
                        size.intValue = value;
                }
                rebuild |= EditorGUI.EndChangeCheck();
                using (new EditorGUI.DisabledScope(!stage.panelsFollowRenderers))
                    EditorGUILayout.PropertyField(panel.FindPropertyRelative("direct"), GUIContent.none, moving);
                EditorGUILayout.PropertyField(panel.FindPropertyRelative("brightness"), GUIContent.none, slider);
                if (adaptive)
                {
                    using (new EditorGUI.DisabledScope(playing))
                        EditorGUILayout.PropertyField(panel.FindPropertyRelative("voxelDetail"), GUIContent.none, slider);
                }
                using (new EditorGUI.DisabledScope(playing))
                {
                    if (GUILayout.Button(new GUIContent("-", "Remove this panel from the stage (the renderer stays in the scene)."), EditorStyles.miniButton, button))
                        remove = i;
                }
            }
        }

        using (new EditorGUI.DisabledScope(playing || list.arraySize >= LedGiStage.MaxPanels))
        {
            if (GUILayout.Button(new GUIContent("Add Panel", "Add a row, then assign the renderer that shows the LED image (a quad, or any mesh the image is mapped on). At most " + LedGiStage.MaxPanels + " panels.")))
            {
                int at = list.arraySize;
                list.arraySize = at + 1;
                SerializedProperty added = list.GetArrayElementAtIndex(at);
                added.FindPropertyRelative("renderer").objectReferenceValue = null;
                added.FindPropertyRelative("brightness").floatValue = 1f;
                added.FindPropertyRelative("castShadows").boolValue = true;
                added.FindPropertyRelative("direct").boolValue = false;
                added.FindPropertyRelative("shadowResolution").intValue = 0;
                added.FindPropertyRelative("voxelDetail").floatValue = 1f;
                added.FindPropertyRelative("curved").boolValue = false;
                added.FindPropertyRelative("meshFit").boolValue = false;
                added.FindPropertyRelative("samplePositions").arraySize = 0;
                added.FindPropertyRelative("sampleAreas").arraySize = 0;
                rebuild = true;
            }
        }
        if (remove >= 0)
        {
            list.DeleteArrayElementAtIndex(remove);
            rebuild = true;
        }
        return rebuild;
    }

    // "5 x 4096², 6 x 1024²"
    private static string ShadowMapStat(LedGiStage stage)
    {
        var parts = new List<string>();
        foreach (int size in ShadowSizes)
        {
            int count = 0;
            foreach (LedGiStage.Panel panel in stage.panels)
                count += panel.CastsShadows && stage.ShadowResolutionOf(panel) == size ? 1 : 0;
            if (count > 0)
                parts.Insert(0, count + " x " + size + "²");
        }
        return string.Join(", ", parts);
    }

    private static string CellRange(LedGiVoxelGrid grid, int axis)
    {
        return grid.MinCell[axis].ToString("0.00") + "-" + grid.MaxCell[axis].ToString("0.00");
    }

    public override void OnInspectorGUI()
    {
        var stage = (LedGiStage)target;
        serializedObject.Update();
        bool rebuild = false;
        int rebake = 0; // 1: bake the stored layout, 2: copy the layout from the panel renderers first

        int panelCount = stage.panels.Count;
        int tiles = stage.TileCount;
        Vector3Int res = stage.VoxelResolution;
        int voxels = res.x * res.y * res.z;
        // panels that cast shadows have a volume and a shadow map each; all the others share two volumes
        int casters = 0;
        foreach (LedGiStage.Panel panel in stage.panels)
            casters += panel.CastsShadows ? 1 : 0;
        int volumes = stage.CountVolumeSlots();
        bool adaptive = stage.voxelLayout == LedGiStage.VoxelLayout.DenserNearPanels;
        string reason = stage.compute == null ? "No compute shader" : stage.weights == null && !stage.panelsFollowRenderers ? "No weights" : panelCount == 0 ? "No panels"
            : panelCount > LedGiStage.MaxPanels ? "Too many panels" : !stage.isActiveAndEnabled ? "Disabled" : !stage.WeightsMatch ? "Weights out of date" : "Not initialized";
        LedGiInspectorUI.Title("LED Panel GI", stage.Ready, reason);

        var stats = new List<string>
        {
            "<b>Panels</b>  " + panelCount + "   <b>Tiles</b>  " + tiles + " (" + stage.tilesX + " x " + stage.tilesY + " per panel)",
            adaptive
                ? "<b>Voxels</b>  " + voxels.ToString("N0") + " (" + res.x + " x " + res.y + " x " + res.z + ", cell "
                    + CellRange(stage.Grid, 0) + " x " + CellRange(stage.Grid, 1) + " x " + CellRange(stage.Grid, 2) + " m)  x " + volumes + (volumes == 1 ? " volume" : " volumes")
                : LedGiInspectorUI.VoxelStat(stage.volumeSize, res, "  x " + volumes + (volumes == 1 ? " volume" : " volumes")),
            LedGiInspectorUI.WeightStat(stage.weights, voxels, tiles),
            casters == 0 ? "<b>Shadow maps</b>  none (no panel casts shadows)"
                : "<b>Shadow maps</b>  " + ShadowMapStat(stage) + (stage.renderShadowMaps ? " (rendered every update)" : " (not updated)"),
        };
        LedGiInspectorUI.Stats(stats.ToArray());

        // Following the renderers, the weights are worked out on the GPU and the baked texture is not used.
        bool follow = stage.panelsFollowRenderers;
        string problem = follow ? null : LedGiInspectorUI.ValidateWeights(stage.weights, tiles, voxels, stage.weightColumns);
        if (follow && !stage.WeightsMatch && panelCount > 0)
            LedGiInspectorUI.Warning("The weights do not fit into one texture with this many panels and voxels. Lower Setup > Weight Columns.");
        if (problem != null && LedGiInspectorUI.Warning(problem, LedGiInspectorUI.RebakeLabel, LedGiInspectorUI.RebakeTip, !Application.isPlaying))
            rebake = 1;
        if (problem == null && !follow && !stage.GridMatchesBake
            && LedGiInspectorUI.Warning("The voxel layout has changed since the weights were baked, so the light is computed for the old voxel positions. Re-bake the weights.",
                LedGiInspectorUI.RebakeLabel, LedGiInspectorUI.RebakeTip, !Application.isPlaying))
            rebake = 1;
        if (panelCount > LedGiStage.MaxPanels)
            LedGiInspectorUI.Warning("At most " + LedGiStage.MaxPanels + " panels are supported, so the light is not updated. Remove panels in Setup.");
        for (int i = 0; i < panelCount; i++)
        {
            LedGiStage.Panel p = stage.panels[i];
            if (LedGiInspectorUI.IsZero(p.axisX) || LedGiInspectorUI.IsZero(p.axisY) || LedGiInspectorUI.IsZero(p.normal))
                LedGiInspectorUI.Warning("Panel " + i + " has a zero-length edge or normal, so it gives no light. Assign its renderer in Panels, or set Axis X, Axis Y and Normal in Setup.");
        }
        if (!stage.PanelsMatchRenderers()
            && LedGiInspectorUI.Warning("A panel renderer has been moved, rotated or scaled. The light and the shadows still use the baked layout until the weights are re-baked.",
                "Sync Panels And Re-bake", "Copy the layout from the panel renderers, then bake the weights again.", !Application.isPlaying))
            rebake = 2;

        if (LedGiInspectorUI.Section("stage.panels", "Panels"))
            rebuild |= PanelTable(stage, adaptive);

        if (LedGiInspectorUI.Section("stage.pattern", "Pattern"))
        {
            LedGiInspectorUI.Popup(P("patternMode"), "Pattern", LedGiInspectorUI.PatternNames, LedGiInspectorUI.StagePatternValues);
            LedGiInspectorUI.Field(P("patternTime"), "Time");
            LedGiInspectorUI.Field(P("animate"), "Animate In Play Mode");
        }

        if (LedGiInspectorUI.Section("stage.lighting", "Lighting"))
        {
            LedGiInspectorUI.Popup(P("debugMode"), "Receiver Mode", ModeNames, ModeValues);
            if (P("debugMode").intValue == 7 && casters > 3)
                EditorGUILayout.HelpBox("In this mode only the first three panels that cast shadows are shadowed on surfaces. Use Merged Volume + Screen-Space Shadow Ratio to shadow every panel.", MessageType.Info);
            LedGiInspectorUI.Field(P("intensity"));
            LedGiInspectorUI.Field(P("normalBias"));
            LedGiInspectorUI.Field(P("smoothVolume"));
        }

        if (LedGiInspectorUI.Section("stage.shadows", "Shadows"))
        {
            if (casters == 0)
                EditorGUILayout.HelpBox("No panel casts shadows (see Panels), so no shadow maps are drawn and only the Screen-Space Mask settings below have an effect.", MessageType.Info);
            EditorGUI.BeginChangeCheck();

            LedGiInspectorUI.Group("Shadow Maps");
            LedGiInspectorUI.Popup(P("shadowResolution"), "Resolution", ShadowSizeNames, ShadowSizes);
            rebuild |= EditorGUI.EndChangeCheck();
            LedGiInspectorUI.Field(P("renderShadowMaps"), "Update Every Frame");
            LedGiInspectorUI.Field(P("skinnedCasters"), "Skinned Mesh Casters");
            LedGiInspectorUI.Field(P("shadowFov"), "Field Of View");
            LedGiInspectorUI.Field(P("shadowPullBack"), "Pull Back");
            LedGiInspectorUI.Field(P("shadowFlipY"), "Flip Y");

            LedGiInspectorUI.Group("Soft Shadows");
            LedGiInspectorUI.Field(P("lightSize"), "Light Size");
            LedGiInspectorUI.Field(P("shadowBias"), "Depth Bias");
            LedGiInspectorUI.Field(P("shadowNormalOffset"), "Normal Offset");
            LedGiInspectorUI.Field(P("searchTaps"), "Blocker Search Samples");
            LedGiInspectorUI.Field(P("filterTaps"), "Filter Samples");
            LedGiInspectorUI.Field(P("shadowSkipThreshold"), "Skip Below Brightness");

            LedGiInspectorUI.Group("Screen-Space Mask");
            LedGiInspectorUI.Field(P("autoShadowMask"), "Auto Render");
            if (!P("autoShadowMask").boolValue)
                EditorGUILayout.HelpBox("Auto Render is off, so the mask must be rendered by calling LedGiStage.RenderShadowMask before each camera.", MessageType.Info);
            LedGiInspectorUI.Field(P("shadowMaskDownscale"), "Downscale");
            LedGiInspectorUI.Field(P("shadowMaskBlurRounds"), "Blur Rounds");
            LedGiInspectorUI.Field(P("shadowMaskFlipY"), "Flip Y");
        }

        if (LedGiInspectorUI.Section("stage.fog", "Fog"))
        {
            LedGiInspectorUI.Field(P("fog"), "Enabled");
            using (new EditorGUI.DisabledScope(!P("fog").boolValue))
            {
                LedGiInspectorUI.Field(P("fogDensity"), "Density");
                LedGiInspectorUI.Field(P("fogAttenuatesLight"), "Dim Light With Distance");
                LedGiInspectorUI.Field(P("fogMaxDistance"), "Max Distance");
                LedGiInspectorUI.Field(P("fogFroxelResolution"), "Grid Size");

                LedGiInspectorUI.Group("Point And Spot Lights");
                LedGiInspectorUI.Field(P("fogRegularLights"), "Enabled");
                using (new EditorGUI.DisabledScope(!P("fogRegularLights").boolValue))
                {
                    LedGiInspectorUI.Field(P("fogRegularLightIntensity"), "Brightness");
                    LedGiInspectorUI.Field(P("fogSharpSpotBeams"), "Sharp Spot Beams");
                    using (new EditorGUI.DisabledScope(!P("fogSharpSpotBeams").boolValue))
                    using (new EditorGUI.IndentLevelScope())
                    {
                        LedGiInspectorUI.Field(P("fogBeamShadows"), "Beam Shadows");
                        using (new EditorGUI.DisabledScope(!P("fogBeamShadows").boolValue))
                            LedGiInspectorUI.Field(P("fogBeamShadowDownscale"), "Shadow Downscale");
                        LedGiInspectorUI.Field(P("fogBeamCookies"), "Beam Cookies");
                        LedGiInspectorUI.Field(P("fogBeamReferenceSteps"), "Reference Ray March");
                    }
                }
            }
        }

        if (LedGiInspectorUI.Section("stage.setup", "Setup (baked layout)", false))
        {
            LedGiInspectorUI.SetupHeader();
            using (new EditorGUI.DisabledScope(Application.isPlaying))
            {
                EditorGUI.BeginChangeCheck();
                LedGiInspectorUI.Group("Assets");
                LedGiInspectorUI.Field(P("compute"));
                LedGiInspectorUI.Field(P("weights"));
                LedGiInspectorUI.Field(P("weightColumns"));
                LedGiInspectorUI.Field(P("panelsFollowRenderers"), "Panels Follow Renderers");
                using (new EditorGUI.DisabledScope(!P("panelsFollowRenderers").boolValue))
                    LedGiInspectorUI.Field(P("movingPanelDetail"), "Moving Panel Detail");

                LedGiInspectorUI.Group("Volume");
                LedGiInspectorUI.Field(P("volumeMin"), "Min");
                LedGiInspectorUI.Field(P("volumeSize"), "Size");
                LedGiInspectorUI.Field(P("volumeResolution"),
                    P("voxelLayout").enumValueIndex == (int)LedGiStage.VoxelLayout.DenserNearPanels ? "Base Resolution" : "Resolution");
                LedGiInspectorUI.Field(P("voxelLayout"), "Voxel Layout");
                if (P("voxelLayout").enumValueIndex == (int)LedGiStage.VoxelLayout.DenserNearPanels)
                {
                    using (new EditorGUI.IndentLevelScope())
                    {
                        LedGiInspectorUI.Field(P("panelVoxelDensity"), "Density Near Panels");
                        LedGiInspectorUI.Field(P("panelVoxelRange"), "Range");
                    }
                }

                LedGiInspectorUI.Group("Tiles Per Panel");
                LedGiInspectorUI.Field(P("tilesX"), "Tiles X");
                LedGiInspectorUI.Field(P("tilesY"), "Tiles Y");

                // Where each panel is for the bake. The panels themselves are added and removed in the Panels section.
                LedGiInspectorUI.Group("Stored Panel Layout");
                SerializedProperty layouts = P("panels");
                using (new EditorGUI.DisabledScope(P("panelsFollowRenderers").boolValue))
                {
                    for (int i = 0; i < layouts.arraySize; i++)
                    {
                        SerializedProperty panel = layouts.GetArrayElementAtIndex(i);
                        Object renderer = panel.FindPropertyRelative("renderer").objectReferenceValue;
                        panel.isExpanded = EditorGUILayout.Foldout(panel.isExpanded, "Panel " + i + (renderer != null ? "  (" + renderer.name + ")" : ""), true);
                        if (!panel.isExpanded)
                            continue;
                        using (new EditorGUI.IndentLevelScope())
                        {
                            LedGiInspectorUI.Field(panel.FindPropertyRelative("origin"));
                            LedGiInspectorUI.Field(panel.FindPropertyRelative("axisX"));
                            LedGiInspectorUI.Field(panel.FindPropertyRelative("axisY"));
                            LedGiInspectorUI.Field(panel.FindPropertyRelative("normal"));
                        }
                    }
                }
                rebuild |= EditorGUI.EndChangeCheck();
            }
        }

        if (LedGiInspectorUI.Section("stage.gizmos", "Gizmos", false))
            LedGiInspectorUI.GizmoSection(P("gizmos"), res, true);

        bool changed = serializedObject.ApplyModifiedProperties();

        LedGiInspectorUI.Actions(out bool rebakeButton, out bool rebuildButton, stage.volumeMin, stage.volumeSize);
        if (rebakeButton)
        {
            rebake = 1;
            // The bake uses the layout stored in Setup > Panels, not the transforms of the panel renderers.
            if (!stage.PanelsMatchRenderers())
            {
                int choice = EditorUtility.DisplayDialogComplex("Re-bake LED GI Weights",
                    "A panel renderer has been moved, rotated or scaled since the last bake. Copy the layout from the panel renderers before baking?\n\n"
                    + "Keep Stored Layout bakes for the positions in Setup > Panels, so the light stays where it was.",
                    "Sync Panels And Re-bake", "Cancel", "Keep Stored Layout");
                rebake = choice == 0 ? 2 : choice == 2 ? 1 : 0;
            }
        }
        rebuild |= rebuildButton;

        if (rebuild)
        {
            // a renderer may have changed: read again from the meshes where their images lie
            Undo.RecordObject(stage, "Fit panels to meshes");
            stage.FitPanelsToMeshes();
            EditorUtility.SetDirty(stage);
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
            EditorApplication.delayCall += () => LedGiInspectorUI.Rebake(stage, sync);
            GUIUtility.ExitGUI();
        }
    }
}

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
            EditorApplication.delayCall += () => LedGiInspectorUI.Rebake(vol, false);
            GUIUtility.ExitGUI();
        }
    }
}
