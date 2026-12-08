using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Builds a Windows player of the Show scene (with LedGiSampleDemoControls: switches and a free camera).
/// The shaders that the scripts look up by name are added to the Always Included Shaders for the build only.
/// </summary>
public static class LedGiSampleDemoBuild
{
    private const string ScenePath = "Assets/_LedGiSample/Scenes/LedGiSampleShow.unity";
    private const string OutputPath = "Builds/ShowDemo/LedGiShowDemo.exe";
    private static readonly string[] ShaderNames = { "Hidden/LedGiSample/Depth", "Hidden/LedGiSample/Fog" };

    [MenuItem("Tools/LedGiSample/Build Show Demo (Windows)")]
    public static void Build()
    {
        var settings = new SerializedObject(GraphicsSettings.GetGraphicsSettings());
        SerializedProperty included = settings.FindProperty("m_AlwaysIncludedShaders");
        var before = new List<Object>();
        for (int i = 0; i < included.arraySize; i++)
            before.Add(included.GetArrayElementAtIndex(i).objectReferenceValue);
        foreach (string name in ShaderNames)
        {
            Shader shader = Shader.Find(name);
            if (shader == null || before.Contains(shader))
                continue;
            included.InsertArrayElementAtIndex(included.arraySize);
            included.GetArrayElementAtIndex(included.arraySize - 1).objectReferenceValue = shader;
        }
        settings.ApplyModifiedPropertiesWithoutUndo();

        try
        {
            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = OutputPath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            };
            BuildSummary summary = BuildPipeline.BuildPlayer(options).summary;
            Debug.Log("LedGiSample demo build: " + summary.result + ", " + (summary.totalSize / (1024 * 1024)) + " MB, " + summary.outputPath);
        }
        finally
        {
            settings.Update();
            included = settings.FindProperty("m_AlwaysIncludedShaders");
            included.arraySize = before.Count;
            for (int i = 0; i < before.Count; i++)
                included.GetArrayElementAtIndex(i).objectReferenceValue = before[i];
            settings.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
