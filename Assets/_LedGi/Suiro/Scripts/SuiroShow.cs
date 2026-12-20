using System;
using System.Collections.Generic;
using Suiro;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Changes the color and the brightness of the Suiro artworks over time in play mode, so that the light they give to the
/// building visibly moves. The work is done by the Suiro/LED shader; the surfaces and the images that LED Panel GI reads
/// both go through it, so the two always match. This component keeps the clock, blends the effects and tells every
/// surface where it lies along its exhibit.
/// </summary>
[DefaultExecutionOrder(-60)] // before the areas, which draw the images
[RequireComponent(typeof(SuiroLedGi))]
[DisallowMultipleComponent]
public sealed class SuiroShow : MonoBehaviour
{
    public enum Program { Auto, Artwork, Color, Wave, Pulse }

    [Tooltip("Auto: the artwork and the three effects take turns.")]
    public Program program = Program.Auto;
    [Tooltip("C in play mode: next program.")]
    public bool keyboardShortcut = true;
    [Min(0.05f)] public float speed = 1f;
    [Tooltip("Auto: how long each part lasts (s).")]
    [Min(2f)] public float partLength = 10f;
    [Tooltip("Time to blend from one part to the next (s).")]
    [Min(0.1f)] public float blend = 1.5f;

    /// <summary>Time of the show (s). Stands still while the displays are frozen (T).</summary>
    public float Clock { get; set; }

    private static readonly int Mix = Shader.PropertyToID("_SuiroShowMix");
    private static readonly int Map = Shader.PropertyToID("_SuiroShowMap");
    private static readonly int Kind = Shader.PropertyToID("_SuiroShowKind");
    private static readonly Program[] Parts = { Program.Wave, Program.Color, Program.Pulse, Program.Artwork };
    private static readonly string[] Labels = { "自動", "元の映像", "色の流れ", "光の波", "鼓動" };

    private Vector3 mix;
    private SuiroPlayback playback;
    private float labelUntil;

    private void OnEnable()
    {
        playback = FindFirstObjectByType<SuiroPlayback>();
        foreach (LedGiPanelGroup room in GetComponentsInChildren<LedGiPanelGroup>())
        {
            SuiroDisplay[] displays = room.leds.ConvertAll(Display).ToArray();
            var index = new Dictionary<string, int>();
            foreach (LedGiPanelGroup.Cell cell in room.Cells)
            {
                SuiroDisplay display = displays[cell.led];
                if (display == null || cell.back)
                    continue;
                index.TryGetValue(display.media, out int i);
                index[display.media] = i + 1;
                float place = (float)i / Array.FindAll(displays, d => d != null && d.media == display.media).Length;

                // Along the surface (0 to 1 across its part of the canvas), and where the surface starts.
                Vector2 along;
                float start;
                switch (display.media)
                {
                    case "Tide": along = new Vector2(1f, 0f); start = 0f; break;             // down the passage
                    case "Root": along = new Vector2(0f, 0.4f); start = 0f; break;           // up the trunk ...
                    case "Bloom": along = new Vector2(0f, 0.6f); start = 0.4f; break;        // ... and out into the crown
                    case "Cascade": along = new Vector2(0f, -0.35f); start = 0.35f + place; break; // down, column after column
                    case "Medusa": along = new Vector2(0f, 0.2f); start = place; break;      // veil after veil
                    case "Maple": along = new Vector2(0.1f, 0f); start = place; break;       // arch after arch
                    case "Orbit": along = new Vector2(1f, 0f); start = place; break;         // around each ring
                    default: along = new Vector2(1f, 0f); start = 0f; break;                 // Horizon, Sun
                }
                Rect s = cell.uv;
                along = new Vector2(along.x / Mathf.Max(s.width, 1e-4f), along.y / Mathf.Max(s.height, 1e-4f));
                // Set on the renderer: the surface shows it, and the panel group passes it on to the image it draws.
                var block = new MaterialPropertyBlock();
                block.SetVector(Map, new Vector4(along.x, along.y, start - Vector2.Dot(along, s.min), 0f));
                block.SetVector(Kind, new Vector4(display.media == "Pond" ? 2f : 1f, 0f, 0f, 0f));
                display.Renderer.SetPropertyBlock(block);
            }
        }
        Apply(1f);
    }

    private void OnDisable()
    {
        Shader.SetGlobalVector(Mix, Vector4.zero);
        foreach (LedGiPanelGroup room in GetComponentsInChildren<LedGiPanelGroup>(true))
        {
            foreach (LedGiPanelGroup.Led led in room.leds)
            {
                if (Display(led) != null)
                    led.renderer.SetPropertyBlock(null);
            }
        }
    }

    private static SuiroDisplay Display(LedGiPanelGroup.Led led) => led.renderer != null ? led.renderer.GetComponent<SuiroDisplay>() : null;

    private void Update()
    {
        if (keyboardShortcut && Application.isFocused && NextPressed())
        {
            program = (Program)(((int)program + 1) % Labels.Length);
            labelUntil = Time.unscaledTime + 2f;
        }
        float dt = playback != null && playback.Frozen ? 0f : Time.deltaTime * speed;
        Clock += dt;
        Apply(Time.deltaTime / blend);
    }

    /// <summary>Moves the blend towards the current part by at most step (1: at once) and hands it to the shader.</summary>
    public void Apply(float step)
    {
        Program now = program == Program.Auto ? Parts[(int)(Clock / partLength) % Parts.Length] : program;
        Vector3 goal = now == Program.Color ? Vector3.right : now == Program.Wave ? Vector3.up : now == Program.Pulse ? Vector3.forward : Vector3.zero;
        for (int k = 0; k < 3; k++)
            mix[k] = Mathf.MoveTowards(mix[k], goal[k], step);
        Shader.SetGlobalVector(Mix, new Vector4(mix.x, mix.y, mix.z, Clock));
    }

    private void OnGUI()
    {
        if (Time.unscaledTime < labelUntil)
            GUI.Label(new Rect(24f, Screen.height - 52f, 400f, 32f), "<size=20>演出: " + Labels[(int)program] + "</size>");
    }

    private static bool NextPressed()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && Keyboard.current.cKey.wasPressedThisFrame;
#elif ENABLE_LEGACY_INPUT_MANAGER
        return Input.GetKeyDown(KeyCode.C);
#else
        return false;
#endif
    }
}
