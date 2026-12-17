using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The static objects of a stage's scene as geometry that rays can hit, for baking their shadows into the weights
/// (LedGiStage.Panel.bakeStatic). The meshes are put into a physics scene of their own, so the objects need no colliders
/// and the colliders of the scene play no part. Dispose it after the bake.
/// </summary>
public sealed class LedGiOccluders : IDisposable
{
    private const int ObjectLayer = 0;
    private const int FirstPanelLayer = 8;
    private const int SolidRays = 32;

    /// <summary>The renderers whose shadows are baked, every level of detail included.</summary>
    public readonly List<Renderer> renderers;

    private readonly Scene scene;
    private readonly PhysicsScene physics;
    private readonly List<Mesh> copies = new List<Mesh>();

    /// <summary>
    /// The static objects of the stage's scene: enabled mesh renderers marked Contribute GI (part of the Static checkbox)
    /// whose Cast Shadows is not Off. The panels are not among them.
    /// </summary>
    public static List<Renderer> Collect(LedGiStage stage)
    {
        var result = new List<Renderer>();
        foreach (MeshRenderer r in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
        {
            if (!r.enabled || r.gameObject.scene != stage.gameObject.scene
                || r.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.Off
                || (GameObjectUtility.GetStaticEditorFlags(r.gameObject) & StaticEditorFlags.ContributeGI) == 0
                || stage.panels.Exists(p => p.renderer == r) || MeshOf(r) == null)
                continue;
            result.Add(r);
        }
        return result;
    }

    /// <summary>A number that changes when a static object is added, removed, moved or given another mesh (never 0).</summary>
    public static int Hash(List<Renderer> renderers)
    {
        int sum = 0; // a sum, because the order in which the renderers are found is not fixed
        foreach (Renderer r in renderers)
        {
            Mesh mesh = MeshOf(r);
            int hash = r.localToWorldMatrix.GetHashCode();
            hash = unchecked(hash * 31 + mesh.vertexCount);
            hash = unchecked(hash * 31 + mesh.bounds.GetHashCode());
            sum = unchecked(sum + hash * 486187739 + 1);
        }
        return sum != 0 ? sum : 1;
    }

    public LedGiOccluders(LedGiStage stage)
    {
        renderers = Collect(stage);
        scene = EditorSceneManager.NewPreviewScene();
        physics = scene.GetPhysicsScene();
        var lower = new HashSet<Renderer>(); // the lower levels of detail: not seen together with the first one
        foreach (LODGroup group in UnityEngine.Object.FindObjectsByType<LODGroup>(FindObjectsSortMode.None))
        {
            LOD[] lods = group.GetLODs();
            for (int i = 1; i < lods.Length; i++)
                lower.UnionWith(lods[i].renderers);
            if (lods.Length > 0)
                lower.ExceptWith(lods[0].renderers);
        }
        foreach (Renderer r in renderers)
        {
            if (!lower.Contains(r))
                Add(r, ObjectLayer);
        }
        for (int i = 0; i < stage.panels.Count && i < LedGiStage.MaxPanels; i++)
        {
            Renderer r = stage.panels[i].renderer; // none for a group: its LEDs block light if they are static
            if (r != null && r.enabled && r.gameObject.activeInHierarchy && MeshOf(r) != null)
                Add(r, FirstPanelLayer + i);
        }
        Physics.SyncTransforms();
    }

    public void Dispose()
    {
        EditorSceneManager.ClosePreviewScene(scene);
        foreach (Mesh mesh in copies)
            UnityEngine.Object.DestroyImmediate(mesh);
        copies.Clear();
    }

    private static Mesh MeshOf(Renderer r)
    {
        var filter = r.GetComponent<MeshFilter>();
        return filter != null ? filter.sharedMesh : null;
    }

    private void Add(Renderer r, int layer)
    {
        Mesh mesh = MeshOf(r);
        Transform t = r.transform;
        Matrix4x4 m = t.localToWorldMatrix;
        var go = new GameObject(r.name) { layer = layer };
        SceneManager.MoveGameObjectToScene(go, scene);
        // A sheared or mirrored transform cannot be given to a collider: its triangles are worked out in world space.
        Matrix4x4 plain = Matrix4x4.TRS(t.position, t.rotation, t.lossyScale);
        bool same = m.determinant > 0f;
        float limit = 1e-4f * Mathf.Max(t.lossyScale.magnitude, 1e-6f);
        for (int i = 0; i < 12 && same; i++)
            same = Mathf.Abs(m[i % 4 + i / 4 * 4] - plain[i % 4 + i / 4 * 4]) <= limit;
        if (same)
        {
            go.transform.SetPositionAndRotation(t.position, t.rotation);
            go.transform.localScale = t.lossyScale;
        }
        else
            mesh = WorldCopy(mesh, m);
        if (mesh.vertexCount > 0)
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
    }

    private Mesh WorldCopy(Mesh mesh, Matrix4x4 matrix)
    {
        Vector3[] vertices = mesh.vertices;
        for (int i = 0; i < vertices.Length; i++)
            vertices[i] = matrix.MultiplyPoint3x4(vertices[i]);
        int[] triangles = mesh.triangles;
        if (matrix.determinant < 0f)
        {
            for (int i = 0; i + 2 < triangles.Length; i += 3)
                (triangles[i + 1], triangles[i + 2]) = (triangles[i + 2], triangles[i + 1]);
        }
        var copy = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32, hideFlags = HideFlags.HideAndDontSave };
        copy.vertices = vertices;
        copy.triangles = triangles;
        copies.Add(copy);
        return copy;
    }

    // Both sides of a surface block the light.
    private static QueryParameters Query(int mask, bool backfaces = true)
    {
        return new QueryParameters(mask, false, QueryTriggerInteraction.Ignore, backfaces);
    }

