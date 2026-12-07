using UnityEngine;

/// <summary>
/// Experiment: objects flying around in the air in play mode (boards, balls, beams), so the dynamic shadows and the
/// light on moving receivers can be checked. They are created when play mode starts and removed when it ends.
/// </summary>
[DefaultExecutionOrder(-10)] // move before LedGiSampleStage renders the shadow maps
public sealed class LedGiSampleFlyers : MonoBehaviour
{
    [Tooltip("Number of flying objects.")]
    public int count = 14;
    [Tooltip("Center of the region they fly in (world space).")]
    public Vector3 center = new Vector3(0f, 9f, 12f);
    [Tooltip("Half size of the region they fly in (meters).")]
    public Vector3 extent = new Vector3(17f, 4.5f, 26f);
    [Tooltip("Scale of the objects.")]
    public float size = 1f;
    [Tooltip("Playback speed of the motion.")]
    public float speed = 1f;
    [Tooltip("Materials, used in turn.")]
    public Material[] materials = new Material[0];

    private GameObject root;
    private Transform[] flyers = new Transform[0];
    private float time;

    private void OnEnable()
    {
        time = 0f;
        // No hide flags here: FindObjectsByType skips DontSave objects, and the stage finds its casters with it.
        root = new GameObject("Flyers (runtime)");
        flyers = new Transform[Mathf.Max(count, 0)];
        for (int i = 0; i < flyers.Length; i++)
        {
            int kind = i % 3;
            GameObject go = GameObject.CreatePrimitive(kind == 1 ? PrimitiveType.Sphere : PrimitiveType.Cube);
            go.name = (kind == 0 ? "Board " : (kind == 1 ? "Ball " : "Beam ")) + i;
            go.transform.SetParent(root.transform);
            float s = size * Mathf.Lerp(0.8f, 1.5f, Hash(i, 4f));
            go.transform.localScale = kind == 0 ? new Vector3(3f, 4.2f, 0.15f) * s
                : (kind == 1 ? Vector3.one * (2.2f * s) : new Vector3(6f, 0.45f, 0.45f) * s);
            Destroy(go.GetComponent<Collider>());
            if (materials.Length > 0 && materials[i % materials.Length] != null)
                go.GetComponent<MeshRenderer>().sharedMaterial = materials[i % materials.Length];
            flyers[i] = go.transform;
        }
        Apply(0f);
    }

    private void OnDisable()
    {
        if (root != null)
            Destroy(root);
        root = null;
        flyers = new Transform[0];
    }

    private void Update()
    {
        time += Time.deltaTime * speed;
        Apply(time);
    }

    // Each object follows its own closed curve (three sines with different rates) and tumbles slowly.
    private void Apply(float t)
    {
        for (int i = 0; i < flyers.Length; i++)
        {
            float a = Hash(i, 1f), b = Hash(i, 2f), c = Hash(i, 3f);
            var p = new Vector3(Mathf.Sin(t * (0.21f + 0.17f * a) + a * 6.283f) * extent.x,
                                Mathf.Sin(t * (0.33f + 0.21f * b) + b * 6.283f) * extent.y,
                                Mathf.Sin(t * (0.13f + 0.11f * c) + c * 6.283f) * extent.z);
            Quaternion r = Quaternion.Euler(t * (18f + 30f * a), t * (25f + 35f * b) + i * 40f, t * (12f + 20f * c));
            flyers[i].SetPositionAndRotation(center + p, r);
        }
    }

    private static float Hash(float a, float b)
    {
        return Mathf.Repeat(Mathf.Sin(a * 12.9898f + b * 78.233f) * 43758.5453f, 1f);
    }
}
