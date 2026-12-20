using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A human figure made by code, so that it may go anywhere (also into a player): a smooth surface around a skeleton,
/// skinned to it. All bones stand upright in the rest pose; a pose only turns them.
/// </summary>
public static class SuiroBody
{
    public enum Bone { Pelvis, Spine, Chest, Neck, Head, ArmL, ForearmL, HandL, ArmR, ForearmR, HandR, ThighL, ShinL, FootL, ThighR, ShinR, FootR }

    public const int Bones = 17;
    /// <summary>Lengths of the limbs (m) at a height of 1.75 m.</summary>
    public const float Thigh = 0.43f, Shin = 0.405f, Ankle = 0.085f;

    // Where each bone starts. Left is -x, forward +z, the floor y = 0.
    public static readonly Vector3[] Rest =
    {
        new Vector3(0f, 0.95f, 0f), new Vector3(0f, 1.06f, 0f), new Vector3(0f, 1.22f, 0f), new Vector3(0f, 1.46f, -0.01f), new Vector3(0f, 1.55f, 0f),
        new Vector3(-0.175f, 1.415f, -0.01f), new Vector3(-0.335f, 1.185f, -0.01f), new Vector3(-0.478f, 0.98f, 0f),
        new Vector3(0.175f, 1.415f, -0.01f), new Vector3(0.335f, 1.185f, -0.01f), new Vector3(0.478f, 0.98f, 0f),
        new Vector3(-0.092f, 0.92f, 0f), new Vector3(-0.092f, 0.49f, 0f), new Vector3(-0.092f, Ankle, 0f),
        new Vector3(0.092f, 0.92f, 0f), new Vector3(0.092f, 0.49f, 0f), new Vector3(0.092f, Ankle, 0f),
    };

    private static readonly int[] Parent = { -1, 0, 1, 2, 3, 2, 5, 6, 2, 8, 9, 0, 11, 12, 0, 14, 15 };

    private struct Part // a cone with round ends, or (r.z >= 0) an ellipsoid with the radii r
    {
        public int bone;
        public Vector3 a, b, r;
    }

    private static List<Part> parts;
    private static Mesh mesh;

    private static void Cone(Bone bone, Vector3 a, Vector3 b, float ra, float rb) => parts.Add(new Part { bone = (int)bone, a = a, b = b, r = new Vector3(ra, rb, -1f) });
    private static void Ball(Bone bone, Vector3 at, float x, float y, float z) => parts.Add(new Part { bone = (int)bone, a = at, b = at, r = new Vector3(x, y, z) });

    private static void Parts()
    {
        parts = new List<Part>();
        Ball(Bone.Pelvis, new Vector3(0f, 0.955f, -0.005f), 0.158f, 0.12f, 0.112f);
        Ball(Bone.Spine, new Vector3(0f, 1.11f, 0f), 0.14f, 0.14f, 0.1f);
        Ball(Bone.Chest, new Vector3(0f, 1.29f, 0f), 0.168f, 0.165f, 0.113f);
        Cone(Bone.Chest, new Vector3(-0.14f, 1.4f, -0.01f), new Vector3(0.14f, 1.4f, -0.01f), 0.058f, 0.058f);
        Cone(Bone.Neck, new Vector3(0f, 1.43f, -0.012f), new Vector3(0f, 1.55f, 0f), 0.056f, 0.05f);
        Ball(Bone.Head, new Vector3(0f, 1.64f, 0.012f), 0.077f, 0.113f, 0.096f);
        Cone(Bone.Head, new Vector3(0f, 1.575f, 0.05f), new Vector3(0f, 1.59f, 0.06f), 0.04f, 0.035f); // chin
        for (int side = 0; side < 2; side++)
        {
            int arm = (int)(side == 0 ? Bone.ArmL : Bone.ArmR), leg = (int)(side == 0 ? Bone.ThighL : Bone.ThighR);
            Vector3 hand = Rest[arm + 2], down = (hand - Rest[arm + 1]).normalized;
            Cone((Bone)arm, Rest[arm], Rest[arm + 1], 0.058f, 0.045f);
            Cone((Bone)(arm + 1), Rest[arm + 1], hand, 0.045f, 0.031f);
            Cone((Bone)(arm + 2), hand + down * 0.02f, hand + down * 0.13f, 0.034f, 0.024f);
            Vector3 hip = Rest[leg], knee = Rest[leg + 1], ankle = Rest[leg + 2];
            Cone((Bone)leg, hip, knee, 0.088f, 0.06f);
            Cone((Bone)(leg + 1), knee, ankle, 0.06f, 0.044f);
            Cone((Bone)(leg + 1), knee + new Vector3(0f, -0.1f, -0.015f), knee + new Vector3(0f, -0.2f, -0.01f), 0.055f, 0.045f); // calf
            Cone((Bone)(leg + 2), ankle + new Vector3(0f, -0.04f, -0.035f), ankle + new Vector3(0f, -0.053f, 0.14f), 0.045f, 0.034f);
        }
    }

