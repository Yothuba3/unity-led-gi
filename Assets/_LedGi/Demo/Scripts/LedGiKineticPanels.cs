using UnityEngine;

/// <summary>
/// Show scene: a row of LED panels that hangs over the audience and moves in play mode. Four scenes follow each
/// other with hard cuts: a wave, a fly-over from the stage to the back of the hall, the panels standing up one
/// after the other, and the wave again seen from the back.
/// Only these panels are lit while it runs, and the bars and the regular lights are dimmed, so the light that
/// travels with the panels can be seen on its own. The stage needs Panels Follow Renderers.
/// Everything is restored when play mode ends.
/// </summary>
[DefaultExecutionOrder(-10)] // move the panels before LedGiStage updates the volumes and the shadow maps
public sealed class LedGiKineticPanels : MonoBehaviour
{
    [Tooltip("Stage the moving panels belong to. Its Panels Follow Renderers must be on.")]
    public LedGiStage stage;
    [Tooltip("The moving panels, from left to right. Each must be the renderer of one of the stage's panels.")]
    public Transform[] panels = new Transform[0];
    [Tooltip("LED bars, dimmed while the panels move (optional).")]
    public LedGiBars bars;
    [Tooltip("Regular lights, dimmed while the panels move (optional).")]
    public Light[] lights = new Light[0];
    [Tooltip("Camera moved to a new place with every scene (optional). Empty: the camera is left alone.")]
    public Camera shotCamera;

    [Tooltip("Light only the moving panels: every other panel of the stage is dark while this runs.")]
    public bool onlyThesePanels = true;
    [Tooltip("Brightness of the LED bars while this runs, relative to their own intensity.")]
    [Range(0f, 1f)] public float barsBrightness = 0.1f;
    [Tooltip("Brightness of the regular lights while this runs, relative to their own intensity.")]
    [Range(0f, 1f)] public float lightsBrightness = 0.15f;
    [Tooltip("Test pattern shown on the panels.")]
    public int pattern = 6;
    [Tooltip("Pattern time held while this runs, so the panels show a still image and only their motion changes the light. 4.05 is the full blue image at the start of Show Reel's wipe scene.")]
    public float patternTime = 4.05f;
    [Tooltip("Distance between the centres of neighbouring panels (meters).")]
    public float spacing = 8f;
    [Tooltip("Playback speed of the motion.")]
    public float speed = 1f;

    /// <summary>Length of one round (seconds).</summary>
    public const float Length = 27f;

    private const float Tau = Mathf.PI * 2f;

    private float[] startGain;
    private int startPattern;
    private float startPatternTime;
    private bool startAnimate;
    private float startBarsIntensity;
    private float[] startLightIntensity = new float[0];
    private Vector3[] startPosition = new Vector3[0];
    private Quaternion[] startRotation = new Quaternion[0];
    private Vector3 startCameraPosition;
    private Quaternion startCameraRotation;
    private float startCameraFov;
    private float time;
    private bool saved;

    private void OnEnable()
    {
        if (stage == null)
            return;
        startGain = stage.GetPanelGains(startGain);
        startPattern = stage.patternMode;
        startPatternTime = stage.patternTime;
        startAnimate = stage.animate;
        stage.animate = false; // the pattern time is held in Apply
        if (bars != null)
            startBarsIntensity = bars.intensity;
        startLightIntensity = new float[lights.Length];
        for (int i = 0; i < lights.Length; i++)
            startLightIntensity[i] = lights[i] != null ? lights[i].intensity : 0f;
        startPosition = new Vector3[panels.Length];
        startRotation = new Quaternion[panels.Length];
        for (int i = 0; i < panels.Length; i++)
        {
            if (panels[i] == null)
                continue;
            startPosition[i] = panels[i].position;
            startRotation[i] = panels[i].rotation;
        }
        if (shotCamera != null)
        {
            startCameraPosition = shotCamera.transform.position;
            startCameraRotation = shotCamera.transform.rotation;
            startCameraFov = shotCamera.fieldOfView;
        }
        time = 0f;
        saved = true;
        Apply(0f);
    }

    private void OnDisable()
    {
        if (!saved || stage == null)
            return;
        stage.SetPanelGains(startGain);
        stage.patternMode = startPattern;
        stage.patternTime = startPatternTime;
        stage.animate = startAnimate;
        if (bars != null)
            bars.intensity = startBarsIntensity;
        for (int i = 0; i < lights.Length && i < startLightIntensity.Length; i++)
        {
            if (lights[i] != null)
                lights[i].intensity = startLightIntensity[i];
        }
        for (int i = 0; i < panels.Length && i < startPosition.Length; i++)
        {
            if (panels[i] != null)
                panels[i].SetPositionAndRotation(startPosition[i], startRotation[i]);
        }
        if (shotCamera != null)
        {
            shotCamera.transform.SetPositionAndRotation(startCameraPosition, startCameraRotation);
            shotCamera.fieldOfView = startCameraFov;
        }
        saved = false;
    }

