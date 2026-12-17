using System.Collections.Generic;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// The LED light of the Suiro gallery as a whole: one brightness, one switch and one fog for the areas of all its rooms. The light
/// itself is the work of LED Panel GI: every room has a LedGiArea, and a LedGiPanelGroup that holds its LED surfaces.
/// </summary>
[ExecuteAlways]
[DefaultExecutionOrder(-50)] // before LedGiArea, which reads the intensity
[DisallowMultipleComponent]
public sealed class SuiroLedGi : MonoBehaviour
{
    [Tooltip("Brightness of the LED light on the building. 1: the light that arrives straight from the LEDs. More makes up for the light between the walls, which is not computed.")]
    [Min(0f)] public float brightness = 2.5f;
    [Tooltip("Fog in all the rooms, lit by their LEDs.")]
    public bool fog;
    [Tooltip("Fog density (per meter).")]
    [Min(0f)] public float fogDensity = 0.008f;
    [Tooltip("Keys in play mode. G: LED light on the building on / off. H: fog on / off.")]
    public bool keyboardShortcut = true;
    [Tooltip("The areas of the rooms.")]
    public List<LedGiArea> areas = new List<LedGiArea>();

    public bool Lit { get; set; } = true;

    private void Update()
    {
        if (Application.isPlaying && keyboardShortcut && Application.isFocused)
        {
            if (LightPressed())
                Lit = !Lit;
            if (FogPressed())
                fog = !fog;
        }
        Apply();
    }

    private void Apply()
    {
        foreach (LedGiArea area in areas)
        {
            if (area == null)
                continue;
            area.intensity = Lit ? brightness : 0f;
            area.fog = fog;
            area.fogDensity = fogDensity;
        }
    }

    /// <summary>Everything in one go, for scripts that render a still.</summary>
    public void UpdateNow()
    {
        Apply();
        foreach (LedGiArea area in areas)
        {
            if (area != null)
                area.UpdateNow();
        }
    }

    private static bool LightPressed()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && Keyboard.current.gKey.wasPressedThisFrame;
#elif ENABLE_LEGACY_INPUT_MANAGER
        return Input.GetKeyDown(KeyCode.G);
#else
        return false;
#endif
    }

    private static bool FogPressed()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && Keyboard.current.hKey.wasPressedThisFrame;
#elif ENABLE_LEGACY_INPUT_MANAGER
        return Input.GetKeyDown(KeyCode.H);
#else
        return false;
#endif
    }
}
