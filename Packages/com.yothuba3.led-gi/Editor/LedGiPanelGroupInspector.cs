using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>Inspector of LedGiPanelGroup. Same layout as the LedGiStage inspector (see LedGiInspectorUI).</summary>
[CustomEditor(typeof(LedGiPanelGroup))]
public sealed class LedGiPanelGroupEditor : Editor
{
    private static readonly GUIContent TwoSidedLabel = new GUIContent("Two-Sided", "The LED gives light on both sides. Takes twice the tiles.");
    private static readonly GUIContent TilesLabel = new GUIContent("Tiles", "Tiles along the U and V of the LED's image. 0: shared out by the size of the LEDs.");
    private static readonly GUIContent ImageLabel = new GUIContent("Image", "Image of the LED. None: the image of its material (its main or emission texture, times its color).");
    private static readonly GUIContent BrightnessLabel = new GUIContent("Brightness", "Brightness of the LED's light (0 to 1).");
    private static readonly GUIContent MaterialLabel = new GUIContent("Material", "Which material of the renderer is the LED surface (for a mesh that holds the casing as well).");
    private const string ApplyTip = "Read the LEDs again, share the tiles out and update the stage.";

    private Vector2 scroll;
    private double checkedAt = double.MinValue;
    private bool isFitted = true;

    private SerializedProperty P(string name)
    {
        return serializedObject.FindProperty(name);
    }

