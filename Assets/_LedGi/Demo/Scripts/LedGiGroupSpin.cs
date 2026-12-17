using UnityEngine;

/// <summary>Turns the moving LED group of the panel group demo, and lets it rise and sink, while the scene runs.</summary>
public sealed class LedGiGroupSpin : MonoBehaviour
{
    [Tooltip("Degrees per second.")]
    public float speed = 25f;
    [Tooltip("How far it rises and sinks (m).")]
    public float rise = 0.5f;
    [Tooltip("Seconds for once up and down.")]
    [Min(0.1f)] public float period = 9f;

    private Vector3 start;

    private void OnEnable()
    {
        start = transform.localPosition;
    }

    private void Update()
    {
        transform.Rotate(0f, speed * Time.deltaTime, 0f, Space.World);
        transform.localPosition = start + Vector3.up * (Mathf.Sin(Time.time * 2f * Mathf.PI / period) * rise);
    }
}
