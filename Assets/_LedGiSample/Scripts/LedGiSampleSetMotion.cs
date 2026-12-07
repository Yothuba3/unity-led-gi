using UnityEngine;

/// <summary>
/// Moves the set pieces of the LedGiSampleSet scene and adds a few moving props in play mode,
/// so the dynamic shadows and the fog can be checked in motion. Everything is restored when play mode ends.
/// </summary>
[DefaultExecutionOrder(-10)] // move before LedGiSampleStage renders the shadow maps
public sealed class LedGiSampleSetMotion : MonoBehaviour
{
    [Tooltip("Slatted screen in front of the centre panel. Slides left and right.")]
    public Transform louver;
    [Tooltip("Wall with windows. Swings around its vertical axis.")]
    public Transform wall;
    [Tooltip("Pillar that moves on a small circle.")]
    public Transform pillar;

    [Tooltip("Add the moving props (spinning board, hanging bars, walkers, ball, cart).")]
    public bool props = true;
    [Tooltip("Material of the white props.")]
    public Material white;
    [Tooltip("Material of the dark props.")]
    public Material dark;
    [Tooltip("Material of the metal prop.")]
    public Material metal;

    [Tooltip("Playback speed of the motion.")]
    public float speed = 1f;

    private Vector3 louverStart;
    private Vector3 pillarStart;
    private Quaternion wallStart;
    private GameObject movers;
    private Transform spinner, hangerA, hangerB, walkerA, walkerB, walkerC, ball, cart;
    private float time;

    private void OnEnable()
    {
        if (louver != null)
            louverStart = louver.localPosition;
        if (pillar != null)
            pillarStart = pillar.localPosition;
        if (wall != null)
            wallStart = wall.localRotation;
        time = 0f;

        if (!props)
            return;
        // No hide flags here: FindObjectsByType skips DontSave objects, and the stage finds its casters with it.
        movers = new GameObject("Movers (runtime)");
        spinner = MakeMover(PrimitiveType.Cube, new Vector3(1.8f, 2.6f, 0.08f), white);
        hangerA = MakeMover(PrimitiveType.Cube, new Vector3(2.4f, 0.25f, 0.25f), dark);
        hangerB = MakeMover(PrimitiveType.Cube, new Vector3(0.25f, 0.25f, 2.4f), dark);
        walkerA = MakeMover(PrimitiveType.Capsule, new Vector3(0.45f, 0.85f, 0.45f), white);
        walkerB = MakeMover(PrimitiveType.Capsule, new Vector3(0.45f, 0.85f, 0.45f), metal);
        walkerC = MakeMover(PrimitiveType.Capsule, new Vector3(0.45f, 0.85f, 0.45f), white);
        ball = MakeMover(PrimitiveType.Sphere, Vector3.one * 1.2f, white);
        cart = MakeMover(PrimitiveType.Cube, new Vector3(1.2f, 1.6f, 0.8f), white);
        Apply(0f);
    }

    private void OnDisable()
    {
        if (louver != null)
            louver.localPosition = louverStart;
        if (pillar != null)
            pillar.localPosition = pillarStart;
        if (wall != null)
            wall.localRotation = wallStart;
        if (movers != null)
            Destroy(movers);
        movers = null;
    }

    private void Update()
    {
        time += Time.deltaTime * speed;
        Apply(time);
    }

    private void Apply(float t)
    {
        if (louver != null)
            louver.localPosition = louverStart + new Vector3(Mathf.Sin(t * 0.9f) * 1.6f, 0f, 0f);
        if (wall != null)
            wall.localRotation = wallStart * Quaternion.Euler(0f, Mathf.Sin(t * 0.7f) * 35f, 0f);
        if (pillar != null)
            pillar.localPosition = pillarStart + new Vector3(Mathf.Sin(t * 0.6f) * 0.9f, 0f, Mathf.Cos(t * 0.6f) * 0.9f - 0.9f);
        if (movers == null)
            return;

        spinner.SetPositionAndRotation(new Vector3(2.4f, 1.6f, 2.9f), Quaternion.Euler(0f, t * 70f, 0f));
        hangerA.SetPositionAndRotation(new Vector3(Mathf.Sin(t * 0.8f) * 2.5f, 3.3f + Mathf.Sin(t * 1.3f) * 0.4f, 2.4f),
            Quaternion.Euler(0f, 0f, Mathf.Sin(t * 1.1f) * 20f));
        hangerB.SetPositionAndRotation(new Vector3(-2.2f, 2.6f + Mathf.Sin(t * 0.9f + 1f) * 0.6f, 1.2f),
            Quaternion.Euler(0f, t * 40f, 0f));
        walkerA.position = new Vector3(Mathf.PingPong(t * 1.3f, 9f) - 4.5f, 0.85f, 0f);
        walkerB.position = new Vector3(4.5f - Mathf.PingPong(t * 1.0f + 3f, 9f), 0.85f, -1.6f);
        walkerC.position = new Vector3(Mathf.Sin(t * 0.5f) * 1.2f, 0.85f + 0.6f, 1.1f + Mathf.Cos(t * 0.5f) * 0.3f);
        ball.position = new Vector3(Mathf.Cos(t * 0.6f) * 3.5f, 0.6f, -2.2f + Mathf.Sin(t * 0.6f) * 1.8f);
        cart.SetPositionAndRotation(new Vector3(5.5f - Mathf.PingPong(t * 0.9f, 11f), 0.8f, 2.6f + Mathf.Sin(t * 0.4f) * 0.5f),
            Quaternion.Euler(0f, t * 25f, 0f));
    }

    private Transform MakeMover(PrimitiveType type, Vector3 scale, Material material)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.transform.SetParent(movers.transform);
        go.transform.localScale = scale;
        Destroy(go.GetComponent<Collider>());
        if (material != null)
            go.GetComponent<MeshRenderer>().sharedMaterial = material;
        return go.transform;
    }
}