    private static float Distance(in Part p, Vector3 q)
    {
        if (p.r.z >= 0f)
        {
            Vector3 d = q - p.a, k = new Vector3(d.x / p.r.x, d.y / p.r.y, d.z / p.r.z), g = new Vector3(k.x / p.r.x, k.y / p.r.y, k.z / p.r.z);
            float k0 = k.magnitude, k1 = g.magnitude;
            return k1 < 1e-5f ? -Mathf.Min(p.r.x, Mathf.Min(p.r.y, p.r.z)) : k0 * (k0 - 1f) / k1;
        }
        Vector3 ab = p.b - p.a;
        float t = Mathf.Clamp01(Vector3.Dot(q - p.a, ab) / ab.sqrMagnitude);
        return (q - p.a - ab * t).magnitude - Mathf.Lerp(p.r.x, p.r.y, t);
    }

    private static float Join(float a, float b, float k)
    {
        float h = Mathf.Max(k - Mathf.Abs(a - b), 0f) / k;
        return Mathf.Min(a, b) - h * h * k * 0.25f;
    }

    // Trunk and limbs run into each other; the limbs among themselves do not.
    private static float Body(Vector3 q)
    {
        float trunk = 1f, body = 1f;
        foreach (Part p in parts)
        {
            if (p.bone <= (int)Bone.Head)
                trunk = Join(trunk, Distance(p, q), 0.05f);
        }
        for (int limb = 0; limb < 4; limb++)
        {
            float d = 1f;
            foreach (Part p in parts)
            {
                if (p.bone > (int)Bone.Head && (p.bone - (int)Bone.ArmL) / 3 == limb)
                    d = Join(d, Distance(p, q), 0.025f);
            }
            body = Mathf.Min(body, Join(trunk, d, limb < 2 ? 0.04f : 0.03f));
        }
        return Mathf.Max(body, -q.y); // the soles are flat
    }

    private static Vector3 Normal(Vector3 q)
    {
        const float e = 0.004f;
        return new Vector3(Body(q + Vector3.right * e) - Body(q - Vector3.right * e), Body(q + Vector3.up * e) - Body(q - Vector3.up * e),
            Body(q + Vector3.forward * e) - Body(q - Vector3.forward * e)).normalized;
    }

    // Place in the palette: skin, hair, top, trousers, shoes.
    private static int Cloth(Vector3 q, int bone)
    {
        switch ((Bone)bone)
        {
            case Bone.Head: return q.y > 1.69f || (q.z < -0.005f && q.y > 1.58f) ? 1 : 0;
            case Bone.Neck: return q.y > 1.475f ? 0 : 2;
            case Bone.HandL: case Bone.HandR: return 0;
            case Bone.FootL: case Bone.FootR: return 4;
            case Bone.ShinL: case Bone.ShinR: return q.y < 0.1f ? 4 : 3;
            case Bone.ThighL: case Bone.ThighR: case Bone.Pelvis: return q.y > 0.965f ? 2 : 3;
            default: return 2;
        }
    }

