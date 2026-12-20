using System.Collections.Generic;
using UnityEngine;
using Bone = SuiroBody.Bone;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Visitors who walk about in the rooms of the Suiro gallery in play mode, to see the shadows of moving objects. A foot that
/// carries weight stays where it was put down; the legs follow from where the feet and the hips are. They go round each
/// other, the walls and the player.
/// </summary>
[RequireComponent(typeof(LedGiTracedShadows))]
public sealed class SuiroWalkers : MonoBehaviour
{
    [Range(0, 24)] public int perRoom = 10;
    [Tooltip("Walking speed (m/s). Everybody has an own pace around it.")]
    [Range(0.6f, 1.8f)] public float speed = 1.2f;
    [Tooltip("How far from the middle of the view they go (m).")]
    public float range = 8f;
    public Material material;
    [Tooltip("N in play mode: more or fewer people.")]
    public bool keyboardShortcut = true;

    private const float Stance = 0.6f;  // share of a cycle a foot is on the floor
    private const float Front = 0.37f;  // share of the way of the body over the foot that lies ahead of the hips
    private const float Toe = 0.15f, Heel = -0.05f, Radius = 0.3f; // m

    private struct Foot
    {
        public Vector3 down;   // point of the floor under the ankle where the foot was put down last
        public float yaw, was; // direction; phase before
    }

    private sealed class Walker
    {
        public Transform root;
        public Transform[] bones;
        public Vector3 at, home, goal;
        public float yaw, pace, scale, phase, hips, now, stuck, seed;
        public int room;
        public readonly Foot[] feet = new Foot[2];
    }

    private readonly List<Walker> walkers = new List<Walker>();
    private readonly List<Object> made = new List<Object>();
    private Material[] looks;
    private System.Random random;
    private float clock;

    public int Count => walkers.Count;

    private void OnEnable()
    {
        GameObject points = GameObject.Find("Viewpoints");
        if (points == null || material == null)
            return;
        random = new System.Random(7);
        Looks();
        Physics.SyncTransforms();
        for (int v = 0; v < points.transform.childCount; v++)
        {
            for (int i = 0; i < perRoom; i++)
                Add(points.transform.GetChild(v), v, i);
        }
    }

    private void OnDisable()
    {
        var shadows = GetComponent<LedGiTracedShadows>();
        foreach (Walker w in walkers)
        {
            if (w.root == null)
                continue; // the scene is closing
            shadows.movers.Remove(w.root.gameObject);
            Destroy(w.root.gameObject);
        }
        walkers.Clear();
        foreach (Object o in made)
            Destroy(o);
        made.Clear();
    }

    private float Random(float a, float b) => Mathf.Lerp(a, b, (float)random.NextDouble());