    private void Update()
    {
        if (!saved || stage == null)
            return;
        time += Time.deltaTime * speed;
        Apply(time);
    }

    /// <summary>Places the panels, the camera and the brightness for a time of the round (seconds, repeats after Length).</summary>
    public void Apply(float seconds)
    {
        if (!saved || stage == null)
            return;
        float t = Mathf.Repeat(seconds, Length);
        int shot = t < 7f ? 0 : (t < 13f ? 1 : (t < 19f ? 2 : 3));
        float ts = t - (shot == 0 ? 0f : (shot == 1 ? 7f : (shot == 2 ? 13f : 19f)));

        for (int i = 0; i < panels.Length; i++)
        {
            if (panels[i] == null)
                continue;
            Pose(shot, ts, i, panels.Length, out Vector3 position, out Quaternion rotation);
            panels[i].SetPositionAndRotation(position, rotation);
        }

        if (shotCamera != null)
        {
            Vector3 from, lookAt;
            float fov;
            switch (shot)
            {
                case 0: from = new Vector3(0f, 7f, -38f); lookAt = new Vector3(0f, 10f, 6f); fov = 55f; break;
                case 1: from = new Vector3(13f, 4.5f, -16f); lookAt = new Vector3(0f, 10f, 10f); fov = 65f; break;
                case 2: from = new Vector3(-26f, 6f, -24f); lookAt = new Vector3(2f, 10f, 4f); fov = 58f; break;
                default:
                    from = Vector3.Lerp(new Vector3(0f, 12f, -46.5f), new Vector3(0f, 11f, -36f), ts / 8f);
                    lookAt = new Vector3(0f, 8f, 40f);
                    fov = 40f;
                    break;
            }
            shotCamera.transform.position = from;
            shotCamera.transform.LookAt(lookAt);
            shotCamera.fieldOfView = fov;
        }

        stage.patternMode = pattern;
        stage.patternTime = patternTime;
        if (onlyThesePanels)
        {
            int count = Mathf.Min(stage.panels.Count, LedGiStage.MaxPanels);
            for (int i = 0; i < count; i++)
                stage.SetPanelGain(i, IsMoving(stage.panels[i].renderer) ? 1f : 0f);
        }
        if (bars != null)
            bars.intensity = startBarsIntensity * barsBrightness;
        for (int i = 0; i < lights.Length && i < startLightIntensity.Length; i++)
        {
            if (lights[i] != null)
                lights[i].intensity = startLightIntensity[i] * lightsBrightness;
        }
    }

    private bool IsMoving(Renderer renderer)
    {
        if (renderer == null)
            return false;
        for (int i = 0; i < panels.Length; i++)
        {
            if (panels[i] == renderer.transform)
                return true;
        }
        return false;
    }

    // Pitch 0: the lit face looks straight down. Positive: it turns towards the back of the hall (-Z).
    private void Pose(int shot, float ts, int index, int count, out Vector3 position, out Quaternion rotation)
    {
        float centred = index - (count - 1) * 0.5f;
        float phaseStep = 1f / Mathf.Max(count, 1);
        float x = centred * spacing, y, z, pitch, roll = 0f;
        if (shot == 0)
        {
            // wave: up and down, the tilt a quarter of a turn ahead
            float phase = Tau * (ts / 3.5f - index * phaseStep);
            y = 13f + 2.5f * Mathf.Sin(phase);
            z = 2f;
            pitch = 30f + 25f * Mathf.Cos(phase);
        }
        else if (shot == 1)
        {
            // fly-over: a V formation from the stage to the back of the hall
            float outer = Mathf.Abs(centred);
            z = 26f - 56f * Smooth((ts + 0.3f) / 6f) + outer * 3f;
            y = 11f + outer * 0.8f;
            pitch = -18f;
            roll = centred * 5f;
        }
        else if (shot == 2)
        {
            // one after the other the panels stand up to face the hall, then lie down again
            float u = Mathf.Clamp01((ts - index * 0.4f) / 3.6f);
            y = 12f;
            z = 2f;
            pitch = 8f + 82f * (0.5f - 0.5f * Mathf.Cos(Tau * u));
        }
        else
        {
            float phase = Tau * (ts / 4f - index * phaseStep);
            y = 15.5f + 1.8f * Mathf.Sin(phase);
            z = 0f;
            pitch = 28f + 18f * Mathf.Cos(phase);
        }
        position = new Vector3(x, y, z);
        rotation = Quaternion.AngleAxis(roll, Vector3.forward) * Quaternion.AngleAxis(pitch, Vector3.right) * Quaternion.Euler(270f, 0f, 0f);
    }

    private static float Smooth(float x)
    {
        x = Mathf.Clamp01(x);
        return x * x * (3f - 2f * x);
    }
}
