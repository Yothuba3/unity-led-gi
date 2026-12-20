using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Shadows in the LED light without a shadow map per LED. Every pixel sends a fixed number of rays to the LED tiles that
/// light it the most right now, and the light of the tiles that are hidden is taken away. With a GPU that has ray tracing
/// hardware the rays meet the meshes themselves, also skinned ones; without it the objects are written into voxels
/// every frame. The number of rays does not grow with the number of LEDs, and the LEDs may have any shape.
/// One component serves all the active areas a camera sees. The objects that cast these shadows are listed in Movers;
/// what stands still is baked into the weights (Bake Static), or blocks by rays as well (Building).
/// The surfaces need nothing: LedGiSampleLight (and so the package's shaders and sub graphs) multiplies the result in.
/// </summary>
[ExecuteAlways]
[DefaultExecutionOrder(100)] // after the areas
[DisallowMultipleComponent]
[AddComponentMenu("LED Panel GI/LedGi Traced Shadows")]
public sealed class LedGiTracedShadows : MonoBehaviour
{
    public enum Rays { Auto, Voxels }

    [Tooltip("LedGiTracedShadows.compute")]
    public ComputeShader compute;
    [Tooltip("LedGiTracedShadowsHardware.compute. Only used if the GPU has ray tracing hardware.")]
    public ComputeShader hardware;
    [Tooltip("Auto: the ray tracing hardware if the GPU has it, else voxels.")]
    public Rays technique = Rays.Auto;
    [Tooltip("Hidden/LedGi/TracedVoxelize")]
    public Shader voxelize;
    [Tooltip("Nothing baked: the building blocks the light by rays too, and the weights of the areas are worked out on the GPU at the start. Only with the ray tracing hardware, in play mode.")]
    public bool building;
    [Tooltip("How much of the earlier frames is kept without baked shadows.")]
    [Range(0f, 0.98f)] public float buildingHistory = 0.8f;
    [Tooltip("Objects that cast these shadows: every renderer below them.")]
    public List<GameObject> movers = new List<GameObject>();
    [Tooltip("Share of the light on the surfaces that comes straight from the LEDs. The rest stands for the light between the walls, which the moving objects do not block.")]
    [Range(0f, 1f)] public float directShare = 0.9f;
    [Range(1, 16)] public int rays = 4;
    [Tooltip("The shadows are made at the resolution of the screen divided by this.")]
    [Range(1, 4)] public int downscale = 2;
    [Tooltip("Size of the small voxels (m). The large ones are four times as big.")]
    [Min(0.01f)] public float voxel = 0.05f;
    [Tooltip("How much of the earlier frames is kept.")]
    [Range(0f, 0.98f)] public float history = 0.6f;
    [Range(0, 4)] public int blurs = 3;

    /// <summary>False: the objects let all the light through.</summary>
    public bool Shown { get; set; } = true;

    public static readonly Vector3Int Size = new Vector3Int(256, 96, 256);
    public const int MaxTiles = 2048;  // MAX_TILES in LedGiTracedShadows.hlsl, with LEDGI_TRACED_MOST_TILES
    public const int ManyTiles = 1024; // ... with LEDGI_TRACED_MANY_TILES
    public const int FewTiles = 256;   // ... and without either

    /// <summary>For tests: position, normal and blocked share of every frame.</summary>
    public static System.Action<CommandBuffer, RenderTargetIdentifier[]> Probe;

    /// <summary>x: how fast voxels stop the light, y: trims the soft rim the filter adds around them, z: start off the surface (voxels).</summary>
    public static Vector4 Tune = new Vector4(0.5f, 0.2f, 1.5f, 0f);

    /// <summary>For tests: 0 nothing, 1 voxels, 2 rays, 3 everything.</summary>
    public static int Stages = 3;

    // Chooses the kernels that hold as many tiles as the area has.
    private static void HoldTiles(CommandBuffer c, ComputeShader cs, LedGiArea area)
    {
        c.SetKeyword(cs, new LocalKeyword(cs, "LEDGI_TRACED_MANY_TILES"), area.TileCount > FewTiles && area.TileCount <= ManyTiles);
        c.SetKeyword(cs, new LocalKeyword(cs, "LEDGI_TRACED_MOST_TILES"), area.TileCount > ManyTiles);
    }

