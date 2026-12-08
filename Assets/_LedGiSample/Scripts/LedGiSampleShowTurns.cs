using UnityEngine;

/// <summary>
/// Show scene: in play mode the panels take turns. First all of them are lit, then one panel at a time while the
/// others are dark and the bars and the regular lights are dimmed, so the light, the shadows and the fog of each
/// panel can be seen on their own.
/// The turns follow each other with hard cuts. Everything is restored when play mode ends.
/// The time of the test pattern is driven from here, so the pattern starts from its beginning with every round.
/// </summary>
[DefaultExecutionOrder(-10)] // set the brightness before LedGiSampleStage generates the panel images
public sealed class LedGiSampleShowTurns : MonoBehaviour
{
    [Tooltip("Stage whose panels take turns.")]
    public LedGiSampleStage stage;
    [Tooltip("LED bars, dimmed while a single panel is lit (optional).")]
    public LedGiSampleBars bars;
    [Tooltip("Regular lights, dimmed while a single panel is lit (optional).")]
    public Light[] lights = new Light[0];

    [Tooltip("Length of the turn with all panels lit (seconds). The stage's test pattern plays from its start in this turn; one loop of Show Reel takes 20 seconds.")]
    public float allSeconds = 20f;
    [Tooltip("Length of each single-panel turn (seconds).")]
    public float soloSeconds = 3.5f;
    [Tooltip("Test pattern shown during the single-panel turns (the stage's own pattern is used while all panels are lit).")]
    public int soloPattern = 6;
    [Tooltip("Pattern time held during the single-panel turns, so the lit panel shows a still image. 4.05 is the full blue image at the start of Show Reel's wipe scene.")]
    public float soloPatternTime = 4.05f;
    [Tooltip("Brightness of the LED bars during the single-panel turns, relative to their own intensity.")]
    [Range(0f, 1f)] public float barsDuringSolo = 0.1f;
    [Tooltip("Brightness of the regular lights during the single-panel turns, relative to their own intensity.")]
    [Range(0f, 1f)] public float lightsDuringSolo = 0.15f;

    private Vector4 startGain, startGainHigh;
    private int startPattern;
    private float startPatternTime;
    private bool startAnimate;
    private float startBarsIntensity;
    private float[] startLightIntensity = new float[0];
    private float time;
    private bool saved;

    /// <summary>Turn being played: -1 while all panels are lit, otherwise the index of the single lit panel.</summary>
    public int CurrentPanel { get; private set; } = -1;

    private void OnEnable()
    {
        if (stage == null)
            return;
        startGain = stage.panelGain;
        startGainHigh = stage.panelGainHigh;
        startPattern = stage.patternMode;
        startPatternTime = stage.patternTime;
        startAnimate = stage.animate;
        stage.animate = false; // the pattern time is set in Update
        if (bars != null)
            startBarsIntensity = bars.intensity;
        startLightIntensity = new float[lights.Length];
        for (int i = 0; i < lights.Length; i++)
            startLightIntensity[i] = lights[i] != null ? lights[i].intensity : 0f;
        time = 0f;
        saved = true;
    }

    private void OnDisable()
    {
        if (!saved || stage == null)
            return;
        stage.panelGain = startGain;
        stage.panelGainHigh = startGainHigh;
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
        saved = false;
        CurrentPanel = -1;
    }

    private void Update()
    {
        if (!saved || stage == null)
            return;
        int panels = Mathf.Min(stage.panels.Count, LedGiSampleStage.MaxPanels);
        float all = Mathf.Max(allSeconds, 0.1f), solo = Mathf.Max(soloSeconds, 0.1f);
        time += Time.deltaTime;
        float t = Mathf.Repeat(time, all + solo * panels);

        // Which turn, and how far into it.
        int turn = -1;
        if (t >= all)
        {
            turn = Mathf.Min((int)((t - all) / solo), panels - 1);
            t -= all + turn * solo;
        }

        CurrentPanel = turn;
        stage.patternMode = turn < 0 ? startPattern : soloPattern;
        stage.patternTime = turn < 0 ? t : soloPatternTime;
        for (int i = 0; i < panels; i++)
            stage.SetPanelGain(i, turn < 0 || turn == i ? 1f : 0f);
        if (bars != null)
            bars.intensity = startBarsIntensity * (turn < 0 ? 1f : barsDuringSolo);
        for (int i = 0; i < lights.Length && i < startLightIntensity.Length; i++)
        {
            if (lights[i] != null)
                lights[i].intensity = startLightIntensity[i] * (turn < 0 ? 1f : lightsDuringSolo);
        }
    }
}
