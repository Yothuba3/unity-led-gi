using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>Shared drawing helpers for the LED GI inspectors, so that every component has the same layout.</summary>
/// <remarks>
/// Layout of an inspector, top to bottom: title with a status badge, statistics, warnings (each with the button that fixes it),
/// sections (Pattern, Lighting, ..., Setup, Gizmos), then one row of actions (Re-bake Weights, Rebuild Resources, Frame Volume).
/// </remarks>
public static class LedGiInspectorUI
{
    public const string RebakeLabel = "Re-bake Weights";
    public const string RebakeTip = "Bake the weights again for the layout in Setup and overwrite the weights asset. Not possible in play mode.";
    public const string SetupNote = "These values describe the layout the weights were baked for. Changing them requires a re-bake.";
    public const string SetupLockedNote = "These values are baked into the weights. Exit play mode to change them.";
    public const string SetupLiveNote = "The panels follow their renderers, so the weights are worked out on the GPU and nothing here needs a re-bake.";
    public const string ComputeMissing = "No compute shader is assigned, so nothing is computed.";
    public const string ComputeAssign = "Assign Package Compute Shader";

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
    /// <param name="live">The weights are worked out while the scene runs (LedGiStage with Panels Follow Renderers).</param>
    public static void SetupHeader(bool live = false)
    {
        EditorGUILayout.HelpBox(Application.isPlaying ? SetupLockedNote : live ? SetupLiveNote : SetupNote,
            Application.isPlaying ? MessageType.Info : MessageType.None);
    }

