using UnityEngine;

/// <summary>
/// Experiment: flies the object (for example a point light) around a box region in play mode.
/// The position is put back when play mode ends or the component is disabled.
/// </summary>
public sealed class LedGiSampleLightMover : MonoBehaviour
{
    [Tooltip("Center of the region it flies in (world space).")]
    public Vector3 center = new Vector3(0f, 6f, 12f);
    [Tooltip("Half size of the region it flies in (meters).")]
    public Vector3 extent = new Vector3(17f, 4f, 26f);
    [Tooltip("Playback speed of the motion.")]
    public float speed = 1f;
    [Tooltip("Changes the path, so several movers do not follow each other.")]
    public float seed = 0f;

    private Vector3 startPosition;
    private float time;

    private void OnEnable()
    {
        startPosition = transform.position;
        time = 0f;
    }

    private void OnDisable()
    {
        transform.position = startPosition;
    }

    private void Update()
    {
        time += Time.deltaTime * speed;
        // Two sines per axis with unrelated rates: the path wanders through the whole box and does not visibly repeat.
        float s = seed * 1.7f;
        var p = new Vector3(
            0.65f * Mathf.Sin(time * 0.83f + s) + 0.35f * Mathf.Sin(time * 2.17f + s * 2.3f),
            0.65f * Mathf.Sin(time * 1.31f + s + 1.9f) + 0.35f * Mathf.Sin(time * 2.89f + s * 3.1f),
            0.65f * Mathf.Sin(time * 0.59f + s + 4.1f) + 0.35f * Mathf.Sin(time * 1.73f + s * 1.3f));
        transform.position = center + Vector3.Scale(p, extent);
    }
}