    public override void OnInspectorGUI()
    {
        var group = (LedGiPanelGroup)target;
        serializedObject.Update();
        LedGiStage stage = group.stage;
        LedGiStage.Panel panel = group.Panel;
        bool playing = Application.isPlaying, apply = false, rebake = false;

        bool ready = stage != null && panel != null && stage.Ready && group.isActiveAndEnabled && group.Cells.Count > 0;
        string reason = stage == null ? "No stage" : panel == null ? "Not part of the stage" : group.leds.Count == 0 ? "No LEDs"
            : !string.IsNullOrEmpty(group.Problem) ? "Not enough tiles" : !group.isActiveAndEnabled ? "Disabled" : "Stage not running";
        LedGiInspectorUI.Title("LED Panel Group", ready, reason);

        int used = 0;
        foreach (LedGiPanelGroup.Cell cell in group.Cells)
            used += cell.tiles.width * cell.tiles.height;
        var stats = new List<string> { "<b>LEDs</b>  " + group.leds.Count };
        if (stage != null)
        {
            int perPanel = stage.tilesX * stage.tilesY;
            Vector3Int n = stage.VoxelResolution;
            stats[0] += "   <b>Tiles</b>  " + used + " of " + perPanel + " (" + stage.tilesX + " x " + stage.tilesY + ", the stage's Tiles Per Panel)";
            stats.Add("<b>Weights</b>  " + LedGiInspectorUI.Megabytes((long)perPanel * n.x * n.y * n.z * 8)
                + (group.moves ? " (reserved; the light is worked out every frame instead)" : " for this group"));
        }
        LedGiInspectorUI.Stats(stats.ToArray());

        // --- what is missing, each with the button that fixes it
        if (stage == null)
        {
            if (LedGiInspectorUI.Warning("The group has no stage to light the scene with.", "Find Stage", "Use the Led Gi Stage whose volume the group lies in, or else the first one of the scene."))
            {
                P("stage").objectReferenceValue = LedGiStage.StageOf((LedGiPanelGroup)target);
                apply = true;
            }
        }
        else
        {
            if (!playing && EditorApplication.timeSinceStartup - checkedAt > 0.5)
            {
                checkedAt = EditorApplication.timeSinceStartup;
                isFitted = group.IsFitted();
            }
            if (!string.IsNullOrEmpty(group.Problem))
                LedGiInspectorUI.Warning(group.Problem);
            if (panel == null)
                apply |= LedGiInspectorUI.Warning("The group is not one of the panels of its stage yet.", "Add To Stage", ApplyTip, !playing);
            else if (!isFitted && !playing)
                apply |= LedGiInspectorUI.Warning("An LED was changed, or moved within the group, since the tiles were shared out.", "Apply", ApplyTip);
            else if (group.moves && !stage.panelsFollowRenderers)
            {
                if (LedGiInspectorUI.Warning("The light follows the group only with the stage's Panels Follow Renderers on.", "Turn On",
                    "Turn on Setup > Panels Follow Renderers of the stage. Panels with Bake Static keep their baked light.", !playing))
                {
                    Undo.RecordObject(stage, "Panels Follow Renderers");
                    stage.panelsFollowRenderers = true;
                    EditorUtility.SetDirty(stage);
                    apply = true;
                }
            }
            else if (!group.moves && !stage.UsesBakedStatic(panel))
                rebake = LedGiInspectorUI.Warning("The shadows of the static objects are not in the light of this group yet. Mark the walls, the floor and so on Static, then bake the weights.",
                    LedGiInspectorUI.RebakeLabel, LedGiInspectorUI.RebakeTip, !playing);
            else if (!group.moves && !stage.PanelsMatchRenderers())
                rebake = LedGiInspectorUI.Warning("The group, or another panel of the stage, was moved. Its light stays where it was baked until the weights are baked again.",
                    "Sync Panels And Re-bake", "Copy the layout from the scene, then bake the weights again.", !playing);
        }
        int outside = 0, unread = 0;
        for (int i = 0; i < group.leds.Count; i++)
        {
            Renderer r = group.leds[i].renderer;
            if (r != null && group.moves && !r.transform.IsChildOf(group.transform))
                outside++;
            var filter = r != null ? r.GetComponent<MeshFilter>() : null;
            if (filter == null || filter.sharedMesh == null)
                unread++;
            float lost = group.LostSurface(i);
            if (lost > 0.25f && r != null)
                LedGiInspectorUI.Warning("LED " + i + " (" + r.name + "): " + Mathf.RoundToInt(lost * 100f) + " % of its surface gives no light, because its UVs overlap (a cube that shows the whole image on every side, say). Give every part its own place in the UVs, or split the mesh.");
        }
        if (outside > 0)
            LedGiInspectorUI.Warning(outside + " of the LEDs are not below this object, so they do not move with it. Make them its children.");
        if (unread > 0)
            LedGiInspectorUI.Warning(unread + " of the entries have no mesh renderer with a mesh, so they give no light.");

        using (new EditorGUI.DisabledScope(playing))
        {
            EditorGUI.BeginChangeCheck();
            LedGiInspectorUI.Field(P("stage"));
            LedGiInspectorUI.Field(P("moves"));
            if (EditorGUI.EndChangeCheck())
            {
                if (stage != null && P("stage").objectReferenceValue != stage)
                {
                    Undo.RecordObject(stage, "Change LED Group Stage");
                    group.Detach();
                    EditorUtility.SetDirty(stage);
                    panel = null;
                }
                apply = true;
            }
        }
        if (panel != null)
        {
            EditorGUI.BeginChangeCheck();
            float brightness = EditorGUILayout.Slider(new GUIContent("Brightness", "Brightness of the light of the whole group (0 to 1)."), panel.brightness, 0f, 1f);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(stage, "LED Group Brightness");
                panel.brightness = brightness;
                EditorUtility.SetDirty(stage);
                stage.UpdateNow();
            }
        }

        if (LedGiInspectorUI.Section("group.leds", "LEDs"))
            apply |= Leds(group, playing);

        bool changed = serializedObject.ApplyModifiedProperties();
        EditorGUILayout.Space(6f);
        using (new EditorGUI.DisabledScope(playing || group.stage == null))
            apply |= GUILayout.Button(new GUIContent("Apply", ApplyTip));