    private void Looks()
    {
        Color C(int hex) => new Color32((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex, 255);
        int[] skin = { 0xd9a98a, 0xc68f6c, 0xe3bda3, 0x8c5a3c }, hair = { 0x1f1a18, 0x3b2a20, 0x2a2522, 0x6e6660 };
        int[] top = { 0xd8d4cc, 0x8f9aa6, 0xb8603f, 0xc9b27c, 0x5f7f78, 0xe8e6e2, 0x9a4a55, 0x70809c };
        int[] trousers = { 0x3f4654, 0x8a8172, 0x55504a, 0x2f3238 };
        looks = new Material[8];
        for (int i = 0; i < looks.Length; i++)
        {
            Texture2D palette = SuiroBody.Palette(C(skin[i % 4]), C(hair[(i * 3 + 1) % 4]), C(top[i]), C(trousers[(i + i / 4) % 4]), C(i % 2 == 0 ? 0x2a2725 : 0xcfcac2));
            looks[i] = new Material(material) { hideFlags = HideFlags.DontSave };
            looks[i].SetTexture("_BaseMap", palette);
            looks[i].SetColor("_BaseColor", Color.white);
            looks[i].SetFloat("_Smoothness", 0.25f);
            made.Add(palette);
            made.Add(looks[i]);
        }
    }

    private void Add(Transform view, int room, int index)
    {
        Vector3 ahead = Vector3.ProjectOnPlane(view.forward, Vector3.up).normalized;
        if (!Physics.Raycast(view.position, Vector3.down, out RaycastHit floor, 12f))
            return;
        float reach = Physics.SphereCast(view.position, 0.3f, ahead, out RaycastHit wall, range + 1f) ? Mathf.Max(wall.distance - 1f, 1f) : range;
        Vector3 home = new Vector3(view.position.x, floor.point.y, view.position.z) + ahead * Mathf.Min(reach, range * 0.7f);
        var w = new Walker
        {
            home = home, at = home, goal = home, room = room, scale = Random(0.93f, 1.06f), pace = Random(0.82f, 1.18f), phase = Random(0f, 1f), seed = Random(0f, 100f),
        };
        for (int i = 0; i < 30; i++) // everybody starts somewhere else
        {
            Vector3 p = home + Quaternion.Euler(0f, Random(0f, 360f), 0f) * Vector3.forward * (range * Mathf.Sqrt(Random(0f, 1f)));
            if (Clear(home, p) && Alone(w, p, 0.8f))
            {
                w.at = p;
                break;
            }
        }
        w.yaw = Random(0f, 360f);
        Choose(w);
        if (w.goal != w.at)
            w.yaw = Yaw(w.goal - w.at);
        w.now = speed * w.pace;

        w.root = new GameObject("Walker " + (room + 1) + "-" + (index + 1)).transform;
        w.root.localScale = Vector3.one * w.scale;
        w.bones = new Transform[SuiroBody.Bones];
        for (int b = 0; b < w.bones.Length; b++)
        {
            w.bones[b] = new GameObject(((Bone)b).ToString()).transform;
            w.bones[b].SetParent(w.root, false);
        }
        var skin = w.root.gameObject.AddComponent<SkinnedMeshRenderer>();
        skin.sharedMesh = SuiroBody.Mesh();
        skin.bones = w.bones;
        skin.rootBone = w.bones[0];
        skin.sharedMaterial = looks[(index * 5 + room) % looks.Length];
        skin.updateWhenOffscreen = true; // the shadow of somebody behind the camera can be seen
        for (int f = 0; f < 2; f++)
        {
            w.feet[f].yaw = w.yaw;
            w.feet[f].was = Mathf.Repeat(w.phase + f * 0.5f, 1f);
            w.feet[f].down = Landing(w, f, 0f) - Forward(w.yaw) * (w.now * Cycle(w) * Mathf.Min(w.feet[f].was, Stance));
        }
        walkers.Add(w);
        Pose(w, 0f);
        GetComponent<LedGiTracedShadows>().movers.Add(w.root.gameObject);
    }

    // ---- where to ----

    private static Vector3 Forward(float yaw) => Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
    private static float Yaw(Vector3 d) => Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;

    // Nothing in the way, and the same floor all along.
    private static bool Clear(Vector3 a, Vector3 b)
    {
        Vector3 d = b - a;
        float length = d.magnitude;
        if (length < 0.05f)
            return true;
        if (Physics.CapsuleCast(a + Vector3.up * (Radius + 0.25f), a + Vector3.up * 1.5f, Radius, d / length, length + 0.25f))
            return false;
        for (float t = 0f; t < length + 0.5f; t += 0.5f)
        {
            Vector3 p = a + d / length * Mathf.Min(t, length);
            if (!Physics.Raycast(p + Vector3.up * 0.5f, Vector3.down, out RaycastHit hit, 1f) || Mathf.Abs(hit.point.y - a.y) > 0.03f)
                return false;
        }
        return true;
    }

    private bool Alone(Walker me, Vector3 p, float distance)
    {
        foreach (Walker w in walkers)
        {
            if (w != me && (w.at - p).sqrMagnitude < distance * distance)
                return false;
        }
        return true;
    }

    private void Choose(Walker w)
    {
        float best = float.MinValue;
        w.goal = w.at;
        for (int i = 0; i < 10; i++)
        {
            Vector3 p = w.home + Quaternion.Euler(0f, Random(0f, 360f), 0f) * Vector3.forward * (range * Mathf.Sqrt(Random(0.02f, 1f)));
            // long ways and gentle turns first
            float length = (p - w.at).magnitude, score = Mathf.Min(length, 7f) + 3f * Mathf.Cos((Yaw(p - w.at) - w.yaw) * Mathf.Deg2Rad) + Random(0f, 2f);
            if (length < 1.5f || score < best || !Clear(w.at, p))
                continue;
            best = score;
            w.goal = p;
        }
    }

    private void Update()
    {
        if (keyboardShortcut && Application.isFocused && MorePressed())
        {
            perRoom = perRoom < 4 ? 4 : perRoom < 10 ? 10 : perRoom < 20 ? 20 : 2;
            OnDisable();
            OnEnable();
        }
        Step(Time.deltaTime);
    }

    private static bool MorePressed()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && Keyboard.current.nKey.wasPressedThisFrame;
#elif ENABLE_LEGACY_INPUT_MANAGER
        return Input.GetKeyDown(KeyCode.N);
#else
        return false;
#endif
    }