    public static Texture2D Palette(Color skin, Color hair, Color top, Color trousers, Color shoes)
    {
        var t = new Texture2D(5, 1, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
        t.SetPixels(new[] { skin, hair, top, trousers, shoes });
        t.Apply();
        return t;
    }

    /// <summary>The skinned mesh of everybody, made once (surface nets over the distance field).</summary>
    public static Mesh Mesh()
    {
        if (mesh != null)
            return mesh;
        Parts();
        const float cell = 0.024f;
        var min = new Vector3(-0.66f, -0.03f, -0.17f);
        const int nx = 56, ny = 76, nz = 17;
        var field = new float[(nx + 1) * (ny + 1) * (nz + 1)];
        int At(int x, int y, int z) => (z * (ny + 1) + y) * (nx + 1) + x;
        for (int z = 0; z <= nz; z++)
            for (int y = 0; y <= ny; y++)
                for (int x = 0; x <= nx; x++)
                    field[At(x, y, z)] = Body(min + new Vector3(x, y, z) * cell);

        var place = new Dictionary<int, Vector3>(); // of the surface, in each cell it goes through
        for (int z = 0; z < nz; z++)
            for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                {
                    Vector3 sum = Vector3.zero;
                    int n = 0;
                    for (int c = 0; c < 8; c++)
                    {
                        for (int axis = 0; axis < 3; axis++)
                        {
                            int to = c | 1 << axis;
                            if (to == c)
                                continue;
                            Vector3Int a = new Vector3Int(x + (c & 1), y + (c >> 1 & 1), z + (c >> 2)), b = new Vector3Int(x + (to & 1), y + (to >> 1 & 1), z + (to >> 2));
                            float fa = field[At(a.x, a.y, a.z)], fb = field[At(b.x, b.y, b.z)];
                            if (fa < 0f == fb < 0f)
                                continue;
                            sum += Vector3.Lerp(a, b, fa / (fa - fb));
                            n++;
                        }
                    }
                    if (n == 0)
                        continue;
                    Vector3 q = min + sum / n * cell;
                    for (int i = 0; i < 2; i++)
                        q -= Normal(q) * Mathf.Clamp(Body(q), -cell * 0.5f, cell * 0.5f);
                    place.Add(At(x, y, z), q);
                }

        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var tangents = new List<Vector4>();
        var uvs = new List<Vector2>();
        var weights = new List<BoneWeight>();
        var triangles = new List<int>();
        var made = new Dictionary<(int, int), int>();
        var near = new float[Bones];
        int Nearest(Vector3 q)
        {
            for (int i = 0; i < Bones; i++)
                near[i] = 1f;
            foreach (Part p in parts)
                near[p.bone] = Mathf.Min(near[p.bone], Distance(p, q));
            int best = 0;
            for (int i = 1; i < Bones; i++)
            {
                if (near[i] < near[best])
                    best = i;
            }
            return best;
        }
        int Vertex(int at, int cloth)
        {
            if (made.TryGetValue((at, cloth), out int known))
                return known;
            Vector3 q = place[at], n = Normal(q);
            int bone = Nearest(q);
            // shared between the nearest bone and the ones it hangs together with
            var share = new List<(float w, int bone)> { (1f, bone) };
            for (int i = 0; i < Bones; i++)
            {
                if (i != bone && (Parent[i] == bone || Parent[bone] == i))
                    share.Add((Mathf.Exp(-(near[i] - near[bone]) / 0.018f), i));
            }
            share.Sort((a, b) => b.w.CompareTo(a.w));
            float total = 0f;
            for (int i = 0; i < Mathf.Min(share.Count, 4); i++)
                total += share[i].w;
            float Weight(int i) => i < share.Count ? share[i].w / total : 0f;
            int Index(int i) => i < share.Count ? share[i].bone : 0;
            weights.Add(new BoneWeight
            {
                boneIndex0 = Index(0), weight0 = Weight(0), boneIndex1 = Index(1), weight1 = Weight(1),
                boneIndex2 = Index(2), weight2 = Weight(2), boneIndex3 = Index(3), weight3 = Weight(3),
            });
            vertices.Add(q);
            normals.Add(n);
            Vector3 t = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            tangents.Add(new Vector4(t.x, t.y, t.z, 1f));
            uvs.Add(new Vector2((cloth + 0.5f) / 5f, 0.5f));
            made.Add((at, cloth), vertices.Count - 1);
            return vertices.Count - 1;
        }
        int[] step = { At(1, 0, 0), At(0, 1, 0), At(0, 0, 1) };
        for (int z = 1; z < nz; z++)
            for (int y = 1; y < ny; y++)
                for (int x = 1; x < nx; x++)
                {
                    int at = At(x, y, z);
                    for (int axis = 0; axis < 3; axis++)
                    {
                        bool inside = field[at] < 0f;
                        if (inside == field[at + step[axis]] < 0f)
                            continue;
                        int u = step[(axis + 1) % 3], v = step[(axis + 2) % 3];
                        int[] four = { at - u - v, at - v, at, at - u };
                        Vector3 middle = (place[four[0]] + place[four[1]] + place[four[2]] + place[four[3]]) * 0.25f;
                        int cloth = Cloth(middle, Nearest(middle));
                        int a = Vertex(four[0], cloth), b = Vertex(four[1], cloth), c = Vertex(four[2], cloth), d = Vertex(four[3], cloth);
                        triangles.AddRange(inside ? new[] { a, b, c, a, c, d } : new[] { a, c, b, a, d, c });
                    }
                }

        mesh = new Mesh { name = "Walker", hideFlags = HideFlags.DontSave };
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetTangents(tangents);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(triangles, 0);
        mesh.boneWeights = weights.ToArray();
        var bind = new Matrix4x4[Bones];
        for (int i = 0; i < Bones; i++)
            bind[i] = Matrix4x4.Translate(-Rest[i]);
        mesh.bindposes = bind;
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>Turns a limb that points along rest so that it points along to, its front towards front.</summary>
    public static Quaternion Aim(Vector3 rest, Vector3 to, Vector3 front) =>
        Quaternion.LookRotation(to, front) * Quaternion.Inverse(Quaternion.LookRotation(rest, Vector3.forward));
}
