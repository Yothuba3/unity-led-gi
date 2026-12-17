// Place Assets/Suiro in a Unity 6 URP project. Only this file depends on UnityEditor.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Suiro
{
    internal sealed class SuiroBuilder
    {
        const string Menu = "Tools/Suiro/Create Walkthrough";
        const string Root = "Assets/Suiro";
        const string Data = Root + "/Data/Pavilion.bytes";
        const string Output = Root + "/Generated";
        const float EyeHeight = 1.62f;

        static readonly string[] StoneAndWood = { "Marble", "Oak", "Concrete" };
        static readonly string[] Media = {
            "Tide", "Root", "Bloom", "Cascade", "Horizon",
            "Pond", "Medusa", "Maple", "Sun", "Orbit"
        };
        static readonly float[] Modes = { 1, 2, 2, 3, 4, 5, 6, 7, 8, 9 };
        readonly Dictionary<string, Material> materials = new Dictionary<string, Material>();
        readonly Dictionary<string, Transform> groups = new Dictionary<string, Transform>();
        string folder;

        [MenuItem(Menu, true)]
        static bool Available() => !EditorApplication.isPlayingOrWillChangePlaymode && !EditorApplication.isCompiling;

        [MenuItem(Menu)]
        static void Create()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            try { new SuiroBuilder().Build(); }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorUtility.ClearProgressBar();
                EditorUtility.DisplayDialog("Suiro", e.Message + "\n\nSee the Console for details.", "OK");
            }
            finally { EditorUtility.ClearProgressBar(); }
        }

        static string NewFolder(string parent, string name)
        {
            // Unity automatically adds a suffix if a previous build exists.
            string path = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder(parent, name));
            if (string.IsNullOrEmpty(path)) throw new IOException("Could not create " + parent + "/" + name);
            return path;
        }

        static Shader RequireShader(string name)
        {
            Shader shader = Shader.Find(name);
            if (!shader || !shader.isSupported)
                throw new InvalidOperationException("Shader unavailable: " + name + ". Use an active Unity 6 URP project.");
            return shader;
        }

        void Build()
        {
            if (!File.Exists(Data)) throw new FileNotFoundException("Missing " + Data);
            Shader lit = RequireShader("Universal Render Pipeline/Lit");
            Shader unlit = RequireShader("Universal Render Pipeline/Unlit");
            Shader led = RequireShader("Suiro/LED");
            using var file = File.OpenRead(Data);
            using var reader = new BinaryReader(file, Encoding.UTF8);
            if (reader.ReadUInt32() != 0x31495553u) throw new InvalidDataException("Expected SUI1 geometry.");
            int count = reader.ReadInt32();
            if (count < 1 || count > 100000) throw new InvalidDataException("Invalid mesh count.");

            EditorUtility.DisplayProgressBar("Suiro", "Preparing materials", 0.02f);
            if (!AssetDatabase.IsValidFolder(Output)) NewFolder(Root, "Generated");
            folder = NewFolder(Output, "Walkthrough");
            NewFolder(folder, "Materials");
            NewFolder(folder, "Meshes");
            CreateMaterials(lit, unlit, led);

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            // Only the new scene is affected. No pipeline, quality or lighting assets are modified.
            RenderSettings.skybox = null;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = Color.black;
            RenderSettings.fog = false;
            for (int i = 0; i < count; ++i)
            {
                if (i % 8 == 0)
                    EditorUtility.DisplayProgressBar("Suiro", $"Mesh {i + 1} / {count}", .12f + .84f * i / count);
                ReadObject(reader, i);
            }
            CreateRig(reader);
            if (file.Position != file.Length) throw new InvalidDataException("Unexpected trailing geometry data.");
            string path = folder + "/Suiro.unity";
            if (!EditorSceneManager.SaveScene(scene, path)) throw new IOException("Could not save " + path);
            EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<SceneAsset>(path));
            Debug.Log($"Suiro | Created {path} with {count} meshes. Press Play, then click the Game view.");
        }

        // Keep non-power-of-two panoramic canvases at their authored aspect and resolution.
        static Texture2D Art(string key, bool normal = false, bool screen = false)
        {
            string path = Root + "/Art/" + key + (normal ? "_N" : "") + ".png";
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) throw new FileNotFoundException("Missing " + path);
            TextureImporterType type = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            var u = !screen || key == "Cascade" || key == "Root" || key == "Bloom" ||
                    key == "Maple" || key == "Sun" || key == "Orbit"
                ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            var v = !screen || key == "Cascade" ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            var compression = screen ? TextureImporterCompression.Uncompressed : TextureImporterCompression.CompressedHQ;
            if (importer.textureType != type || importer.sRGBTexture != !normal ||
                (normal && importer.convertToNormalmap) || importer.npotScale != TextureImporterNPOTScale.None ||
                importer.maxTextureSize != 4096 || !importer.mipmapEnabled ||
                importer.wrapModeU != u || importer.wrapModeV != v || importer.textureCompression != compression ||
                importer.filterMode != FilterMode.Trilinear || importer.anisoLevel != 8)
            {
                importer.textureType = type;
                importer.sRGBTexture = !normal;
                if (normal) importer.convertToNormalmap = false;
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.maxTextureSize = 4096;
                importer.mipmapEnabled = true;
                importer.wrapModeU = u;
                importer.wrapModeV = v;
                importer.textureCompression = compression;
                importer.filterMode = FilterMode.Trilinear;
                importer.anisoLevel = 8;
                importer.SaveAndReimport();
            }
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (!tex) throw new IOException("Could not import " + path);
            return tex;
        }

        void CreateMaterials(Shader lit, Shader unlit, Shader led)
        {
            void Finish(string key, Material mat)
            {
                mat.name = key;
                AssetDatabase.CreateAsset(mat, folder + "/Materials/" + key + ".mat");
                materials.Add(key, mat);
            }

            void Solid(string key, Color color, float metallic, float smoothness, bool mapped = false)
            {
                var mat = new Material(lit);
                mat.SetColor("_BaseColor", color);
                mat.SetFloat("_Metallic", metallic);
                mat.SetFloat("_Smoothness", smoothness);
                if (mapped)
                {
                    mat.SetTexture("_BaseMap", Art(key));
                    mat.SetTexture("_BumpMap", Art(key, normal: true));
                    mat.EnableKeyword("_NORMALMAP");
                }
                Finish(key, mat);
            }

            foreach (string key in StoneAndWood)
                Solid(key, Color.white, 0f, key == "Marble" ? .68f : key == "Oak" ? .33f : .20f, true);
            Solid("Steel", new Color(.19f, .20f, .22f), .80f, .47f);
            Solid("Joint", new Color(.037f, .041f, .048f), .04f, .22f);
            Solid("Brass", new Color(.78f, .62f, .41f), .84f, .59f);
            Solid("Alloy", new Color(.56f, .58f, .61f), .82f, .52f);
            Solid("Slate", new Color(.20f, .21f, .23f), .06f, .30f);
            Solid("Chalk", new Color(.88f, .86f, .80f), 0f, .32f);
            var guide = new Material(unlit);
            guide.SetColor("_BaseColor", new Color(.84f, .68f, .47f));
            Finish("Guide", guide);
            // Static points, reeds and edge markers follow blackout. Only route indicators stay on.
            var accent = new Material(led);
            accent.SetColor("_EmissionColor", new Color(.86f, .55f, .25f));
            accent.SetFloat("_Pitch", 0f);
            accent.SetVector("_Cabinet", Vector4.zero);
            Finish("Accent", accent);

            for (int i = 0; i < Media.Length; ++i)
            {
                string key = Media[i];
                var mat = new Material(led);
                mat.SetTexture("_BaseMap", Art(key, screen: true));
                mat.SetColor("_EmissionColor", Color.white);
                mat.SetFloat("_Gain", 3f);
                mat.SetFloat("_Mode", Modes[i]);
                float speedU = key == "Maple" ? .044f : key == "Orbit" ? .027f : 0f;
                mat.SetVector("_Scroll", new Vector4(speedU, key == "Cascade" ? .11f : 0f, 0f, 0f));
                mat.SetFloat("_Pitch", .0039f);
                mat.SetVector("_Cabinet", new Vector4(key == "Tide" ? .32f : .50f, .50f, .0007f, 0));
                if (key == "Medusa")
                {
                    // Each veil adds its luminous details while revealing the displays behind it.
                    mat.SetFloat("_SrcBlend", (float)BlendMode.One);
                    mat.SetFloat("_DstBlend", (float)BlendMode.One);
                    mat.SetFloat("_ZWrite", 0f);
                    mat.SetFloat("_Cull", (float)CullMode.Off);
                    mat.SetOverrideTag("RenderType", "Transparent");
                    mat.renderQueue = (int)RenderQueue.Transparent;
                }
                Finish(key, mat);
            }
        }

        static Vector3 Read3(BinaryReader r) => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        static Vector2 Read2(BinaryReader r) => new Vector2(r.ReadSingle(), r.ReadSingle());

        void ReadObject(BinaryReader r, int number)
        {
            string group = r.ReadString(), label = r.ReadString(), key = r.ReadString();
            if (!materials.TryGetValue(key, out var mat)) throw new InvalidDataException("Unknown material " + key);
            byte collision = r.ReadByte();
            int n = r.ReadInt32(), k = r.ReadInt32();
            if (collision > 1 || n < 3 || k < 3 || k % 3 != 0 ||
                40L * n + 4L * k > r.BaseStream.Length - r.BaseStream.Position)
                throw new InvalidDataException("Invalid geometry header for " + label);
            var positions = new Vector3[n];
            var normals = new Vector3[n];
            var uv = new Vector2[n];
            var metres = new Vector2[n];
            var triangles = new int[k];
            for (int i = 0; i < n; ++i)
            {
                positions[i] = Read3(r);
                normals[i] = Read3(r);
                uv[i] = Read2(r);
                metres[i] = Read2(r);
            }
            for (int i = 0; i < k; ++i)
            {
                int index = r.ReadInt32();
                if ((uint)index >= (uint)n) throw new InvalidDataException("Invalid vertex index in " + label);
                triangles[i] = index;
            }
            var mesh = new Mesh {
                name = label,
                indexFormat = n > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16,
                vertices = positions, normals = normals, uv = uv, uv2 = metres, triangles = triangles
            };
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            AssetDatabase.CreateAsset(mesh, $"{folder}/Meshes/{number:D4}_{key}.asset");

            if (!groups.TryGetValue(group, out var parent))
                groups[group] = parent = new GameObject(group).transform;
            var part = new GameObject(label);
            part.transform.SetParent(parent, false);
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = part.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = mat;
            if (key == "Medusa") renderer.shadowCastingMode = ShadowCastingMode.Off;
            if (collision == 1)
            {
                Mesh shape = mesh;
                if (key == "Medusa")
                {
                    // Preserve a single additive render surface. The contact mesh has a second
                    // shell 12 mm behind it so the user can approach from either direction.
                    var points = new Vector3[n * 2];
                    var indices = new int[k * 2];
                    Array.Copy(positions, points, n);
                    Array.Copy(triangles, indices, k);
                    for (int i = 0; i < n; i++) points[i+n] = positions[i] - normals[i] * .012f;
                    for (int i = 0; i < k; i++) indices[k+i] = n + triangles[k-1-i];
                    shape = new Mesh { name = label + " contact", vertices = points, triangles = indices };
                    shape.RecalculateBounds();
                    AssetDatabase.CreateAsset(shape, $"{folder}/Meshes/{number:D4}_{key}_contact.asset");
                }
                part.AddComponent<MeshCollider>().sharedMesh = shape;
            }
            if (Array.IndexOf(Media, key) >= 0)
            {
                var display = part.AddComponent<SuiroDisplay>();
                display.exhibit = group;
                display.media = key;
            }
        }

        static void CreateRig(BinaryReader r)
        {
            int count = r.ReadInt32();
            if (count != 8) throw new InvalidDataException("Expected eight gallery viewpoints.");
            var gallery = new GameObject("Viewpoints").transform;
            var views = new Transform[count];
            for (int i = 0; i < count; ++i)
            {
                var pose = new GameObject(r.ReadString()).transform;
                pose.SetParent(gallery, false);
                Vector3 eye = Read3(r), target = Read3(r);
                pose.SetPositionAndRotation(eye, Quaternion.LookRotation(target - eye));
                views[i] = pose;
            }
            var rig = new GameObject("Walkthrough");
            rig.transform.SetPositionAndRotation(views[0].position - Vector3.up * EyeHeight,
                Quaternion.Euler(0f, views[0].eulerAngles.y, 0f));
            var body = rig.AddComponent<CharacterController>();
            body.height = 1.8f;
            body.radius = .25f;
            body.center = new Vector3(0f, .9f, 0f);
            body.minMoveDistance = 0f;
            body.skinWidth = .03f;
            body.stepOffset = .015f;
            var eyeObject = new GameObject("Main Camera") { tag = "MainCamera" };
            eyeObject.transform.SetParent(rig.transform, false);
            eyeObject.transform.SetPositionAndRotation(views[0].position, views[0].rotation);
            var camera = eyeObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.nearClipPlane = .035f;
            camera.farClipPlane = 140f;
            camera.fieldOfView = 68f;
            camera.allowHDR = true;
            eyeObject.AddComponent<AudioListener>();
            var walk = rig.AddComponent<SuiroWalk>();
            walk.eye = eyeObject.transform;
            walk.viewpoints = views;
            rig.AddComponent<SuiroPlayback>();
        }
    }
}