    /// <summary>Moves everybody on by dt seconds.</summary>
    public void Step(float dt)
    {
        for (dt = Mathf.Min(dt, 0.2f); dt > 0f; dt -= 0.034f) // never past a footstep
        {
            float d = Mathf.Min(dt, 0.034f);
            clock += d;
            foreach (Walker w in walkers)
                Walk(w, d);
        }
    }

    private void Walk(Walker w, float dt)
    {
        Vector3 to = w.goal - w.at;
        if (to.sqrMagnitude < 0.5f)
        {
            Choose(w);
            to = w.goal - w.at;
        }
        Vector3 wish = to.sqrMagnitude > 1e-4f ? to.normalized : Forward(w.yaw), forward = Forward(w.yaw);
        float want = speed * w.pace;
        foreach (Walker o in walkers) // keep to the right of whoever comes near
        {
            if (o == w || o.room != w.room)
                continue;
            Vector3 d = o.at - w.at;
            float away = d.magnitude;
            if (away > 1.9f || away < 1e-3f)
                continue;
            float ahead = Vector3.Dot(d / away, forward), k = 1f - away / 1.9f;
            wish -= d / away * (k * k * 2.2f);
            if (ahead > 0.3f)
            {
                wish -= Vector3.Cross(Vector3.up, d / away) * (k * -1.3f);
                want *= 1f - 0.6f * k * ahead;
            }
        }
        float turn = Mathf.DeltaAngle(w.yaw, Yaw(wish));
        want *= Mathf.Lerp(1f, 0.55f, Mathf.Abs(turn) / 120f);
        // the wall, the exhibits, the player
        if (Physics.SphereCast(w.at + Vector3.up, Radius * 0.8f, forward, out RaycastHit hit, 0.75f))
        {
            want *= Mathf.Clamp01((hit.distance - 0.1f) / 0.6f);
            w.stuck += dt;
            if (w.stuck > 0.25f)
            {
                w.stuck = 0f;
                Choose(w);
            }
            if (w.goal == w.at)
                turn = 60f; // look for a way out
        }
        else
            w.stuck = 0f;
        w.now = Mathf.MoveTowards(w.now, want, 2.5f * dt);
        w.yaw += Mathf.Clamp(turn * 3f, -110f, 110f) * dt;
        Vector3 next = w.at + Forward(w.yaw) * (w.now * dt);
        if (Physics.Raycast(next + Vector3.up * 0.5f, Vector3.down, out RaycastHit floor, 1f) && Mathf.Abs(floor.point.y - w.home.y) < 0.03f)
            w.at = next;
        else
            Choose(w);
        w.phase = Mathf.Repeat(w.phase + dt / Cycle(w), 1f);
        Pose(w, dt);
    }

    // ---- how ----

    // Duration of two steps. The steps get longer with the speed, but not as much.
    private static float Cycle(Walker w) => 2f * 0.62f * w.scale * Mathf.Sqrt(Mathf.Max(w.now, 0.25f) / 1.2f) / Mathf.Max(w.now, 0.25f);

    // Where a foot comes down when the rest of its swing takes so many seconds.
    private static Vector3 Landing(Walker w, int f, float seconds)
    {
        Vector3 forward = Forward(w.yaw), side = Vector3.Cross(Vector3.up, forward) * ((f == 0 ? -0.075f : 0.075f) * w.scale);
        return w.at + side + forward * (w.now * (seconds + Cycle(w) * Stance * Front));
    }