    // Pixels along a side of a group that chooses the tiles together (GROUP in the compute shader).
    private static int Group(LedGiArea area) => area.TileCount > FewTiles ? 8 : 4;
    private const int Mips = 5;
    private static readonly UnityEngine.Profiling.CustomSampler // also on the GPU in the profiler
        Obstacles = UnityEngine.Profiling.CustomSampler.Create("Traced Obstacles", true),
        Tracing = UnityEngine.Profiling.CustomSampler.Create("Traced Rays", true),
        Cleaning = UnityEngine.Profiling.CustomSampler.Create("Traced Clean", true);
    private static readonly int ResultId = Shader.PropertyToID("_LedGiTraced");
    private static readonly int ParamsId = Shader.PropertyToID("_LedGiTracedParams");

    private sealed class PerCamera
    {
        public RTHandle history, next;
        public Matrix4x4 viewProjection;
        public int width, height, frame;
    }

    private sealed class Samples
    {
        public ComputeBuffer buffer;
        public Object weights;
        public Matrix4x4[] at;
    }

    // What an area was like before Building took its baked weights away.
    private sealed class Baked
    {
        public Texture2D weights;
        public bool follows;
        public bool[] bakeStatic;
    }

    private readonly Dictionary<Camera, PerCamera> views = new Dictionary<Camera, PerCamera>();
    private readonly Dictionary<LedGiArea, Samples> samples = new Dictionary<LedGiArea, Samples>();
    private readonly List<Renderer> renderers = new List<Renderer>(), found = new List<Renderer>();
    private readonly List<Bounds> bounds = new List<Bounds>();
    private readonly List<int> subMeshes = new List<int>();
    private readonly List<Material> slots = new List<Material>();
    private readonly HashSet<Renderer> inScene = new HashSet<Renderer>(), leaving = new HashSet<Renderer>();
    private readonly Dictionary<LedGiArea, Baked> bakedWeights = new Dictionary<LedGiArea, Baked>();
    private bool inBuilding;
    private readonly List<LedGiArea> areas = new List<LedGiArea>();
    private readonly Plane[] planes = new Plane[6];
    private RayTracingAccelerationStructure scene; // the objects, with the ray tracing hardware
    private RenderTexture count, occ0, occ1, dummy;
    private Material material;
    private Pass pass;
    private bool gathered, built;
    private Bounds all;

#if UNITY_EDITOR
    private void Reset()
    {
        const string folder = LedGiPackage.Root + "/Shaders/";
        compute = UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>(folder + "LedGiTracedShadows.compute");
        hardware = UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>(folder + "LedGiTracedShadowsHardware.compute");
        voxelize = UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>(folder + "LedGiTracedVoxelize.shader");
    }
#endif

    private void Update() => SwitchWeights(Building);

    private void OnEnable()
    {
        RenderPipelineManager.beginCameraRendering += Begin;
        RenderPipelineManager.endCameraRendering += End;
    }