    /// <summary>
    /// What blocks the light of a panel: the static objects, and the other panels if the panel has no shadow map
    /// (with one, the shaders already let the other panels block it).
    /// </summary>
    public QueryParameters PanelQuery(LedGiStage stage, int panel)
    {
        int mask = 1 << ObjectLayer;
        for (int i = 0; i < stage.panels.Count && i < LedGiStage.MaxPanels && !stage.panels[panel].CastsShadows; i++)
            mask |= i != panel ? 1 << (FirstPanelLayer + i) : 0;
        return Query(mask);
    }

    public RaycastCommand Ray(Vector3 from, Vector3 direction, float distance, QueryParameters query)
    {
        return new RaycastCommand(physics, from, direction, query, distance);
    }

    /// <summary>
    /// Which points lie inside an object, or behind a surface that has one side only (below a floor made of a plane):
    /// from there almost every surface in sight shows its back.
    /// </summary>
    public bool[] Solid(Vector3[] points)
    {
        var result = new bool[points.Length];
        const int batch = 8192;
        var commands = new NativeArray<RaycastCommand>(batch * SolidRays * 2, Allocator.TempJob);
        var hits = new NativeArray<RaycastHit>(batch * SolidRays * 2, Allocator.TempJob);
        var directions = new Vector3[SolidRays];
        for (int i = 0; i < SolidRays; i++) // evenly over the sphere
        {
            float z = 1f - (2f * i + 1f) / SolidRays, ring = Mathf.Sqrt(1f - z * z), angle = i * 2.39996323f;
            directions[i] = new Vector3(ring * Mathf.Cos(angle), z, ring * Mathf.Sin(angle));
        }
        QueryParameters both = Query(1 << ObjectLayer), front = Query(1 << ObjectLayer, false);
        try
        {
            for (int first = 0; first < points.Length; first += batch)
            {
                int count = Mathf.Min(batch, points.Length - first);
                for (int i = 0; i < count * SolidRays; i++)
                {
                    Vector3 from = points[first + i / SolidRays], direction = directions[i % SolidRays];
                    commands[i * 2] = Ray(from, direction, 1000f, both);
                    commands[i * 2 + 1] = Ray(from, direction, 1000f, front);
                }
                int rays = count * SolidRays * 2;
                RaycastCommand.ScheduleBatch(commands.GetSubArray(0, rays), hits.GetSubArray(0, rays), 1024, 1).Complete();
                for (int p = 0; p < count; p++)
                {
                    int back = 0, facing = 0;
                    for (int i = p * SolidRays; i < (p + 1) * SolidRays; i++)
                    {
                        if (!Blocked(hits[i * 2]))
                            continue;
                        // the nearest surface is not among those that face this way: its back is in sight
                        if (!Blocked(hits[i * 2 + 1]) || hits[i * 2].distance < hits[i * 2 + 1].distance - 1e-4f)
                            back++;
                        else
                            facing++;
                    }
                    result[first + p] = back * 8 >= SolidRays && back > facing * 4;
                }
            }
        }
        finally
        {
            commands.Dispose();
            hits.Dispose();
        }
        return result;
    }

    /// <summary>
    /// The voxels that a path from voxel to voxel reaches from any of the starting ones without passing through a static
    /// object. The others are inside walls, or outside a closed room.
    /// </summary>
    public bool[] Reached(LedGiVoxelGrid grid, bool[] start, bool[] solid)
    {
        Vector3Int n = grid.Resolution;
        int count = start.Length;
        int[] step = { 1, n.x, n.x * n.y };
        var open = new bool[count * 3]; // the way to the next voxel along each axis is free
        var commands = new NativeArray<RaycastCommand>(count, Allocator.TempJob);
        var hits = new NativeArray<RaycastHit>(count, Allocator.TempJob);
        QueryParameters query = Query(1 << ObjectLayer);
        try
        {
            for (int axis = 0; axis < 3; axis++)
            {
                Vector3 direction = Vector3.zero;
                direction[axis] = 1f;
                for (int v = 0; v < count; v++)
                {
                    var at = new Vector3Int(v % n.x, v / n.x % n.y, v / step[2]);
                    Vector3 from = grid.Center(at.x, at.y, at.z);
                    bool last = at[axis] == n[axis] - 1;
                    at[axis] += last ? 0 : 1;
                    commands[v] = Ray(from, direction, last ? 0.001f : grid.Center(at.x, at.y, at.z)[axis] - from[axis], query);
                    open[v * 3 + axis] = !last;
                }
                RaycastCommand.ScheduleBatch(commands, hits, 1024, 1).Complete();
                for (int v = 0; v < count; v++)
                    open[v * 3 + axis] &= !Blocked(hits[v]);
            }
        }
        finally
        {
            commands.Dispose();
            hits.Dispose();
        }

        var reached = new bool[count];
        var queue = new Queue<int>();
        void Visit(int v)
        {
            if (reached[v] || solid[v])
                return;
            reached[v] = true;
            queue.Enqueue(v);
        }
        for (int v = 0; v < count; v++)
        {
            if (start[v])
                Visit(v);
        }
        while (queue.Count > 0)
        {
            int v = queue.Dequeue();
            for (int axis = 0; axis < 3; axis++)
            {
                if (open[v * 3 + axis])
                    Visit(v + step[axis]);
                if (v >= step[axis] && open[(v - step[axis]) * 3 + axis])
                    Visit(v - step[axis]);
            }
        }
        return reached;
    }

    public static bool Blocked(RaycastHit hit)
    {
        return hit.colliderEntityId != EntityId.None; // hit.collider looks the object up, which is slow for millions of rays
    }
}