        if (apply && group.stage != null && !playing)
        {
            Undo.RecordObjects(new Object[] { group, group.stage }, "Apply LED Group");
            group.Apply();
            EditorUtility.SetDirty(group);
            EditorUtility.SetDirty(group.stage);
            checkedAt = double.MinValue;
            SceneView.RepaintAll();
        }
        else if (changed && stage != null && stage.isActiveAndEnabled)
        {
            stage.UpdateNow();
            SceneView.RepaintAll();
        }
        if (rebake)
        {
            EditorApplication.delayCall += () => LedGiInspectorUI.Rebake(stage, true);
            GUIUtility.ExitGUI();
        }
    }

    // The list of the LEDs. Returns true when the tiles have to be shared out again.
    private bool Leds(LedGiPanelGroup group, bool playing)
    {
        bool apply = false;
        SerializedProperty list = P("leds");
        using (new EditorGUILayout.HorizontalScope())
        using (new EditorGUI.DisabledScope(playing))
        {
            if (GUILayout.Button(new GUIContent("Add Children", "Add the renderers below this object that look like LEDs: the LedGi/Led shader, a shader with a LedGiImage pass, an unlit one, or one with emission.")))
            {
                serializedObject.ApplyModifiedProperties();
                Undo.RecordObject(group, "Add LEDs");
                apply = group.AddChildren() > 0;
                serializedObject.Update();
            }
            if (GUILayout.Button(new GUIContent("Add Empty", "Add an entry and assign its renderer by hand.")))
            {
                int at = list.arraySize++;
                SerializedProperty led = list.GetArrayElementAtIndex(at);
                led.FindPropertyRelative("renderer").objectReferenceValue = null;
                led.FindPropertyRelative("material").intValue = 0;
                led.FindPropertyRelative("image").objectReferenceValue = null;
                led.FindPropertyRelative("brightness").floatValue = 1f;
                led.FindPropertyRelative("twoSided").boolValue = false;
                led.FindPropertyRelative("tiles").vector2IntValue = Vector2Int.zero;
                apply = true;
            }
            if (GUILayout.Button(new GUIContent("Clear", "Take all LEDs out of the list (the objects stay).")))
            {
                list.ClearArray();
                apply = true;
            }
        }

        var tiles = new Dictionary<int, Vector2Int>();
        foreach (LedGiPanelGroup.Cell cell in group.Cells)
            tiles[cell.led] = cell.tiles.size;
        int remove = -1;
        bool scrolls = list.arraySize > 14;
        if (scrolls)
            scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.Height(400f));
        // one line per LED, the rest of its settings when it is opened
        for (int i = 0; i < list.arraySize; i++)
        {
            SerializedProperty led = list.GetArrayElementAtIndex(i);
            using (new EditorGUILayout.HorizontalScope())
            {
                Rect arrow = GUILayoutUtility.GetRect(34f, EditorGUIUtility.singleLineHeight, GUILayout.Width(34f));
                led.isExpanded = EditorGUI.Foldout(arrow, led.isExpanded, i.ToString(), true);
                using (new EditorGUI.DisabledScope(playing))
                {
                    EditorGUI.BeginChangeCheck();
                    EditorGUILayout.PropertyField(led.FindPropertyRelative("renderer"), GUIContent.none, GUILayout.MinWidth(80f));
                    apply |= EditorGUI.EndChangeCheck();
                    GUILayout.Label(new GUIContent(tiles.TryGetValue(i, out Vector2Int t) ? t.x + " x " + t.y : "-", "Tiles of this LED."), EditorStyles.miniLabel, GUILayout.Width(44f));
                    if (GUILayout.Button(new GUIContent("-", "Take this LED out of the group (the object stays)."), EditorStyles.miniButton, GUILayout.Width(20f)))
                        remove = i;
                }
            }
            if (!led.isExpanded)
                continue;
            using (new EditorGUI.IndentLevelScope(2))
            {
                EditorGUILayout.PropertyField(led.FindPropertyRelative("image"), ImageLabel);
                EditorGUILayout.PropertyField(led.FindPropertyRelative("brightness"), BrightnessLabel);
                using (new EditorGUI.DisabledScope(playing))
                {
                    EditorGUI.BeginChangeCheck();
                    EditorGUILayout.PropertyField(led.FindPropertyRelative("twoSided"), TwoSidedLabel);
                    EditorGUILayout.PropertyField(led.FindPropertyRelative("tiles"), TilesLabel);
                    EditorGUILayout.PropertyField(led.FindPropertyRelative("material"), MaterialLabel);
                    apply |= EditorGUI.EndChangeCheck();
                }
            }
        }
        if (scrolls)
            EditorGUILayout.EndScrollView();
        if (remove >= 0)
        {
            list.DeleteArrayElementAtIndex(remove);
            apply = true;
        }
        return apply;
    }
}