    private void Pose(Walker w, float dt)
    {
        float s = w.scale, cycle = Cycle(w), stride = Mathf.Clamp01(w.now / 1.2f);
        Vector3 forward = Forward(w.yaw), right = Vector3.Cross(Vector3.up, forward);
        Vector3 ankle0 = default, ankle1 = default;
        Quaternion turned0 = default, turned1 = default;
        for (int f = 0; f < 2; f++)
        {
            ref Foot foot = ref w.feet[f];
            float p = Mathf.Repeat(w.phase + f * 0.5f, 1f);
            if (p < foot.was - 0.5f) // just came down
            {
                foot.down = Landing(w, f, 0f);
                foot.yaw = w.yaw;
            }
            foot.was = p;
            Vector3 ground = foot.down;
            float yaw = foot.yaw, pitch, lift = 0f; // pitch: heel up is positive
            if (p < Stance)
                pitch = p < 0.1f ? Mathf.Lerp(-16f, 0f, p / 0.1f) : p < 0.36f ? 0f : 44f * Mathf.SmoothStep(0f, 1f, (p - 0.36f) / (Stance - 0.36f));
            else
            {
                float u = (p - Stance) / (1f - Stance), go = u * u * (3f - 2f * u);
                ground = Vector3.Lerp(foot.down, Landing(w, f, (1f - p) * cycle), go);
                yaw = Mathf.LerpAngle(foot.yaw, w.yaw, go);
                pitch = u < 0.55f ? Mathf.Lerp(44f, 4f, u / 0.55f) : Mathf.Lerp(4f, -16f, (u - 0.55f) / 0.45f);
                lift = 0.05f * s * Mathf.Sin(Mathf.PI * u);
            }
            pitch *= Mathf.Lerp(0.4f, 1f, stride);
            // the foot rolls over its heel or its toes, which stay on the floor
            Quaternion heading = Quaternion.Euler(0f, yaw + (f == 0 ? -5f : 5f), 0f), roll = heading * Quaternion.Euler(pitch, 0f, 0f);
            var pivot = new Vector3(0f, 0f, (pitch > 0f ? Toe : Heel) * s);
            Vector3 at = ground + heading * pivot + roll * (new Vector3(0f, SuiroBody.Ankle * s, 0f) - pivot) + Vector3.up * lift;
            if (f == 0)
                (ankle0, turned0) = (at, roll);
            else
                (ankle1, turned1) = (at, roll);
        }

        // the hips: highest when they pass over the foot, over towards it, and never so high that a leg is too short
        float wave = 2f * Mathf.PI * w.phase, over = Mathf.PI * Stance, leg = (SuiroBody.Thigh + SuiroBody.Shin) * s * 0.992f;
        float sway = -0.022f * s * Mathf.Cos(wave - over), twist = 7f * stride * Mathf.Cos(wave);
        Vector3 middle = w.at + right * sway;
        Quaternion pelvis = Quaternion.Euler(0f, w.yaw + twist, 0f) * Quaternion.Euler(2f, 0f, -2.5f * Mathf.Cos(wave - 0.4f * Mathf.PI));
        Vector3 Hip(int f, float height) => middle + Vector3.up * height + pelvis * ((SuiroBody.Rest[(int)(f == 0 ? Bone.ThighL : Bone.ThighR)] - SuiroBody.Rest[0]) * s);
        float high = 0.938f * s + 0.014f * s * Mathf.Cos(2f * (wave - over));
        for (int f = 0; f < 2; f++)
        {
            Vector3 hip = Hip(f, 0f), ankle = f == 0 ? ankle0 : ankle1;
            float x = ankle.x - hip.x, z = ankle.z - hip.z;
            high = Mathf.Min(high, ankle.y - hip.y + Mathf.Sqrt(Mathf.Max(leg * leg - x * x - z * z, 0.2f)));
        }
        high = Mathf.Max(high, w.at.y + 0.8f * s - w.at.y);
        w.hips = dt <= 0f ? high : Mathf.Lerp(w.hips, high, 1f - Mathf.Exp(-25f * dt));

        w.root.SetPositionAndRotation(w.at, Quaternion.identity);
        Vector3 hips = middle + Vector3.up * w.hips;
        Put(w, Bone.Pelvis, hips, pelvis);
        for (int f = 0; f < 2; f++)
        {
            int b = (int)(f == 0 ? Bone.ThighL : Bone.ThighR);
            Vector3 hip = Hip(f, w.hips), foot = f == 0 ? ankle0 : ankle1, d = foot - hip;
            Quaternion turned = f == 0 ? turned0 : turned1;
            float a = SuiroBody.Thigh * s, c = SuiroBody.Shin * s, length = Mathf.Min(d.magnitude, (a + c) * 0.999f);
            Vector3 front = Quaternion.Slerp(turned, pelvis, 0.5f) * Vector3.forward, along = d.normalized;
            Vector3 bend = (front - along * Vector3.Dot(front, along)).normalized;
            float x = (length * length + a * a - c * c) / (2f * length), y = Mathf.Sqrt(Mathf.Max(a * a - x * x, 0f));
            Vector3 knee = hip + along * x + bend * y;
            Put(w, (Bone)b, hip, SuiroBody.Aim(Vector3.down, knee - hip, bend));
            Put(w, (Bone)(b + 1), knee, SuiroBody.Aim(Vector3.down, foot - knee, bend));
            Put(w, (Bone)(b + 2), foot, turned);
        }

        // the trunk turns against the hips, the head stays calm
        float look = 14f * (Mathf.PerlinNoise(clock * 0.25f, w.seed) - 0.5f);
        Quaternion level = Quaternion.Euler(0f, w.yaw, 0f);
        Quaternion spine = level * Quaternion.Euler(3f, twist * 0.2f, 0f), chest = level * Quaternion.Euler(4f, -twist * 0.9f, 1.2f * Mathf.Cos(wave));
        Quaternion neck = level * Quaternion.Euler(5f, look * 0.5f, 0f), head = level * Quaternion.Euler(1f, look * 1.6f, 0f);
        Vector3 joint = Chain(w, Bone.Pelvis, Bone.Spine, hips, pelvis);
        Put(w, Bone.Spine, joint, spine);
        Vector3 ribs = Chain(w, Bone.Spine, Bone.Chest, joint, spine);
        Put(w, Bone.Chest, ribs, chest);
        joint = Chain(w, Bone.Chest, Bone.Neck, ribs, chest);
        Put(w, Bone.Neck, joint, neck);
        Put(w, Bone.Head, Chain(w, Bone.Neck, Bone.Head, joint, neck), head);

        for (int f = 0; f < 2; f++)
        {
            int b = (int)(f == 0 ? Bone.ArmL : Bone.ArmR);
            float outward = f == 0 ? -1f : 1f, swing = outward * Mathf.Cos(wave) * stride; // forward with the other leg
            float shoulder = 4f + 21f * swing, elbow = shoulder + 21f + 13f * Mathf.Max(swing, 0f);
            Vector3 Down(float angle, float aside) => chest * new Vector3(outward * Mathf.Sin(aside * Mathf.Deg2Rad), -Mathf.Cos(angle * Mathf.Deg2Rad), Mathf.Sin(angle * Mathf.Deg2Rad));
            Vector3 front = chest * Vector3.forward;
            joint = Chain(w, Bone.Chest, (Bone)b, ribs, chest);
            Quaternion upper = SuiroBody.Aim(SuiroBody.Rest[b + 1] - SuiroBody.Rest[b], Down(shoulder, 8f), front);
            Quaternion lower = SuiroBody.Aim(SuiroBody.Rest[b + 2] - SuiroBody.Rest[b + 1], Down(elbow, 3f), front);
            Put(w, (Bone)b, joint, upper);
            joint = Chain(w, (Bone)b, (Bone)(b + 1), joint, upper);
            Put(w, (Bone)(b + 1), joint, lower);
            Put(w, (Bone)(b + 2), Chain(w, (Bone)(b + 1), (Bone)(b + 2), joint, lower), lower);
        }
    }

    private static Vector3 Chain(Walker w, Bone from, Bone to, Vector3 at, Quaternion turn) => at + turn * ((SuiroBody.Rest[(int)to] - SuiroBody.Rest[(int)from]) * w.scale);

    private static void Put(Walker w, Bone bone, Vector3 at, Quaternion turn) => w.bones[(int)bone].SetPositionAndRotation(at, turn);

    /// <summary>For tests: where the soles are and whether they carry weight.</summary>
    public void Soles(List<(int who, int foot, float phase, Vector3 heel, Vector3 toe, Vector3 body)> to)
    {
        to.Clear();
        for (int i = 0; i < walkers.Count; i++)
        {
            for (int f = 0; f < 2; f++)
            {
                Transform b = walkers[i].bones[(int)(f == 0 ? Bone.FootL : Bone.FootR)];
                to.Add((i, f, walkers[i].feet[f].was, b.TransformPoint(0f, -SuiroBody.Ankle, Heel), b.TransformPoint(0f, -SuiroBody.Ankle, Toe), walkers[i].at));
            }
        }
    }
}