    /// <summary>
    /// Warns that the component has no compute shader, with a button that assigns the package's.
    /// Returns true when it was assigned (the resources then have to be made again).
    /// </summary>
    public static bool ComputeWarning(SerializedProperty compute)
    {
        if (compute.objectReferenceValue != null || !Warning(ComputeMissing, ComputeAssign, "Assign " + LedGiPackage.ComputePath + "."))
            return false;
        compute.objectReferenceValue = LedGiPackage.LoadCompute();
        return compute.objectReferenceValue != null;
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

    /// <summary>Re-bakes the weights of a LedGiStage or a LedGiBars, with a progress bar.</summary>
    public static void Rebake(MonoBehaviour component, bool syncPanels)
    {
        if (!(component is LedGiStage) && !(component is LedGiBars))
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
                info = LedGiBaker.Rebake(stage);
            }
            else
            {
                var bars = (LedGiBars)component;
                Undo.RecordObject(bars, "Re-bake LED Bars");
                info = LedGiBaker.RebakeBars(bars);
            }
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
        new GUIContent("Per-Panel Volumes + Shadow Mask"),
        new GUIContent("Merged Volume + Shadow Ratio"),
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

    private static readonly GUIContent ShadowsLabel = new GUIContent("Shadows", "Objects block this panel's light (on surfaces and in the fog). Costs one volume and one shadow map. Off: the panel shares its volumes (two in all) with every other panel without shadows.");
    private static readonly GUIContent BakeStaticLabel = new GUIContent("Bake Static", "The shadows of the static objects (Static > Contribute GI) are baked into this panel's weights. They cost nothing per frame, are as fine as the voxels, and work for curved panels too. With Shadows on, the shadow map then draws only the objects that were not baked. The panel stays where it was baked, also with Setup > Panels Follow Renderers on. Re-bake the weights after changing it.");
    private static readonly GUIContent MovingLabel = new GUIContent("Moving", "For a panel that moves (needs Setup > Panels Follow Renderers): its light is worked out every frame from where the panel is, instead of from weights that are worked out again whenever it moves. For the voxels far from the panel its tiles are merged into fewer patches (a rectangle: Setup > Moving Panel Detail).");
    private static readonly GUIContent BrightnessLabel = new GUIContent("Brightness", "Brightness of this panel's image (0 to 1).");
    private static readonly GUIContent VoxelDetailLabel = new GUIContent("Voxel Detail", "Voxel Layout = Denser Near Panels: how much the voxels shrink near this panel (0: not at all, 1: by the full Density Near Panels). Changing it requires re-baking the weights.");
    private static readonly GUIContent RemoveLabel = new GUIContent("-", "Remove this panel from the stage (the renderer stays in the scene).");
    private static readonly GUIContent ImageLabel = new GUIContent("Image", "Image shown on this panel: a texture, or a render texture that something else draws into (a Video Player, a camera). None: the main texture of the panel's material, or the test pattern if there is none.");
    private const string RendererTip = "Renderer that shows the panel's image. With Setup > Panels Follow Renderers the panel is wherever this renderer is.";
    private const string GroupTip = "Many LEDs that light the scene as one panel. They are set up on the group itself (Led Gi Panel Group).";
    private const string ShapeTip = "Read from the renderer's mesh (its UVs 0 to 1 are the image). Rectangle: a quad. Flat Mesh: a flat mesh that is not a plain rectangle; only the part it covers gives light. Curved: a mesh that is not flat (a bent wall, a ring, a dome); it lights from its surface and has no shadow map (Bake Static gives it shadows of the static objects).";
    private const string MapSizeTip = "Resolution of this panel's shadow map. Stage: the resolution in Shadows > Shadow Maps. Drawing the maps is the main cost of a panel that casts shadows, so a small panel can use a smaller one.";

    private static GUIStyle rowLabel, rowMiniLabel;

    // Labels that sit on the middle of a row of fields.
    private static void RowStyles()
    {
        if (rowLabel != null)
            return;
        float height = EditorGUIUtility.singleLineHeight;
        rowLabel = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleLeft, fixedHeight = height };
        rowMiniLabel = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleLeft, fixedHeight = height };
    }

    // A checkbox with its label on the right, as wide as given.
    private static void ToggleLeft(SerializedProperty property, GUIContent label, float width)
    {
        EditorGUI.BeginChangeCheck();
        bool value = EditorGUILayout.ToggleLeft(label, property.boolValue, GUILayout.Width(width));
        if (EditorGUI.EndChangeCheck())
            property.boolValue = value;
    }

    // Tooltip for the control drawn last (one that has no label of its own).
    private static void Tip(string text)
    {
        GUI.Label(GUILayoutUtility.GetLastRect(), new GUIContent(string.Empty, text));
    }

    /// <summary>
    /// One box per panel of the stage, with everything that is set per panel: the renderer and its shape on the first
    /// line, the settings below, so that it fits a narrow inspector. Returns true when the render textures have
    /// to be made again (a panel added, removed, or its shadows changed).
    /// </summary>
    private bool PanelTable(LedGiStage stage, bool adaptive)
    {
        SerializedProperty list = P("panels");
        bool rebuild = false;
        bool playing = Application.isPlaying;
        bool wide = EditorGUIUtility.currentViewWidth >= 550f; // room for the brightness on the line of the checkboxes
        const float indent = 20f;
        RowStyles();

        int remove = -1;
        for (int i = 0; i < list.arraySize; i++)
        {
            SerializedProperty panel = list.GetArrayElementAtIndex(i);
            bool flat = !panel.FindPropertyRelative("curved").boolValue;
            bool group = panel.FindPropertyRelative("grouped").boolValue;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUI.BeginChangeCheck();
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(i.ToString(), rowLabel, GUILayout.Width(indent - 4f));
                    using (new EditorGUI.DisabledScope(playing || group))
                        EditorGUILayout.PropertyField(panel.FindPropertyRelative(group ? "group" : "renderer"), GUIContent.none, GUILayout.MinWidth(80f));
                    Tip(group ? GroupTip : RendererTip);
                    string shape = group ? "Group" : !flat ? "Curved" : panel.FindPropertyRelative("samplePositions").arraySize > 0 ? "Flat Mesh" : "Rectangle";
                    GUILayout.Label(new GUIContent(shape, ShapeTip), rowMiniLabel, GUILayout.Width(58f));
                    using (new EditorGUI.DisabledScope(playing))
                    {
                        if (GUILayout.Button(RemoveLabel, EditorStyles.miniButton, GUILayout.Width(20f)))
                            remove = i;
                    }
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Space(indent);
                    SerializedProperty cast = panel.FindPropertyRelative("castShadows");
                    using (new EditorGUI.DisabledScope(!flat))
                        ToggleLeft(cast, ShadowsLabel, 72f);
                    using (new EditorGUI.DisabledScope(!cast.boolValue || !flat))
                    {
                        SerializedProperty size = panel.FindPropertyRelative("shadowResolution");
                        int value = EditorGUILayout.IntPopup(size.intValue, PanelShadowSizeNames, PanelShadowSizes, GUILayout.Width(58f));
                        if (value != size.intValue)
                            size.intValue = value;
                        Tip(MapSizeTip);
                    }
                    rebuild |= EditorGUI.EndChangeCheck();
                    GUILayout.Space(6f);
                    using (new EditorGUI.DisabledScope(!stage.panelsFollowRenderers || group))
                        ToggleLeft(panel.FindPropertyRelative("direct"), MovingLabel, 64f);
                    using (new EditorGUI.DisabledScope(playing || group))
                        ToggleLeft(panel.FindPropertyRelative("bakeStatic"), BakeStaticLabel, 84f);
                    if (!wide) // the brightness goes on a line of its own
                    {
                        GUILayout.FlexibleSpace();
                        EditorGUILayout.EndHorizontal();
                        EditorGUILayout.BeginHorizontal();
                        GUILayout.Space(indent);
                    }
                    GUILayout.Label(BrightnessLabel, rowLabel, GUILayout.Width(66f));
                    EditorGUILayout.PropertyField(panel.FindPropertyRelative("brightness"), GUIContent.none, GUILayout.MinWidth(60f));
                    Tip(BrightnessLabel.tooltip);
                }
                if (group)
                {
                    var owner = panel.FindPropertyRelative("group").objectReferenceValue as LedGiPanelGroup;
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Space(indent);
                        GUILayout.Label(owner != null ? owner.leds.Count + " LEDs, images and movement: see the group" : "The group is gone. Remove this panel.", rowMiniLabel);
                    }
                }
                else using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Space(indent);
                    GUILayout.Label(ImageLabel, rowLabel, GUILayout.Width(44f));
                    SerializedProperty image = panel.FindPropertyRelative("image");
                    EditorGUILayout.PropertyField(image, GUIContent.none, GUILayout.MinWidth(80f));
                    Tip(ImageLabel.tooltip);
                    var texture = image.objectReferenceValue as Texture;
                    bool fromMaterial = texture == null;
                    if (fromMaterial)
                        texture = stage.GetPanelSourceImage(i);
                    if (texture == null)
                        GUILayout.Label("Test pattern", rowMiniLabel, GUILayout.Width(78f));
                    else if (texture.dimension != UnityEngine.Rendering.TextureDimension.Tex2D)
                        GUILayout.Label(new GUIContent("Not 2D", "Only 2D textures and render textures can be shown. The panel stays black."), rowMiniLabel, GUILayout.Width(78f));
                    else
                    {
                        string size = texture.width + " x " + texture.height;
                        GUILayout.Label(new GUIContent((fromMaterial ? "Mat " : "") + size,
                            fromMaterial ? "Material image: " + size : size), rowMiniLabel, GUILayout.Width(78f));
                    }
                }
                if (adaptive)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Space(indent);
                        GUILayout.Label(VoxelDetailLabel, rowLabel, GUILayout.Width(76f));
                        using (new EditorGUI.DisabledScope(playing))
                            EditorGUILayout.PropertyField(panel.FindPropertyRelative("voxelDetail"), GUIContent.none, GUILayout.MinWidth(60f));
                    }
                }
            }
        }

        using (new EditorGUI.DisabledScope(playing || list.arraySize >= LedGiStage.MaxPanels))
        {
            if (GUILayout.Button(new GUIContent("Add Panel", "Add a panel, then assign the renderer that shows the LED image (a quad, or any mesh the image is mapped on). At most " + LedGiStage.MaxPanels + " panels.")))
            {
                int at = list.arraySize;
                list.arraySize = at + 1;
                SerializedProperty added = list.GetArrayElementAtIndex(at);
                added.FindPropertyRelative("renderer").objectReferenceValue = null;
                added.FindPropertyRelative("image").objectReferenceValue = null;
                added.FindPropertyRelative("brightness").floatValue = 1f;
                added.FindPropertyRelative("castShadows").boolValue = true;
                added.FindPropertyRelative("direct").boolValue = false;
                added.FindPropertyRelative("bakeStatic").boolValue = false;
                added.FindPropertyRelative("bakedPanel").intValue = 0;
                added.FindPropertyRelative("group").objectReferenceValue = null;
                added.FindPropertyRelative("grouped").boolValue = false;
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

    // Looking through the scene for its static objects takes a while, so it is done once a second at most.
    private double occludersChecked = double.MinValue;
    private int occluderHash, occluderCount;

    // What is wrong with the baked shadows of the static objects (null: nothing).
    private string BakeStaticProblem(LedGiStage stage)
    {
        if (stage.panels.Exists(p => p.bakeStatic != stage.UsesBakedStatic(p)))
            return "The shadows of the static objects are not in the light of every panel with Bake Static: it was switched on or off, or the panels, the tiles or the volume have changed since the bake. Re-bake the weights.";
        if (!stage.panels.Exists(p => p.bakeStatic) || Application.isPlaying)
            return null;
        if (EditorApplication.timeSinceStartup - occludersChecked > 1.0)
        {
            occludersChecked = EditorApplication.timeSinceStartup;
            List<Renderer> occluders = LedGiOccluders.Collect(stage);
            occluderCount = occluders.Count;
            occluderHash = LedGiOccluders.Hash(occluders);
        }
        if (occluderHash != stage.BakedOccluderHash)
            return "A static object was added, removed or moved since the weights were baked, so its baked shadow is out of date. Re-bake the weights.";
        return occluderCount > 0 ? null
            : "Bake Static is on, but the scene has no static objects. Turn on Static > Contribute GI for the objects that stay where they are, then re-bake.";
    }

    private static string CellRange(LedGiVoxelGrid grid, int axis)
    {
        return grid.MinCell[axis].ToString("0.00") + "-" + grid.MaxCell[axis].ToString("0.00");
    }

    // Several active stages: which one draws its shadow maps and its fog, and what the others do without.
    private static void StageRole(LedGiStage stage, int casters)
    {
        IReadOnlyList<LedGiStage> lit = LedGiStage.LitStages;
        if (!stage.Ready || lit.Count < 2)
            return;
        LedGiStage main = LedGiStage.MainStage;
        if (stage == main)
        {
            EditorGUILayout.HelpBox("Main stage of " + lit.Count + " active stages: its shadow maps and its fog are drawn. The light of every stage ends at the faces of its volume.", MessageType.Info);
            return;
        }
        bool shown = false;
        foreach (LedGiStage s in lit)
            shown |= s == stage;
        if (!shown)
        {
            LedGiInspectorUI.Warning("This stage gives no light: " + lit.Count + " stages are lit already. At most " + LedGiStage.MaxStages
                + " can light the scene together, and their volumes have to fit into one 3D texture. Disable a stage, raise the Priority of this one or lower the Resolution of the volumes.");
            return;
        }
        int unbaked = 0;
        foreach (LedGiStage.Panel panel in stage.panels)
            unbaked += panel.CastsShadows && !stage.UsesBakedStatic(panel) ? 1 : 0;
        string text = "One of " + lit.Count + " active stages. The main one is \"" + main.name + "\" (see Several Stages > Priority). This stage lights what lies inside its volume, without shadow maps"
            + (stage.fog ? " and without its fog." : ".");
        if (unbaked > 0)
            text += " The light of " + unbaked + (unbaked == 1 ? " panel" : " panels") + " passes through objects: turn on Bake Static (Panels) for the shadows of the static ones.";
        EditorGUILayout.HelpBox(text, MessageType.Info);
        if (GUILayout.Button(new GUIContent("Select Main Stage")))
            Selection.activeObject = main.gameObject;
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
                : "<b>Shadow maps</b>  " + ShadowMapStat(stage) + (LedGiStage.LitStages.Count > 1 && stage != LedGiStage.MainStage ? " (not drawn: not the main stage)"
                    : stage.renderShadowMaps ? " (rendered every update)" : " (not updated)"),
        };
        LedGiInspectorUI.Stats(stats.ToArray());

        rebuild |= LedGiInspectorUI.ComputeWarning(P("compute"));
        if (panelCount == 0)
            EditorGUILayout.HelpBox("No panels yet. Press Add Panel below and assign the renderer that shows the LED image: a quad, or any mesh the image is mapped on, with a material that uses the LedGi/Led shader.", MessageType.Info);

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

        if (problem == null && panelCount > 0)
        {
            string stale = BakeStaticProblem(stage);
            if (stale != null && LedGiInspectorUI.Warning(stale, LedGiInspectorUI.RebakeLabel, LedGiInspectorUI.RebakeTip, !Application.isPlaying))
                rebake = rebake != 0 ? rebake : 1;
        }

        StageRole(stage, casters);

        if (LedGiInspectorUI.Section("stage.panels", "Panels"))
            rebuild |= PanelTable(stage, adaptive);

        if (LedGiInspectorUI.Section("stage.pattern", "Pattern"))
        {
            EditorGUILayout.HelpBox("The test image of the panels that have no Image (Panels) and no main texture on their material.", MessageType.None);
            LedGiInspectorUI.Popup(P("patternMode"), "Pattern", LedGiInspectorUI.PatternNames, LedGiInspectorUI.StagePatternValues);
            LedGiInspectorUI.Field(P("patternTime"), "Time");
            LedGiInspectorUI.Field(P("animate"), "Animate In Play Mode");
        }

        if (LedGiInspectorUI.Section("stage.lighting", "Lighting"))
        {
            LedGiInspectorUI.Popup(P("debugMode"), "Receiver Mode", ModeNames, ModeValues);
            if (P("debugMode").intValue == 7 && casters > 3)
                EditorGUILayout.HelpBox("In this mode only the first three panels that cast shadows are shadowed on surfaces. Use Merged Volume + Shadow Ratio to shadow every panel.", MessageType.Info);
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

        if (LedGiInspectorUI.Section("stage.several", "Several Stages", LedGiStage.LitStages.Count > 1))
        {
            EditorGUILayout.HelpBox("Used while several stages are active, for example one per room. Each then lights what lies inside its volume.", MessageType.None);
            LedGiInspectorUI.Field(P("priority"));
            LedGiInspectorUI.Field(P("fadeMin"), "Fade At Lower Faces");
            LedGiInspectorUI.Field(P("fadeMax"), "Fade At Upper Faces");
            LedGiInspectorUI.Field(P("alwaysEndAtVolume"), "End At Volume When Alone");
        }

        if (LedGiInspectorUI.Section("stage.setup", "Setup (baked layout)", false))
        {
            LedGiInspectorUI.SetupHeader(P("panelsFollowRenderers").boolValue);
            using (new EditorGUI.DisabledScope(Application.isPlaying))
            {
                EditorGUI.BeginChangeCheck();
                // Baked for a fixed layout, or worked out while the scene runs: the first thing to decide.
                LedGiInspectorUI.Group("Panel Layout");
                LedGiInspectorUI.Field(P("panelsFollowRenderers"), "Panels Follow Renderers");
                using (new EditorGUI.DisabledScope(!P("panelsFollowRenderers").boolValue))
                    LedGiInspectorUI.Field(P("movingPanelDetail"), "Moving Panel Detail");

                LedGiInspectorUI.Group("Assets");
                LedGiInspectorUI.Field(P("compute"));
                using (new EditorGUI.DisabledScope(P("panelsFollowRenderers").boolValue)) // not read while the panels follow their renderers
                    LedGiInspectorUI.Field(P("weights"));
                LedGiInspectorUI.Field(P("weightColumns"));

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