    private void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= Begin;
        RenderPipelineManager.endCameraRendering -= End;
        if (Application.isPlaying)
            SwitchWeights(false);
        Shader.SetGlobalVector(ParamsId, Vector4.zero);
        foreach (PerCamera v in views.Values)
        {
            v.history?.Release();
            v.next?.Release();
        }
        foreach (Samples s in samples.Values)
            s.buffer.Release();
        views.Clear();
        samples.Clear();
        FreeVoxels();
        scene?.Dispose();
        scene = null;
        inScene.Clear();
        inBuilding = false;
        if (material != null)
            DestroyImmediate(material);
    }

    /// <summary>The rays are answered by the ray tracing hardware of the GPU.</summary>
    public bool UsesHardware => technique == Rays.Auto && hardware != null && SystemInfo.supportsInlineRayTracing;

    /// <summary>The shadows of the building come from rays as well; no baked weights are in use.</summary>
    public bool Building => building && UsesHardware && Application.isPlaying;

    // Takes the baked weights out of the areas, or puts them back.
    private void SwitchWeights(bool own)
    {
        if (own == (bakedWeights.Count > 0))
            return;
        if (own)
        {
            foreach (LedGiArea area in FindObjectsByType<LedGiArea>(FindObjectsSortMode.None))
            {
                var was = new Baked { weights = area.weights, follows = area.panelsFollowRenderers, bakeStatic = new bool[area.panels.Count] };
                for (int i = 0; i < area.panels.Count; i++)
                {
                    was.bakeStatic[i] = area.panels[i].bakeStatic;
                    area.panels[i].bakeStatic = false;
                }
                bakedWeights[area] = was;
                area.weights = null;
                area.panelsFollowRenderers = true; // the package works the weights out itself, without shadows
                area.Rebuild();
                area.UpdateNow();
            }
        }
        else
        {
            foreach (KeyValuePair<LedGiArea, Baked> pair in bakedWeights)
            {
                LedGiArea area = pair.Key;
                if (area == null)
                    continue;
                area.weights = pair.Value.weights;
                area.panelsFollowRenderers = pair.Value.follows;
                for (int i = 0; i < area.panels.Count && i < pair.Value.bakeStatic.Length; i++)
                    area.panels[i].bakeStatic = pair.Value.bakeStatic[i];
                area.Rebuild();
                area.UpdateNow();
            }
            bakedWeights.Clear();
        }
        ResetHistory();
    }

    private void FreeVoxels()
    {
        foreach (RenderTexture t in new[] { count, occ0, occ1, dummy })
        {
            if (t == null)
                continue;
            t.Release();
            DestroyImmediate(t);
        }
        count = occ0 = occ1 = dummy = null;
    }

    // The areas whose light can be seen: what moves elsewhere need not be looked at.
    private void FindAreas(Camera cam)
    {
        GeometryUtility.CalculateFrustumPlanes(cam, planes);
        areas.Clear();
        foreach (LedGiArea area in LedGiArea.LitAreas)
        {
            if (area.Ready && area.CurrentWeights != null && area.intensity > 0f && area.panels.Count > 0
                && area.TileCount <= MaxTiles && GeometryUtility.TestPlanesAABB(planes, Box(area)))
                areas.Add(area);
        }
    }

    private static Bounds Box(LedGiArea area) => new Bounds(area.volumeMin + area.volumeSize * 0.5f, area.volumeSize);

    private bool InAreas(Bounds b)
    {
        foreach (LedGiArea area in areas)
        {
            if (Box(area).Intersects(b))
                return true;
        }
        return false;
    }

    private void AddInstance(Renderer r, int count)
    {
        var flags = new RayTracingSubMeshFlags[count];
        for (int m = 0; m < count; m++)
            flags[m] = RayTracingSubMeshFlags.Enabled | RayTracingSubMeshFlags.ClosestHitOnly;
        scene.AddInstance(r, flags, false);
    }

    // Keeps the structure up to date: who came into the areas, who left them, who moved.
    private void CollectMeshes()
    {
        if (count != null)
            FreeVoxels();
        scene ??= new RayTracingAccelerationStructure(new RayTracingAccelerationStructure.Settings(
            RayTracingAccelerationStructure.ManagementMode.Manual, RayTracingAccelerationStructure.RayTracingModeMask.Everything, ~0));
        if (Building != inBuilding)
        {
            inBuilding = Building;
            scene.ClearInstances();
            inScene.Clear();
            if (inBuilding)
            {
                foreach (MeshRenderer r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
                {
                    if (!r.enabled || r.shadowCastingMode == ShadowCastingMode.Off || movers.Exists(m => m != null && r.transform.IsChildOf(m.transform)))
                        continue;
                    r.GetSharedMaterials(slots);
                    AddInstance(r, slots.Count);
                }
            }
        }
        leaving.Clear();
        leaving.UnionWith(inScene);
        for (int i = 0; i < renderers.Count; i++)
        {
            Renderer r = renderers[i];
            leaving.Remove(r);
            if (!inScene.Add(r))
            {
                scene.UpdateInstanceTransform(r);
                continue;
            }
            if (r is SkinnedMeshRenderer)
                r.rayTracingMode = UnityEngine.Experimental.Rendering.RayTracingMode.DynamicGeometry;
            AddInstance(r, subMeshes[i]);
        }
        bool gone = false;
        foreach (Renderer r in leaving)
        {
            inScene.Remove(r);
            if (r != null)
                scene.RemoveInstance(r);
            else
                gone = true; // destroyed: it cannot be named any more
        }
        if (gone)
        {
            inBuilding = !Building; // all again
            CollectMeshes();
        }
    }

    /// <summary>Forgets the earlier frames (after a jump of the camera).</summary>
    public void ResetHistory()
    {
        foreach (PerCamera v in views.Values)
            v.frame = 0;
    }

    private static RenderTexture Make3D(GraphicsFormat format, bool mips)
    {
        var t = new RenderTexture(Size.x, Size.y, 0, format)
        {
            dimension = TextureDimension.Tex3D, volumeDepth = Size.z, enableRandomWrite = true, useMipMap = mips, autoGenerateMips = false,
            filterMode = mips ? FilterMode.Trilinear : FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave,
        };
        t.Create();
        return t;
    }

    // Once for a camera: who is in the areas that can be seen.
    private void Gather(Camera cam)
    {
        if (gathered)
            return;
        gathered = true;
        renderers.Clear();
        bounds.Clear();
        subMeshes.Clear();
        all = default;
        FindAreas(cam);
        foreach (GameObject go in movers)
        {
            if (go == null || !go.activeInHierarchy)
                continue;
            go.GetComponentsInChildren(found);
            foreach (Renderer r in found)
            {
                if (!r.enabled || r.shadowCastingMode == ShadowCastingMode.Off)
                    continue;
                Bounds b = r.bounds;
                if (!InAreas(b))
                    continue;
                if (renderers.Count == 0)
                    all = b;
                else
                    all.Encapsulate(b);
                r.GetSharedMaterials(slots);
                renderers.Add(r);
                bounds.Add(b);
                subMeshes.Add(slots.Count);
            }
        }
        if (UsesHardware && (renderers.Count > 0 || Building))
            CollectMeshes();
    }

    private void BuildScene(CommandBuffer c)
    {
        if (built)
            return;
        built = true;
        c.BeginSample(Obstacles);
        c.BuildRayTracingAccelerationStructure(scene);
        c.EndSample(Obstacles);
    }

    private void Begin(ScriptableRenderContext context, Camera cam)
    {
        Shader.SetGlobalVector(ParamsId, Vector4.zero);
        if (!Shown || compute == null || voxelize == null || cam.cameraType == CameraType.Preview || cam.cameraType == CameraType.Reflection)
            return;
        Gather(cam);
        if (renderers.Count == 0 && !Building)
            return; // nothing moves: no work at all
        if (!UsesHardware && count == null)
        {
            count = Make3D(GraphicsFormat.R32_UInt, false);
            occ0 = Make3D(GraphicsFormat.R8_UNorm, true);
            occ1 = Make3D(GraphicsFormat.R8_UNorm, true);
            dummy = new RenderTexture(Size.x * 4, Size.x * 4, 0, GraphicsFormat.R8_UNorm) { hideFlags = HideFlags.HideAndDontSave };
        }
        if (material == null)
            material = new Material(voxelize) { hideFlags = HideFlags.HideAndDontSave };
        if (pass == null)
            pass = new Pass();
        if (!views.TryGetValue(cam, out PerCamera view))
            views.Add(cam, view = new PerCamera());
        all.Expand(voxel * 2f);
        pass.Setup(this, view, all);
        cam.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(pass);
    }

    private void End(ScriptableRenderContext context, Camera cam)
    {
        Shader.SetGlobalVector(ParamsId, Vector4.zero);
        gathered = built = false;
    }

    /// <summary>
    /// The points the tiles of an area give light from, in world space: position and area vector, 4 a tile. In the order of
    /// the area's tiles (row by row through the panels side by side), as its weights have them.
    /// </summary>
    public static Vector4[] TilePoints(LedGiArea area)
    {
        int panels = area.panels.Count, perPanel = area.tilesX * area.tilesY, each = perPanel * LedGiPanelSamples.PerTile;
        var points = new Vector3[each];
        var vectors = new Vector3[each];
        var data = new Vector4[panels * each * 2];
        for (int i = 0; i < panels; i++)
        {
            LedGiArea.Panel p = area.panels[i];
            Transform anchor = p.Anchor;
            if (anchor != null && p.samplePositions != null && p.samplePositions.Length == each)
                LedGiPanelSamples.ToWorld(anchor.localToWorldMatrix, p.samplePositions, p.sampleAreas, points, vectors, 0);
            else
                LedGiPanelSamples.FromRectangle(p.origin, p.axisX, p.axisY, p.normal, area.tilesX, area.tilesY, points, vectors, 0);
            for (int t = 0; t < perPanel; t++)
            {
                int tile = t / area.tilesX * (area.tilesX * panels) + i * area.tilesX + t % area.tilesX;
                for (int s = 0; s < LedGiPanelSamples.PerTile; s++)
                {
                    int from = t * LedGiPanelSamples.PerTile + s, to = (tile * LedGiPanelSamples.PerTile + s) * 2;
                    data[to] = points[from];
                    data[to + 1] = vectors[from];
                }
            }
        }
        return data;
    }

    // The points are worked out again when the weights are others, or a panel has moved.
    private ComputeBuffer SamplesOf(LedGiArea area)
    {
        samples.TryGetValue(area, out Samples s);
        bool same = s != null && s.weights == area.CurrentWeights && s.at.Length == area.panels.Count;
        for (int i = 0; same && i < s.at.Length; i++)
        {
            Transform anchor = area.panels[i].Anchor;
            same = s.at[i] == (anchor != null ? anchor.localToWorldMatrix : Matrix4x4.identity);
        }
        if (same)
            return s.buffer;
        Vector4[] data = TilePoints(area);
        if (s == null || s.buffer.count != data.Length)
        {
            s?.buffer.Release();
            s = new Samples { buffer = new ComputeBuffer(data.Length, 16) };
            samples[area] = s;
        }
        s.weights = area.CurrentWeights;
        s.at = new Matrix4x4[area.panels.Count];
        for (int i = 0; i < s.at.Length; i++)
        {
            Transform anchor = area.panels[i].Anchor;
            s.at[i] = anchor != null ? anchor.localToWorldMatrix : Matrix4x4.identity;
        }
        s.buffer.SetData(data);
        return s.buffer;
    }

    /// <summary>Tiles along a row of the area's tiles (the panels side by side), and rows.</summary>
    private static Vector2Int TileGrid(LedGiArea area) => new Vector2Int(area.tilesX * area.panels.Count, area.tilesY);

    private static Vector4 Inverse(Vector3 v) => new Vector4(1f / Mathf.Max(v.x, 1e-4f), 1f / Mathf.Max(v.y, 1e-4f), 1f / Mathf.Max(v.z, 1e-4f));

    private sealed class Pass : ScriptableRenderPass
    {
        private LedGiTracedShadows owner;
        private PerCamera view;
        private Bounds bounds;
        private Bounds small;

        private sealed class Data
        {
            public Pass pass;
            public TextureHandle depth, normals, pos, nrm, a0, b0, a1, b1, result;
            public RenderTextureSubElement depthElement;
            public Camera cam;
            public Matrix4x4 vp;
            public int width, height;
        }

        public Pass()
        {
            renderPassEvent = RenderPassEvent.AfterRenderingPrePasses;
            ConfigureInput(ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Normal);
        }

        public void Setup(LedGiTracedShadows o, PerCamera v, Bounds b)
        {
            owner = o;
            view = v;
            bounds = b;
        }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
        {
            var resources = frame.Get<UniversalResourceData>();
            var camera = frame.Get<UniversalCameraData>();
            using (IUnsafeRenderGraphBuilder builder = graph.AddUnsafePass("LedGi Traced Shadows", out Data d))
            {
                d.pass = this;
                d.cam = camera.camera;
                d.width = camera.cameraTargetDescriptor.width;
                d.height = camera.cameraTargetDescriptor.height;
                d.vp = GL.GetGPUProjectionMatrix(camera.GetProjectionMatrix(), false) * camera.GetViewMatrix();
                int w = Groups(d.width, owner.downscale), h = Groups(d.height, owner.downscale);
                TextureHandle Make(string name, GraphicsFormat f) => builder.CreateTransientTexture(new TextureDesc(w, h) { colorFormat = f, enableRandomWrite = true, name = name });
                d.depth = resources.cameraDepthTexture;
                d.normals = resources.cameraNormalsTexture;
                // with depth priming (and in deferred) URP copies the depth into a color format
                d.depthElement = GraphicsFormatUtility.IsDepthFormat(d.depth.GetDescriptor(graph).format) ? RenderTextureSubElement.Depth : RenderTextureSubElement.Color;
                builder.UseTexture(d.depth);
                builder.UseTexture(d.normals);
                d.pos = Make("Traced Pos", GraphicsFormat.R32G32B32A32_SFloat);
                d.nrm = Make("Traced Nrm", GraphicsFormat.R16G16B16A16_SFloat);
                d.a0 = Make("Traced A0", GraphicsFormat.R16G16B16A16_SFloat);
                d.b0 = Make("Traced B0", GraphicsFormat.R16G16B16A16_SFloat);
                d.a1 = Make("Traced A1", GraphicsFormat.R16G16B16A16_SFloat);
                d.b1 = Make("Traced B1", GraphicsFormat.R16G16B16A16_SFloat);
                d.result = graph.CreateTexture(new TextureDesc(d.width, d.height) { colorFormat = GraphicsFormat.R8G8B8A8_UNorm, enableRandomWrite = true, name = "Traced Result" });
                builder.UseTexture(d.result, AccessFlags.Write);
                builder.SetGlobalTextureAfterPass(d.result, ResultId);
                builder.AllowPassCulling(false);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (Data data, UnsafeGraphContext ctx) => data.pass.Run(data, CommandBufferHelpers.GetNativeCommandBuffer(ctx.cmd)));
            }
        }

        private static int Groups(int n, int size) => (n + size - 1) / size;

        private void Run(Data d, CommandBuffer c)
        {
            ComputeShader cs = owner.compute;
            int w = Groups(d.width, owner.downscale), h = Groups(d.height, owner.downscale);
            Vector3 eye = d.cam.transform.position, forward = d.cam.transform.forward;

            if (Stages < 1)
                return;
            c.SetComputeIntParams(cs, "_VoxN", Size.x, Size.y, Size.z);
            bool mesh = owner.count == null;
            if (mesh)
                owner.BuildScene(c);
            else
                c.BeginSample(Obstacles);
            for (int level = 0; !mesh && level < 2; level++)
                Voxels(c, cs, level, eye, forward);
            if (!mesh)
                c.EndSample(Obstacles);

            if (Stages < 2)
                return;
            c.SetComputeVectorParam(cs, "_Tune", Tune);
            c.BeginSample(Tracing);
            if (view.width != w || view.height != h || view.history == null)
            {
                view.history?.Release();
                view.next?.Release();
                view.history = RTHandles.Alloc(w, h, GraphicsFormat.R16G16B16A16_SFloat, enableRandomWrite: true, filterMode: FilterMode.Bilinear, name: "Traced History");
                view.next = RTHandles.Alloc(w, h, GraphicsFormat.R16G16B16A16_SFloat, enableRandomWrite: true, filterMode: FilterMode.Bilinear, name: "Traced History");
                view.width = w;
                view.height = h;
                view.frame = 0;
            }
            c.SetComputeMatrixParam(cs, "_InvVP", d.vp.inverse);
            c.SetComputeMatrixParam(cs, "_PrevVP", view.viewProjection);
            c.SetComputeVectorParam(cs, "_CamPos", eye);
            c.SetComputeVectorParam(cs, "_CamFwd", forward);
            c.SetComputeIntParams(cs, "_Full", d.width, d.height, owner.downscale, 0);
            c.SetComputeIntParams(cs, "_Half", w, h);
            c.SetComputeIntParam(cs, "_Frame", view.frame);
            c.SetComputeIntParam(cs, "_Rays", owner.rays);
            c.SetComputeVectorParam(cs, "_MoverMin", bounds.min);
            c.SetComputeVectorParam(cs, "_MoverMax", bounds.max);
            int k = cs.FindKernel("Gather");
            c.SetComputeTextureParam(cs, k, "_DepthIn", d.depth, 0, d.depthElement);
            c.SetComputeTextureParam(cs, k, "_NormalsIn", d.normals);
            c.SetComputeTextureParam(cs, k, "_PosOut", d.pos);
            c.SetComputeTextureParam(cs, k, "_NrmOut", d.nrm);
            c.DispatchCompute(cs, k, Groups(w, 8), Groups(h, 8), 1);
            c.SetRenderTarget(d.a0);
            c.ClearRenderTarget(false, true, Color.clear);
            c.SetRenderTarget(d.b0);
            c.ClearRenderTarget(false, true, Color.clear);
            if (mesh)
            {
                cs = owner.hardware;
                c.SetComputeIntParams(cs, "_Half", w, h);
                c.SetComputeIntParam(cs, "_Frame", view.frame);
                c.SetComputeIntParam(cs, "_Rays", owner.rays);
            }
            c.SetComputeIntParam(cs, "_Building", mesh && owner.Building ? 1 : 0);
            k = cs.FindKernel("Trace");
            c.SetComputeTextureParam(cs, k, "_Pos", d.pos);
            c.SetComputeTextureParam(cs, k, "_Nrm", d.nrm);
            c.SetComputeTextureParam(cs, k, "_Blocked", d.a0);
            c.SetComputeTextureParam(cs, k, "_Total", d.b0);
            if (mesh)
                c.SetRayTracingAccelerationStructure(cs, k, "_Scene", owner.scene);
            else
            {
                c.SetComputeTextureParam(cs, k, "_Occ0", owner.occ0);
                c.SetComputeTextureParam(cs, k, "_Occ1", owner.occ1);
            }
            foreach (LedGiArea area in owner.areas)
            {
                Vector3Int n = area.VoxelResolution;
                Vector2Int tiles = TileGrid(area);
                c.SetComputeTextureParam(cs, k, "_Weights", area.CurrentWeights);
                c.SetComputeTextureParam(cs, k, "_Tiles", area.Tiles);
                c.SetComputeBufferParam(cs, k, "_Samples", owner.SamplesOf(area));
                c.SetComputeIntParams(cs, "_TileN", tiles.x, tiles.y);
                int direct = 0;
                for (int i = 0; i < area.panels.Count; i++)
                    direct |= area.IsDirect(area.panels[i]) ? 1 << i : 0;
                c.SetComputeIntParam(cs, "_DirectPanels", direct);
                c.SetComputeIntParam(cs, "_PanelTilesX", area.tilesX);
                HoldTiles(c, cs, area);
                c.SetComputeIntParam(cs, "_Columns", Mathf.Max(area.weightColumns, 1));
                c.SetComputeIntParams(cs, "_VolN", n.x, n.y, n.z);
                c.SetComputeVectorParam(cs, "_VolMin", area.volumeMin);
                c.SetComputeVectorParam(cs, "_VolMax", area.volumeMin + area.volumeSize);
                c.SetComputeVectorParam(cs, "_FadeMin", Inverse(area.fadeMin));
                c.SetComputeVectorParam(cs, "_FadeMax", Inverse(area.fadeMax));
                c.DispatchCompute(cs, k, Groups(w, Group(area)), Groups(h, Group(area)), 1);
            }
            cs = owner.compute;
            c.EndSample(Tracing);

            if (Stages < 3)
                return;
            c.BeginSample(Cleaning);
            TextureHandle a = d.a0, b = d.b0, a2 = d.a1, b2 = d.b1;
            k = cs.FindKernel("Blur");
            c.SetComputeTextureParam(cs, k, "_Pos", d.pos);
            c.SetComputeTextureParam(cs, k, "_Nrm", d.nrm);
            for (int i = 0; i < owner.blurs; i++)
            {
                c.SetComputeIntParam(cs, "_Step", 1 << i);
                c.SetComputeTextureParam(cs, k, "_SrcA", a);
                c.SetComputeTextureParam(cs, k, "_SrcB", b);
                c.SetComputeTextureParam(cs, k, "_DstA", a2);
                c.SetComputeTextureParam(cs, k, "_DstB", b2);
                c.DispatchCompute(cs, k, Groups(w, 8), Groups(h, 8), 1);
                (a, a2) = (a2, a);
                (b, b2) = (b2, b);
            }
            k = cs.FindKernel("Temporal");
            c.SetComputeIntParam(cs, "_Building", owner.Building ? 1 : 0);
            c.SetComputeFloatParam(cs, "_Keep", Mathf.Min(owner.Building ? owner.buildingHistory : owner.history, view.frame / (view.frame + 1f)));
            c.SetComputeTextureParam(cs, k, "_Pos", d.pos);
            c.SetComputeTextureParam(cs, k, "_SrcA", a);
            c.SetComputeTextureParam(cs, k, "_SrcB", b);
            c.SetComputeTextureParam(cs, k, "_History", view.history);
            c.SetComputeTextureParam(cs, k, "_DstA", view.next);
            c.DispatchCompute(cs, k, Groups(w, 8), Groups(h, 8), 1);
            k = cs.FindKernel("Upsample");
            c.SetComputeFloatParam(cs, "_DirectShare", owner.Building ? 1f : owner.directShare);
            c.SetComputeTextureParam(cs, k, "_DepthIn", d.depth, 0, d.depthElement);
            c.SetComputeTextureParam(cs, k, "_NormalsIn", d.normals);
            c.SetComputeTextureParam(cs, k, "_Pos", d.pos);
            c.SetComputeTextureParam(cs, k, "_Nrm", d.nrm);
            c.SetComputeTextureParam(cs, k, "_SrcA", view.next);
            c.SetComputeTextureParam(cs, k, "_DstA", d.result);
            c.DispatchCompute(cs, k, Groups(d.width, 8), Groups(d.height, 8), 1);
            c.SetGlobalVector(ParamsId, new Vector4(1f, d.width, d.height, 0f));
            c.EndSample(Cleaning);
            Probe?.Invoke(c, new RenderTargetIdentifier[] { d.pos, d.nrm, view.next });
            (view.history, view.next) = (view.next, view.history);
            view.viewProjection = d.vp;
            view.frame++;
        }

        private void Voxels(CommandBuffer c, ComputeShader cs, int level, Vector3 eye, Vector3 forward)
        {
            float size = level == 0 ? owner.voxel : owner.voxel * 4f;
            var extent = (Vector3)Size * size;
            Vector3 min = eye + forward * (extent.x * 0.35f) - extent * 0.5f;
            min.y = eye.y - extent.y * 0.6f;
            float snap = size * 16f; // whole cells of the coarsest level, so that nothing crawls while the camera moves
            min = new Vector3(Mathf.Floor(min.x / snap), Mathf.Floor(min.y / snap), Mathf.Floor(min.z / snap)) * snap;
            var corner = new Vector4(min.x, min.y, min.z, size);
            RenderTexture occ = level == 0 ? owner.occ0 : owner.occ1;
            int clear = cs.FindKernel("Clear"), resolve = cs.FindKernel("Resolve"), mip = cs.FindKernel("Mip");
            c.SetComputeTextureParam(cs, clear, "_Count", owner.count);
            c.DispatchCompute(cs, clear, Size.x / 8, Size.y / 8, Size.z / 4);
            c.SetRenderTarget(owner.dummy);
            c.SetRandomWriteTarget(1, owner.count);
            c.SetGlobalVector("_VoxMin", corner);
            c.SetGlobalVector("_VoxCount", (Vector3)Size);
            c.SetGlobalFloat("_Target", Size.x * 4);
            var box = new Bounds(min + extent * 0.5f, extent);
            if (level == 0)
                small = new Bounds(box.center, box.size - Vector3.one * (size * 34f)); // the rays look up to 16 voxels around them
            for (int i = 0; i < owner.renderers.Count; i++)
            {
                Bounds b = owner.bounds[i];
                // not in the box, too small to fill a voxel, or only ever looked up among the small voxels
                if (!box.Intersects(b) || Mathf.Max(b.size.x, b.size.y, b.size.z) < size * 2f
                    || (level == 1 && small.Contains(b.min) && small.Contains(b.max)))
                    continue;
                for (int m = 0; m < owner.subMeshes[i]; m++)
                    c.DrawRenderer(owner.renderers[i], owner.material, m, 0);
            }
            c.ClearRandomWriteTargets();
            c.SetComputeFloatParam(cs, "_PerVoxel", 16f);
            c.SetComputeTextureParam(cs, resolve, "_Count", owner.count);
            c.SetComputeTextureParam(cs, resolve, "_Occ", occ, 0);
            c.DispatchCompute(cs, resolve, Size.x / 8, Size.y / 8, Size.z / 4);
            for (int m = 1; m < Mips; m++)
            {
                c.SetComputeTextureParam(cs, mip, "_OccBelow", occ, m - 1);
                c.SetComputeTextureParam(cs, mip, "_Occ", occ, m);
                c.DispatchCompute(cs, mip, Groups(Size.x >> m, 4), Groups(Size.y >> m, 4), Groups(Size.z >> m, 4));
            }
            c.SetComputeVectorParam(cs, level == 0 ? "_OccMin0" : "_OccMin1", corner);
        }
    }
}
